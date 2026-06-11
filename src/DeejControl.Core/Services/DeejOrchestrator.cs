using DeejControl.Models;

namespace DeejControl.Services;

public class DeejOrchestrator : IDisposable
{
    private readonly ConfigService _configService;
    private readonly SerialService _serialService;
    private readonly IAudioService _audioService;
    private readonly IOsdService _osdService;
    private readonly LedController _ledController;

    private readonly Dictionary<int, DateTime> _lastPotUpdate = new();
    private readonly Dictionary<int, int> _lastAppliedPotValue = new();
    private readonly Dictionary<int, int> _latestPotValue = new();
    private readonly Dictionary<int, CancellationTokenSource> _potFlushTokens = new();
    private readonly Dictionary<int, float> _lastEncoderAppliedVolume = new();
    private readonly Dictionary<int, DateTime> _lastEncoderAppliedAt = new();
    private readonly object _potLock = new();
    private const int PotJitterThreshold = 5; // Minimum change to apply
    private const int PotUpdateRateMs = 50; // Max update rate
    private const int PotMinRaw = 0;
    private const int PotMaxRaw = 1023;
    private const int PotEdgeThreshold = 10; // Always allow near endpoints
    private const int EncoderVolumeCacheMs = 250;

    public event Action<bool>? ConnectionStatusChanged;
    public event Action<string>? StatusMessageChanged;
    public event Action<string>? DebugLog;

    public bool IsConnected => _serialService.IsConnected;

    public DeejOrchestrator(IAudioService audioService, IOsdService osdService)
    {
        _configService = new ConfigService();
        _serialService = new SerialService();
        _audioService = audioService;
        _osdService = osdService;
        _ledController = new LedController(_serialService, _audioService, _configService.Config.Channels);
        _osdService.UpdateConfig(_configService.Config.Osd);

        SetupEventHandlers();
    }

    private void SetupEventHandlers()
    {
        _serialService.PotentiometerChanged += OnPotentiometerChanged;
        _serialService.EncoderChanged += OnEncoderChanged;
        _serialService.ButtonClicked += OnButtonClicked;
        _serialService.ConnectionChanged += OnConnectionChanged;
        _serialService.RawLineReceived += OnRawLineReceived;
        _serialService.RawLineSent += OnRawLineSent;
        _serialService.RawDataReceived += OnRawDataReceived;
        _configService.ConfigLoaded += OnConfigLoaded;
    }

    public async Task InitializeAsync()
    {
        try
        {
            StatusMessageChanged?.Invoke("Initializing audio service...");
            _audioService.Initialize();

            StatusMessageChanged?.Invoke("Loading configuration...");
            await _configService.LoadConfigAsync();

            StatusMessageChanged?.Invoke("Ready");
        }
        catch (Exception ex)
        {
            StatusMessageChanged?.Invoke($"Initialization error: {ex.Message}");
            throw;
        }
    }

    public async Task StartAsync()
    {
        try
        {
            var config = _configService.Config;
            StatusMessageChanged?.Invoke($"Connecting to {config.ComPort}...");

            await _serialService.StartAsync(config.ComPort, config.BaudRate);
            _ledController.Start();

            StatusMessageChanged?.Invoke("Connected and running");
        }
        catch (Exception ex)
        {
            StatusMessageChanged?.Invoke($"Connection error: {ex.Message}");
            throw;
        }
    }

    public async Task StartAsync(string port, int baud)
    {
        try
        {
            StatusMessageChanged?.Invoke($"Connecting to {port}...");
            await _serialService.StartAsync(port, baud);
            _ledController.Start();
            StatusMessageChanged?.Invoke("Connected and running");
        }
        catch (Exception ex)
        {
            StatusMessageChanged?.Invoke($"Connection error: {ex.Message}");
            throw;
        }
    }

    public async Task StopAsync()
    {
        StatusMessageChanged?.Invoke("Disconnecting...");

        _ledController.Stop();
        await _serialService.StopAsync();

        StatusMessageChanged?.Invoke("Disconnected");
    }

    private void OnPotentiometerChanged(PotentiometerEvent e)
    {
        DebugLog?.Invoke($"RX P channel={e.ChannelId} value={e.Value}");
        var channel = _configService.Config.Channels.FirstOrDefault(c => c.Id == e.ChannelId);
        if (channel == null)
        {
            DebugLog?.Invoke($"DROP P channel={e.ChannelId}: channel not found");
            return;
        }
        if (!string.Equals(channel.Input, "pot", StringComparison.OrdinalIgnoreCase))
        {
            DebugLog?.Invoke($"DROP P channel={e.ChannelId}: input={channel.Input}, expected=pot");
            return;
        }

        var rawValue = Math.Clamp(e.Value, PotMinRaw, PotMaxRaw);
        var shouldApplyNow = false;
        var now = DateTime.UtcNow;

        lock (_potLock)
        {
            _latestPotValue[e.ChannelId] = rawValue;

            if (!_lastPotUpdate.TryGetValue(e.ChannelId, out var lastUpdate))
            {
                shouldApplyNow = true;
            }
            else
            {
                var elapsedMs = (now - lastUpdate).TotalMilliseconds;
                var lastApplied = _lastAppliedPotValue.TryGetValue(e.ChannelId, out var v) ? v : rawValue;
                var diff = Math.Abs(rawValue - lastApplied);
                var nearEndpoint = IsNearPotEndpoint(rawValue);

                shouldApplyNow = nearEndpoint || (elapsedMs >= PotUpdateRateMs && diff >= PotJitterThreshold);
            }

            if (shouldApplyNow)
            {
                ApplyPotValue(channel, rawValue, now);
                CancelPotFlush_NoLock(e.ChannelId);
            }
            else
            {
                SchedulePotFlush_NoLock(e.ChannelId);
            }
        }
    }

    private static bool IsNearPotEndpoint(int rawValue)
    {
        return rawValue <= PotMinRaw + PotEdgeThreshold || rawValue >= PotMaxRaw - PotEdgeThreshold;
    }

    private void ApplyPotValue(Channel channel, int rawValue, DateTime appliedAt)
    {
        if (channel.Invert)
        {
            rawValue = PotMaxRaw - rawValue;
        }

        // Map 0-1023 to 0-1
        var volumePercent = rawValue / (float)PotMaxRaw;
        _lastPotUpdate[channel.Id] = appliedAt;
        _lastAppliedPotValue[channel.Id] = Math.Clamp(effectiveRawForTracking(channel, rawValue), PotMinRaw, PotMaxRaw);
        ApplyVolumeChange(channel, volumePercent);
    }

    private static int effectiveRawForTracking(Channel channel, int mappedRaw)
    {
        // Store a comparable value in the same "physical raw" frame used by incoming events.
        return channel.Invert ? PotMaxRaw - mappedRaw : mappedRaw;
    }

    private void SchedulePotFlush_NoLock(int channelId)
    {
        CancelPotFlush_NoLock(channelId);

        var cts = new CancellationTokenSource();
        _potFlushTokens[channelId] = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(PotUpdateRateMs, cts.Token);
                FlushPendingPot(channelId);
            }
            catch (OperationCanceledException)
            {
                // Normal when superseded by a newer value.
            }
        });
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
        Channel? channel;
        int latestRaw;
        DateTime now;

        lock (_potLock)
        {
            channel = _configService.Config.Channels.FirstOrDefault(c => c.Id == channelId);
            if (channel == null || !string.Equals(channel.Input, "pot", StringComparison.OrdinalIgnoreCase))
            {
                CancelPotFlush_NoLock(channelId);
                return;
            }

            if (!_latestPotValue.TryGetValue(channelId, out latestRaw))
            {
                CancelPotFlush_NoLock(channelId);
                return;
            }

            var lastApplied = _lastAppliedPotValue.TryGetValue(channelId, out var v) ? v : latestRaw;
            var diff = Math.Abs(latestRaw - lastApplied);

            if (diff < PotJitterThreshold && !IsNearPotEndpoint(latestRaw))
            {
                CancelPotFlush_NoLock(channelId);
                return;
            }

            now = DateTime.UtcNow;
            ApplyPotValue(channel, latestRaw, now);
            CancelPotFlush_NoLock(channelId);
        }
    }

    private void OnEncoderChanged(EncoderEvent e)
    {
        DebugLog?.Invoke($"RX E channel={e.ChannelId} delta={e.Delta}");
        var channel = _configService.Config.Channels.FirstOrDefault(c => c.Id == e.ChannelId);
        if (channel == null)
        {
            DebugLog?.Invoke($"DROP E channel={e.ChannelId}: channel not found");
            return;
        }
        if (!string.Equals(channel.Input, "encoder", StringComparison.OrdinalIgnoreCase))
        {
            DebugLog?.Invoke($"DROP E channel={e.ChannelId}: input={channel.Input}, expected=encoder");
            return;
        }

        var now = DateTime.UtcNow;
        float currentVolume;
        if (_lastEncoderAppliedAt.TryGetValue(e.ChannelId, out var lastAppliedAt) &&
            (now - lastAppliedAt).TotalMilliseconds <= EncoderVolumeCacheMs &&
            _lastEncoderAppliedVolume.TryGetValue(e.ChannelId, out var cachedVolume))
        {
            currentVolume = cachedVolume;
            DebugLog?.Invoke($"BASE E channel={e.ChannelId} source=cache value={currentVolume:F3}");
        }
        else
        {
            if (channel.TargetType == "master")
            {
                currentVolume = _audioService.GetMasterVolume();
            }
            else
            {
                currentVolume = _audioService.GetProcessVolume(channel.Target);
            }

            DebugLog?.Invoke($"BASE E channel={e.ChannelId} source=audio value={currentVolume:F3}");
        }

        var volumeChange = (float)e.Delta * channel.Step / 100f;
        var newVolume = Math.Clamp(currentVolume + volumeChange, 0f, 1f);
        DebugLog?.Invoke(
            $"APPLY E channel={e.ChannelId} target={channel.TargetType}:{channel.Target} " +
            $"step={channel.Step} current={currentVolume:F3} change={volumeChange:F3} new={newVolume:F3}");

        ApplyVolumeChange(channel, newVolume);
        _lastEncoderAppliedVolume[e.ChannelId] = newVolume;
        _lastEncoderAppliedAt[e.ChannelId] = now;
    }

    private void OnButtonClicked(ClickEvent e)
    {
        DebugLog?.Invoke($"RX C channel={e.ChannelId}");
        var channel = _configService.Config.Channels.FirstOrDefault(c => c.Id == e.ChannelId);
        if (channel == null) return;

        if (channel.TargetType == "master")
        {
            _audioService.ToggleMasterMute();
        }
        else
        {
            _audioService.ToggleProcessMute(channel.Target);
        }

        // Show OSD for mute toggle
        var state = _audioService.GetChannelState(channel);
        _osdService.ShowVolumeChange(state);
    }

    private void ApplyVolumeChange(Channel channel, float volume)
    {
        var clamped = Math.Clamp(volume, 0f, 1f);
        if (channel.TargetType == "master")
        {
            _audioService.SetMasterVolume(clamped);
        }
        else
        {
            _audioService.SetProcessVolume(channel.Target, clamped);
        }

        // Show OSD
        var state = _audioService.GetChannelState(channel);
        DebugLog?.Invoke(
            $"STATE channel={channel.Id} target={channel.TargetType}:{channel.Target} " +
            $"volume={state.Volume:F1}% muted={state.IsMuted} active={state.IsActive}");
        _osdService.ShowVolumeChange(state);
    }

    private void OnConnectionChanged(bool isConnected)
    {
        ConnectionStatusChanged?.Invoke(isConnected);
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
        _ledController.UpdateChannels(config.Channels);
    }

    public static List<string> GetAvailablePorts()
        => System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p).ToList();

    public List<string> GetRunningAudioProcesses()
        => _audioService.GetRunningAudioProcesses();

    public void SendLine(string line) => _serialService.SendLine(line);

    public void ToggleChannelMute(int channelId)
    {
        var ch = _configService.Config.Channels.FirstOrDefault(c => c.Id == channelId);
        if (ch == null) return;
        if (ch.TargetType == "master")
            _audioService.ToggleMasterMute();
        else
            _audioService.ToggleProcessMute(ch.Target);
        var state = _audioService.GetChannelState(ch);
        _osdService.ShowVolumeChange(state);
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
        lock (_potLock)
        {
            foreach (var cts in _potFlushTokens.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _potFlushTokens.Clear();
        }

        StopAsync().Wait();
        _osdService.Dispose();
        _ledController.Dispose();
        _serialService.Dispose();
        _audioService.Dispose();
    }
}
