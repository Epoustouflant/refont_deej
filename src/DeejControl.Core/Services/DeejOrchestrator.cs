using DeejControl.Models;

namespace DeejControl.Services;

public class DeejOrchestrator : IDisposable
{
    private readonly ConfigService _configService;
    private readonly SerialService _serialService;
    private readonly IAudioService _audioService;
    private readonly IOsdService _osdService;
    private readonly LedController _ledController;
    private readonly PotSmoother _potSmoother = new();
    private readonly EncoderVolumeTracker _encoderTracker = new();

    private readonly Dictionary<int, CancellationTokenSource> _potFlushTokens = new();
    private readonly object _potFlushLock = new();

    // Pot channels whose first reading since the last (re)connect hasn't arrived yet. That
    // reading is the board's boot-time report of where the slider already sits: it's applied
    // (so volumes match the hardware) but without an OSD popup, since nobody touched anything.
    private readonly HashSet<int> _awaitingPotSync = new();
    private readonly object _potSyncLock = new();

    public event Action<bool>? ConnectionStatusChanged;
    public event Action<string>? DebugLog;

    /// <summary>Status messages (connexion, init…). Raised from background threads.</summary>
    public event Action<string>? StatusMessageChanged;
    private volatile string? _lastStatusMessage;

    /// <summary>Last message raised through <see cref="StatusMessageChanged"/>. The core starts
    /// before Avalonia (App.StartCore) and the UI subscribes only once the framework is up; at
    /// login on a loaded PC that can take longer than the link (Windows: no reset, ready ~2 s
    /// after opening), so "Connecté sur …" was raised with no one listening and the header kept
    /// its initial "Démarrage…". The UI seeds itself from this.</summary>
    public string? LastStatusMessage => _lastStatusMessage;

    public bool IsConnected => _serialService.IsConnected;

    private void RaiseStatus(string message)
    {
        _lastStatusMessage = message; // before the event, so a late subscriber never reads an older one
        StatusMessageChanged?.Invoke(message);
    }

    public DeejOrchestrator(IAudioService audioService, IOsdService osdService)
    {
        _configService = new ConfigService();
        _serialService = new SerialService();
        _audioService = audioService;
        _osdService = osdService;
        _ledController = new LedController(_serialService, _audioService, _configService.Config.Channels);
        _osdService.UpdateConfig(_configService.Config.Osd);
        _audioService.SetMappedProcesses(AudioStateHelper.MappedProcessNames(_configService.Config.Channels));

        SetupEventHandlers();
    }

    private void SetupEventHandlers()
    {
        _serialService.PotentiometerChanged += OnPotentiometerChanged;
        _serialService.EncoderChanged += OnEncoderChanged;
        _serialService.ButtonClicked += OnButtonClicked;
        _serialService.ConnectionChanged += OnConnectionChanged;
        _serialService.StatusChanged += OnSerialStatusChanged;
        _serialService.RawLineReceived += OnRawLineReceived;
        _serialService.RawLineSent += OnRawLineSent;
        _serialService.RawDataReceived += OnRawDataReceived;
        _configService.ConfigLoaded += OnConfigLoaded;
    }

    /// <summary>
    /// Boots audio + config, then starts the LED poller and the serial link. The serial link
    /// retries on its own in the background if the device isn't plugged in yet or drops later,
    /// so this app behaves like the tray-resident listener it's meant to be: no manual "Connect"
    /// click required after every launch.
    /// </summary>
    public async Task InitializeAsync()
    {
        try
        {
            RaiseStatus("Initialisation de l'audio…");
            _audioService.Initialize();

            RaiseStatus("Chargement de la configuration…");
            await _configService.LoadConfigAsync();

            _ledController.Start();

            var config = _configService.Config;
            await _serialService.StartAsync(config.ComPort, config.BaudRate);
        }
        catch (Exception ex)
        {
            RaiseStatus($"Erreur d'initialisation : {ex.Message}");
            throw;
        }
    }

    /// <summary>Manually (re)connects to a specific port/baud, e.g. from the Connection page.</summary>
    public Task StartAsync(string port, int baud)
    {
        RaiseStatus($"Connexion à {port}…");
        return _serialService.StartAsync(port, baud);
    }

    /// <summary>Manually disconnects. The LED poller keeps running (LED sends just no-op while
    /// disconnected) so it resumes instantly if the link comes back.</summary>
    public async Task StopAsync()
    {
        RaiseStatus("Déconnexion…");
        await _serialService.StopAsync();
    }

    private void OnPotentiometerChanged(PotentiometerEvent e)
    {
        DebugLog?.Invoke($"RX P channel={e.ChannelId} value={e.Value}");
        var channel = FindChannel(e.ChannelId);
        if (channel == null)
        {
            DebugLog?.Invoke($"DROP P channel={e.ChannelId}: channel not found");
            return;
        }
        if (!string.Equals(channel.Input, ChannelInput.Pot, StringComparison.OrdinalIgnoreCase))
        {
            DebugLog?.Invoke($"DROP P channel={e.ChannelId}: input={channel.Input}, expected=pot");
            return;
        }

        bool isSync;
        lock (_potSyncLock) isSync = _awaitingPotSync.Remove(e.ChannelId);

        var now = DateTime.UtcNow;
        if (_potSmoother.OnReading(e.ChannelId, e.Value, now, out var rawToApply))
        {
            CancelPotFlush(e.ChannelId);
            ApplyVolumeChange(channel, PotSmoother.ToVolumePercent(rawToApply, channel.Invert), showOsd: !isSync);
        }
        else
        {
            SchedulePotFlush(e.ChannelId);
        }
    }

    private void SchedulePotFlush(int channelId)
    {
        lock (_potFlushLock)
        {
            CancelPotFlush_NoLock(channelId);

            var cts = new CancellationTokenSource();
            _potFlushTokens[channelId] = cts;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(PotSmoother.UpdateRateMs, cts.Token);
                    FlushPendingPot(channelId);
                }
                catch (OperationCanceledException)
                {
                    // Normal when superseded by a newer value.
                }
            });
        }
    }

    private void CancelPotFlush(int channelId)
    {
        lock (_potFlushLock) CancelPotFlush_NoLock(channelId);
    }

    private void CancelPotFlush_NoLock(int channelId)
    {
        if (_potFlushTokens.TryGetValue(channelId, out var existing))
        {
            existing.Cancel();
            existing.Dispose();
            _potFlushTokens.Remove(channelId);
        }
    }

    private void FlushPendingPot(int channelId)
    {
        CancelPotFlush(channelId); // this flush has fired; drop the token bookkeeping either way

        var channel = FindChannel(channelId);
        if (channel == null || !string.Equals(channel.Input, ChannelInput.Pot, StringComparison.OrdinalIgnoreCase))
            return;

        var raw = _potSmoother.Flush(channelId, DateTime.UtcNow);
        if (raw is int r)
            ApplyVolumeChange(channel, PotSmoother.ToVolumePercent(r, channel.Invert));
    }

    private void OnEncoderChanged(EncoderEvent e)
    {
        DebugLog?.Invoke($"RX E channel={e.ChannelId} delta={e.Delta}");
        var channel = FindChannel(e.ChannelId);
        if (channel == null)
        {
            DebugLog?.Invoke($"DROP E channel={e.ChannelId}: channel not found");
            return;
        }
        if (!string.Equals(channel.Input, ChannelInput.Encoder, StringComparison.OrdinalIgnoreCase))
        {
            DebugLog?.Invoke($"DROP E channel={e.ChannelId}: input={channel.Input}, expected=encoder");
            return;
        }

        var now = DateTime.UtcNow;
        var cached = _encoderTracker.TryGetCached(e.ChannelId, now);
        float currentVolume;
        if (cached is float cachedVolume)
        {
            currentVolume = cachedVolume;
            DebugLog?.Invoke($"BASE E channel={e.ChannelId} source=cache value={currentVolume:F3}");
        }
        else
        {
            currentVolume = GetVolume(channel);
            DebugLog?.Invoke($"BASE E channel={e.ChannelId} source=audio value={currentVolume:F3}");
        }

        var newVolume = EncoderVolumeTracker.ComputeNewVolume(currentVolume, e.Delta, channel.Step);
        DebugLog?.Invoke(
            $"APPLY E channel={e.ChannelId} target={channel.TargetType}:{channel.Target} " +
            $"step={channel.Step} current={currentVolume:F3} change={newVolume - currentVolume:F3} new={newVolume:F3}");

        ApplyVolumeChange(channel, newVolume);
        _encoderTracker.Record(e.ChannelId, newVolume, now);
    }

    private void OnButtonClicked(ClickEvent e)
    {
        DebugLog?.Invoke($"RX C channel={e.ChannelId}");
        var channel = FindChannel(e.ChannelId);
        if (channel == null) return;

        ToggleMute(channel);

        var state = _audioService.GetChannelState(channel);
        _osdService.ShowVolumeChange(state);
    }

    private Channel? FindChannel(int channelId)
        => _configService.Config.Channels.FirstOrDefault(c => c.Id == channelId);

    // ── Target-type dispatch (master / process / others) ─────────────────
    private float GetVolume(Channel channel) => channel.TargetType switch
    {
        ChannelTargetType.Master => _audioService.GetMasterVolume(),
        ChannelTargetType.Others => _audioService.GetOthersVolume(),
        _ => _audioService.GetProcessVolume(channel.Target),
    };

    private void SetVolume(Channel channel, float volume)
    {
        switch (channel.TargetType)
        {
            case ChannelTargetType.Master: _audioService.SetMasterVolume(volume); break;
            case ChannelTargetType.Others: _audioService.SetOthersVolume(volume); break;
            default: _audioService.SetProcessVolume(channel.Target, volume); break;
        }
    }

    private void ToggleMute(Channel channel)
    {
        switch (channel.TargetType)
        {
            case ChannelTargetType.Master: _audioService.ToggleMasterMute(); break;
            case ChannelTargetType.Others: _audioService.ToggleOthersMute(); break;
            default: _audioService.ToggleProcessMute(channel.Target); break;
        }
    }

    private void ApplyVolumeChange(Channel channel, float volume, bool showOsd = true)
    {
        var clamped = Math.Clamp(volume, 0f, 1f);
        SetVolume(channel, clamped);

        var state = _audioService.GetChannelState(channel);
        DebugLog?.Invoke(
            $"STATE channel={channel.Id} target={channel.TargetType}:{channel.Target} " +
            $"volume={state.Volume:F1}% muted={state.IsMuted} active={state.IsActive}");
        if (showOsd) _osdService.ShowVolumeChange(state);
    }

    private void OnConnectionChanged(bool isConnected)
    {
        if (isConnected)
        {
            // The board (re)booted: it's about to report every pot's position, and its LEDs
            // are blank. Forget what was last applied/sent so both get fully re-synced.
            var ids = _configService.Config.Channels.Select(c => c.Id).ToList();
            lock (_potSyncLock)
            {
                _awaitingPotSync.Clear();
                _awaitingPotSync.UnionWith(ids);
            }
            foreach (var id in ids) _potSmoother.Forget(id);
            _ledController.ResendAll();
        }
        ConnectionStatusChanged?.Invoke(isConnected);
    }

    private void OnSerialStatusChanged(string message)
    {
        RaiseStatus(message);
    }

    private void OnRawLineReceived(string line)
    {
        DebugLog?.Invoke($"SERIAL RX: {line}");
    }

    private void OnRawLineSent(string line)
    {
        DebugLog?.Invoke($"SERIAL TX: {line}");
    }

    private void OnRawDataReceived(string raw)
    {
        DebugLog?.Invoke($"SERIAL RAW: {EscapeControlChars(raw)}");
    }

    private static string EscapeControlChars(string input)
    {
        return input
            .Replace("\r", "\\r")
            .Replace("\n", "\\n");
    }

    private void OnConfigLoaded(DeejConfig config)
    {
        _osdService.UpdateConfig(config.Osd);
        _audioService.SetMappedProcesses(AudioStateHelper.MappedProcessNames(config.Channels));
        _ledController.UpdateChannels(config.Channels);
    }

    public static List<string> GetAvailablePorts()
        => System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p).ToList();

    public List<string> GetRunningAudioProcesses()
        => _audioService.GetRunningAudioProcesses();

    public void SendLine(string line) => _serialService.SendLine(line);

    public void ToggleChannelMute(int channelId)
    {
        var ch = FindChannel(channelId);
        if (ch == null) return;
        ToggleMute(ch);
        var state = _audioService.GetChannelState(ch);
        _osdService.ShowVolumeChange(state);
    }

    /// <summary>Sets a channel's volume (0..1) from the UI. Meant for encoder channels: they
    /// have no absolute hardware position, so the UI can drive them without fighting the
    /// device (a pot would snap back on its next reading). No OSD: the user is looking at
    /// the app. The encoder cache is updated so the next tick starts from this value.</summary>
    public void SetChannelVolume(int channelId, float volume)
    {
        var ch = FindChannel(channelId);
        if (ch == null) return;
        var clamped = Math.Clamp(volume, 0f, 1f);
        SetVolume(ch, clamped);
        _encoderTracker.Record(channelId, clamped, DateTime.UtcNow);
    }

    public ConfigService GetConfigService() => _configService;
    public bool GetConnectionStatus() => _serialService.IsConnected;

    public List<ChannelState> GetAllChannelStates()
    {
        return _configService.Config.Channels
            .Select(c => _audioService.GetChannelState(c))
            .ToList();
    }

    public void Dispose()
    {
        lock (_potFlushLock)
        {
            foreach (var cts in _potFlushTokens.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _potFlushTokens.Clear();
        }

        // Stop the LED poller (and let it push a final "Off" to the device) *before* tearing
        // down the serial link — the other way round, the link is already gone and the Off
        // sends are no-ops, so the device is left showing whatever it last displayed.
        _ledController.Dispose();

        // Safe to block here: every await inside SerialService's run loop is
        // ConfigureAwait(false), so this can't deadlock even when called from the UI thread.
        _serialService.Dispose();
        _osdService.Dispose();
        _audioService.Dispose();
    }
}
