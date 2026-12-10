using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Threading;
using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.ViewModels;

/// <summary>Minimal INotifyPropertyChanged base shared by the view models below.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public class MainViewModel : ObservableObject, IDisposable
{
    private const int LogMax = 500;

    private readonly DeejOrchestrator _orchestrator;
    private readonly DispatcherTimer _updateTimer;
    private ConfigService Config => _orchestrator.GetConfigService();

    // ── Navigation ─────────────────────────────────────────────
    private string _activeTab = "mixer";
    /// <summary>"mixer" | "assign" | "device" (bound two-way by the header's segmented nav).</summary>
    public string ActiveTab
    {
        get => _activeTab;
        set
        {
            if (!SetProperty(ref _activeTab, value)) return;
            OnPropertyChanged(nameof(IsMixerTab));
            OnPropertyChanged(nameof(IsAssignTab));
            OnPropertyChanged(nameof(IsDeviceTab));
            if (IsAssignTab) RefreshProcesses();
        }
    }
    public bool IsMixerTab  => ActiveTab == "mixer";
    public bool IsAssignTab => ActiveTab == "assign";
    public bool IsDeviceTab => ActiveTab == "device";

    /// <summary>Set by App when the main window is shown/hidden: no point polling audio
    /// state for a window sitting in the tray.</summary>
    private bool _uiVisible;
    public bool UiVisible
    {
        get => _uiVisible;
        set { if (SetProperty(ref _uiVisible, value) && value) UpdateChannelStates(); }
    }

    // ── Status ─────────────────────────────────────────────────
    private string _statusMessage = "Démarrage…";
    public string StatusMessage
    {
        get => _statusMessage;
        set { if (SetProperty(ref _statusMessage, value)) OnPropertyChanged(nameof(ConnectionSubtitle)); }
    }

    private bool _isConnected;
    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (!SetProperty(ref _isConnected, value)) return;
            OnPropertyChanged(nameof(ConnectionSubtitle));
            _sendSerialCommand.RaiseCanExecuteChanged();
        }
    }

    // ── Mixer ──────────────────────────────────────────────────
    public ObservableCollection<ChannelStateViewModel> ChannelStates { get; } = new();
    public bool HasChannels => ChannelStates.Count > 0;
    public ICommand MuteChannelCommand { get; }
    public ICommand EditChannelByIdCommand { get; }

    // ── Device / connection ────────────────────────────────────
    public ObservableCollection<string> AvailablePorts { get; } = new();

    private string _selectedPort = ConfigService.DefaultPort();
    public string SelectedPort
    {
        get => _selectedPort;
        set => SetProperty(ref _selectedPort, value ?? "");
    }

    private int _selectedBaud = 115200;
    public int SelectedBaud
    {
        get => _selectedBaud;
        set => SetProperty(ref _selectedBaud, value);
    }

    public static int[] BaudRates { get; } = { 9600, 19200, 38400, 57600, 115200 };

    public string PortPlaceholder => ConfigService.DefaultPort();

    public string ConnectionSubtitle => IsConnected
        ? $"{Config.Config.ComPort} · {Config.Config.BaudRate} bauds"
        : StatusMessage;

    // ── Start with the system (Appareil tab, see AutostartService) ──
    private bool _startWithSystem = true;
    public bool StartWithSystem
    {
        get => _startWithSystem;
        set
        {
            if (!SetProperty(ref _startWithSystem, value)) return;
            if (Config.Config.StartWithSystem == value) return; // just reloaded from config
            _ = SaveStartWithSystemAsync(value);
        }
    }

    public bool StartWithSystemAvailable => AutostartService.IsAvailable;

    private string _startWithSystemNote = AutostartService.UnavailableReason ?? StartWithSystemHint;
    public string StartWithSystemNote
    {
        get => _startWithSystemNote;
        private set => SetProperty(ref _startWithSystemNote, value);
    }

    private const string StartWithSystemHint = "À l'ouverture de session, l'app démarre dans la zone de notification, sans fenêtre";

    private async Task SaveStartWithSystemAsync(bool value)
    {
        try
        {
            var next = Config.Config.Clone();
            next.StartWithSystem = value;
            Config.UpdateConfig(next);
            await Config.SaveConfigAsync();
        }
        catch (Exception ex) { StatusMessage = $"Erreur d'enregistrement : {ex.Message}"; }
        ShowStartWithSystemResult(await Task.Run(() => AutostartService.Apply(value)));
    }

    /// <summary>Result of <see cref="AutostartService.Apply"/> (null = fine), shown under the
    /// switch — also for the sync done at startup, whose failure was otherwise invisible.</summary>
    public void ShowStartWithSystemResult(string? error) =>
        StartWithSystemNote = error == null
            ? AutostartService.UnavailableReason ?? StartWithSystemHint
            : $"Échec : {error}";

    /// <summary>Version + auto-update (Appareil tab). Set by App before the window exists.</summary>
    public UpdateViewModel Updates { get; set; } = new(null);

    public ICommand ReconnectCommand    { get; }
    public ICommand DisconnectCommand   { get; }
    public ICommand RefreshPortsCommand { get; }

    // ── Serial monitor ─────────────────────────────────────────
    public ObservableCollection<LogLineViewModel> LogEntries { get; } = new();

    private bool _autoScrollEnabled = true;
    public bool AutoScrollEnabled
    {
        get => _autoScrollEnabled;
        set => SetProperty(ref _autoScrollEnabled, value);
    }

    private string _sendText = "";
    public string SendText
    {
        get => _sendText;
        set { if (SetProperty(ref _sendText, value)) _sendSerialCommand.RaiseCanExecuteChanged(); }
    }

    public ICommand ClearLogCommand      { get; }
    public ICommand SendSerialCommand => _sendSerialCommand;
    private readonly RelayCommand _sendSerialCommand;

    // ── Assignations ───────────────────────────────────────────
    /// <summary>One row per saved channel (mirrors config.json), sorted by slot.</summary>
    public ObservableCollection<ChannelEditViewModel> ConfigChannels { get; } = new();

    private ChannelEditViewModel? _selectedConfigChannel;
    public ChannelEditViewModel? SelectedConfigChannel
    {
        get => _selectedConfigChannel;
        set
        {
            if (!SetProperty(ref _selectedConfigChannel, value)) return;
            if (value != null)
            {
                ChannelDraft = value.Clone();
                IsNewChannel = false;
                DraftError = "";
            }
        }
    }

    private ChannelEditViewModel? _channelDraft;
    /// <summary>Working copy being edited; only reaches the config on Save.</summary>
    public ChannelEditViewModel? ChannelDraft
    {
        get => _channelDraft;
        private set
        {
            if (_channelDraft != null) _channelDraft.PropertyChanged -= OnDraftChanged;
            if (!SetProperty(ref _channelDraft, value)) return;
            if (_channelDraft != null) _channelDraft.PropertyChanged += OnDraftChanged;
            OnPropertyChanged(nameof(IsEditingChannel));
            RebuildAudioApps();
        }
    }
    public bool IsEditingChannel => ChannelDraft != null;

    private bool _isNewChannel;
    public bool IsNewChannel
    {
        get => _isNewChannel;
        private set => SetProperty(ref _isNewChannel, value);
    }

    private string _draftError = "";
    public string DraftError
    {
        get => _draftError;
        private set => SetProperty(ref _draftError, value);
    }

    public ICommand AddChannelCommand       { get; }
    public ICommand SaveDraftCommand        { get; }
    public ICommand CancelDraftCommand      { get; }
    public ICommand DeleteDraftCommand      { get; }
    public ICommand RefreshProcessesCommand { get; }
    public ICommand AssignProcessCommand    { get; }

    private List<string> _runningProcesses = new();
    public ObservableCollection<AudioAppViewModel> AudioApps { get; } = new();
    public bool HasAudioApps => AudioApps.Count > 0;

    // ──────────────────────────────────────────────────────────
    public MainViewModel(DeejOrchestrator orchestrator)
    {
        _orchestrator = orchestrator;

        MuteChannelCommand     = new RelayCommand<int>(id => { _orchestrator.ToggleChannelMute(id); UpdateChannelStates(); });
        EditChannelByIdCommand = new RelayCommand<int>(EditChannelById);

        ReconnectCommand    = new AsyncRelayCommand(ReconnectAsync);
        DisconnectCommand   = new AsyncRelayCommand(DisconnectAsync);
        RefreshPortsCommand = new RelayCommand(RefreshPorts);

        ClearLogCommand      = new RelayCommand(() => LogEntries.Clear());
        _sendSerialCommand   = new RelayCommand(SendSerial, () => IsConnected && !string.IsNullOrWhiteSpace(SendText));

        AddChannelCommand       = new RelayCommand(AddChannel);
        SaveDraftCommand        = new RelayCommand(SaveDraft);
        CancelDraftCommand      = new RelayCommand(CancelDraft);
        DeleteDraftCommand      = new RelayCommand(DeleteDraft);
        RefreshProcessesCommand = new RelayCommand(RefreshProcesses);
        AssignProcessCommand    = new RelayCommand<string>(AssignProcess);

        ChannelStates.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChannels));
        AudioApps.CollectionChanged     += (_, _) => OnPropertyChanged(nameof(HasAudioApps));

        _orchestrator.ConnectionStatusChanged += OnConnectionStatusChanged;
        _orchestrator.StatusMessageChanged    += OnStatusMessageChanged;
        _orchestrator.DebugLog                += OnDebugLog;
        // The serial link starts before this VM exists and may already be up: catch up on both
        // the state and the last status text (otherwise the header stays on "Démarrage…").
        IsConnected = _orchestrator.IsConnected;
        if (_orchestrator.LastStatusMessage is { } lastStatus) StatusMessage = lastStatus;

        // 5 Hz: fast enough for the faders to follow an encoder being turned. Skipped while
        // the window is hidden (see UiVisible).
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _updateTimer.Tick += (_, _) => { if (UiVisible) UpdateChannelStates(); };
        _updateTimer.Start();

        LoadFromConfig();
        RefreshPorts();
    }

    /// <summary>Waits for the orchestrator's startup (already kicked off by App.StartCore
    /// before the UI existed), then loads what it produced.</summary>
    public async Task InitializeAsync(Task orchestratorInit)
    {
        try
        {
            await orchestratorInit;
            LoadFromConfig();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Échec du démarrage : {ex.Message}";
        }
    }

    private void LoadFromConfig()
    {
        var config = Config.Config;

        SelectedPort = config.ComPort;
        SelectedBaud = config.BaudRate;
        StartWithSystem = config.StartWithSystem;

        var keepId = SelectedConfigChannel?.Slot;
        ConfigChannels.Clear();
        foreach (var ch in config.Channels.OrderBy(c => c.Id))
            ConfigChannels.Add(new ChannelEditViewModel(ch));

        ChannelDraft = null;
        IsNewChannel = false;
        _selectedConfigChannel = null;
        SelectedConfigChannel = ConfigChannels.FirstOrDefault(c => c.Slot == keepId) ?? ConfigChannels.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedConfigChannel));
        UpdateChannelStates();
    }

    // ── Connection ─────────────────────────────────────────────
    private async Task ReconnectAsync()
    {
        try
        {
            var next = Config.Config.Clone();
            next.ComPort  = SelectedPort.Trim();
            next.BaudRate = SelectedBaud;
            Config.UpdateConfig(next);
            await Config.SaveConfigAsync();
            await _orchestrator.StartAsync(next.ComPort, next.BaudRate);
        }
        catch (Exception ex) { StatusMessage = $"Connexion impossible : {ex.Message}"; }
    }

    private async Task DisconnectAsync()
    {
        try { await _orchestrator.StopAsync(); }
        catch (Exception ex) { StatusMessage = $"Erreur de déconnexion : {ex.Message}"; }
    }

    private void RefreshPorts()
    {
        var ports = DeejOrchestrator.GetAvailablePorts();
        AvailablePorts.Clear();
        foreach (var p in ports) AvailablePorts.Add(p);
        // Only fill an empty field: never replace the configured port by whatever is listed first.
        if (string.IsNullOrWhiteSpace(SelectedPort) && AvailablePorts.Count > 0)
            SelectedPort = AvailablePorts[0];
    }

    // ── Assignations ───────────────────────────────────────────
    private void EditChannelById(int id)
    {
        ActiveTab = "assign";
        var row = ConfigChannels.FirstOrDefault(c => c.Slot == id);
        if (row != null) SelectedConfigChannel = row;
    }

    private void AddChannel()
    {
        var nextSlot = ConfigChannels.Count > 0 ? ConfigChannels.Max(c => c.Slot) + 1 : 0;
        SelectedConfigChannel = null;
        ChannelDraft = new ChannelEditViewModel
        {
            Slot = nextSlot, Name = "", Input = ChannelInput.Pot, TargetType = ChannelTargetType.Process, Target = "",
        };
        IsNewChannel = true;
        DraftError = "";
        ActiveTab = "assign";
        RefreshProcesses();
    }

    private string? ValidateDraft(ChannelEditViewModel d)
    {
        if (string.IsNullOrWhiteSpace(d.Name)) return "Donnez un nom au canal.";
        if (!d.HasSlotText) return "Indiquez l'index sur la carte.";
        if (d.IsEncoder && !d.HasStepText) return "Indiquez le pas par cran.";
        if (ConfigChannels.Any(c => c.EditorId != d.EditorId && c.Slot == d.Slot))
            return $"L'index {d.Slot} est déjà utilisé par un autre canal.";
        if (d.IsProcess && string.IsNullOrWhiteSpace(d.Target)) return "Indiquez le processus à piloter.";
        if (d.IsEncoder && d.Step <= 0) return "Le pas doit être supérieur à 0.";
        return null;
    }

    private void SaveDraft()
    {
        var draft = ChannelDraft;
        if (draft == null) return;

        draft.Name = draft.Name.Trim();
        draft.Target = AudioStateHelper.NormalizeProcessName(draft.Target);
        if (ValidateDraft(draft) is { } error) { DraftError = error; return; }

        var rows = ConfigChannels.ToList();
        var index = rows.FindIndex(c => c.EditorId == draft.EditorId);
        var saved = draft.Clone();
        if (index >= 0) rows[index] = saved; else rows.Add(saved);

        if (!TryPersist(rows, out error)) { DraftError = error; return; }

        ReplaceRows(rows);
        IsNewChannel = false;
        SelectedConfigChannel = saved;
    }

    private void CancelDraft()
    {
        DraftError = "";
        if (IsNewChannel || SelectedConfigChannel == null)
        {
            IsNewChannel = false;
            ChannelDraft = null;
            SelectedConfigChannel = ConfigChannels.FirstOrDefault();
        }
        else
        {
            ChannelDraft = SelectedConfigChannel.Clone(); // revert unsaved edits
        }
    }

    private void DeleteDraft()
    {
        var draft = ChannelDraft;
        if (draft == null || IsNewChannel) return;

        var rows = ConfigChannels.Where(c => c.EditorId != draft.EditorId).ToList();
        if (!TryPersist(rows, out var error)) { DraftError = error; return; }

        ReplaceRows(rows);
        ChannelDraft = null;
        _selectedConfigChannel = null;
        SelectedConfigChannel = ConfigChannels.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedConfigChannel));
    }

    /// <summary>Validates and applies the channel list to the live config, then writes
    /// config.json. Builds a fresh config instead of mutating Config.Config in place —
    /// UpdateConfig's rollback only works if callers hand it an object they own.</summary>
    private bool TryPersist(List<ChannelEditViewModel> rows, out string error)
    {
        error = "";
        try
        {
            var next = Config.Config.Clone();
            next.Channels = rows.Select(c => c.ToChannel()).ToList();
            Config.UpdateConfig(next);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        _ = SaveConfigFileAsync();
        UpdateChannelStates();
        return true;
    }

    private async Task SaveConfigFileAsync()
    {
        try { await Config.SaveConfigAsync(); }
        catch (Exception ex) { StatusMessage = $"Erreur d'enregistrement : {ex.Message}"; }
    }

    private void ReplaceRows(List<ChannelEditViewModel> rows)
    {
        _selectedConfigChannel = null; // the ListBox clears its selection while the list is rebuilt
        ConfigChannels.Clear();
        foreach (var r in rows.OrderBy(r => r.Slot)) ConfigChannels.Add(r);
        OnPropertyChanged(nameof(SelectedConfigChannel));
    }

    private void RefreshProcesses()
    {
        try { _runningProcesses = _orchestrator.GetRunningAudioProcesses(); }
        catch { _runningProcesses = new(); }
        RebuildAudioApps();
    }

    private void AssignProcess(string? name)
    {
        var draft = ChannelDraft;
        if (draft == null || string.IsNullOrWhiteSpace(name)) return;
        draft.TargetType = ChannelTargetType.Process;
        draft.Target = name;
        if (string.IsNullOrWhiteSpace(draft.Name))
            draft.Name = char.ToUpperInvariant(name[0]) + name[1..];
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChannelEditViewModel.Target) or nameof(ChannelEditViewModel.TargetType))
            RebuildAudioApps();
    }

    private void RebuildAudioApps()
    {
        var draft = ChannelDraft;
        AudioApps.Clear();
        foreach (var name in _runningProcesses.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var isHere = draft is { IsProcess: true } && SameProcess(draft.Target, name);
            var owner = ConfigChannels.FirstOrDefault(c =>
                c.EditorId != draft?.EditorId && c.IsProcess && SameProcess(c.Target, name));
            AudioApps.Add(new AudioAppViewModel
            {
                Name = name,
                IsHere = isHere,
                Owner = isHere ? "Ce canal" : owner?.DisplayName ?? "Libre",
                CanAssign = draft != null && !isHere,
            });
        }
    }

    private static bool SameProcess(string a, string b)
        => string.Equals(AudioStateHelper.NormalizeProcessName(a), AudioStateHelper.NormalizeProcessName(b),
                         StringComparison.OrdinalIgnoreCase);

    // ── Monitor ────────────────────────────────────────────────
    private void SendSerial()
    {
        if (!IsConnected || string.IsNullOrWhiteSpace(SendText)) return;
        _orchestrator.SendLine(SendText.Trim());
        SendText = "";
    }

    private void OnConnectionStatusChanged(bool connected)
        => Dispatcher.UIThread.Post(() => IsConnected = connected);

    private void OnStatusMessageChanged(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StatusMessage = message;
            AddLog("sys", message);
        });
    }

    private void OnDebugLog(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var dir = message.StartsWith("SERIAL RX:", StringComparison.Ordinal) ? "rx"
                    : message.StartsWith("SERIAL TX:", StringComparison.Ordinal) ? "tx"
                    : "sys";
            var data = dir == "sys" ? message : message[(message.IndexOf(": ", StringComparison.Ordinal) + 2)..];
            AddLog(dir, data);
        });
    }

    private void AddLog(string direction, string data)
    {
        LogEntries.Add(new LogLineViewModel(DateTime.Now.ToString("HH:mm:ss.fff"), direction, data));
        while (LogEntries.Count > LogMax) LogEntries.RemoveAt(0);
    }

    // ── Channel state polling ──────────────────────────────────
    private void UpdateChannelStates()
    {
        try
        {
            var channels = Config.Config.Channels;
            var states = _orchestrator.GetAllChannelStates();
            for (var i = 0; i < states.Count; i++)
            {
                var state = states[i];
                var cfg = channels.FirstOrDefault(c => c.Id == state.ChannelId);

                var existing = ChannelStates.FirstOrDefault(c => c.ChannelId == state.ChannelId);
                if (existing == null)
                {
                    existing = new ChannelStateViewModel(state.ChannelId, _orchestrator.SetChannelVolume);
                    ChannelStates.Insert(Math.Min(i, ChannelStates.Count), existing);
                }
                existing.UpdateFrom(state, cfg);
            }
            var currentIds = states.Select(s => s.ChannelId).ToHashSet();
            foreach (var stale in ChannelStates.Where(c => !currentIds.Contains(c.ChannelId)).ToList())
                ChannelStates.Remove(stale);
        }
        catch { /* audio backend hiccup: keep the last known values */ }
    }

    public void Dispose()
    {
        _updateTimer.Stop();
        _orchestrator.Dispose();
    }
}

// ── Row/item view models ──────────────────────────────────────
public class LogLineViewModel
{
    public LogLineViewModel(string timestamp, string direction, string data)
    {
        Timestamp = timestamp;
        Data = data;
        IsRx = direction == "rx";
        IsTx = direction == "tx";
    }
    public string Timestamp { get; }
    public string Data { get; }
    public bool IsRx { get; }
    public bool IsTx { get; }
    public string Symbol => IsRx ? "←" : IsTx ? "→" : "·";
}

public class AudioAppViewModel
{
    public string Name { get; init; } = "";
    public string Owner { get; init; } = "";
    public bool IsHere { get; init; }
    public bool CanAssign { get; init; }
}

// ── ChannelStateViewModel (Mixer columns, input readout) ──────
public class ChannelStateViewModel : ObservableObject
{
    public int ChannelId { get; }

    private string _name = "", _slotLabel = "", _targetLabel = "";
    private float _volume;
    private bool _isMuted, _isActive;
    private LedState _ledState;

    public string Name        { get => _name;        private set => SetProperty(ref _name, value); }
    public string SlotLabel   { get => _slotLabel;   private set => SetProperty(ref _slotLabel, value); }
    public string TargetLabel { get => _targetLabel; private set => SetProperty(ref _targetLabel, value); }
    public float Volume
    {
        get => _volume;
        private set
        {
            if (!SetProperty(ref _volume, value)) return;
            OnPropertyChanged(nameof(VolumeText));
            OnPropertyChanged(nameof(SliderVolume));
        }
    }

    /// <summary>Two-way fader value (0..100) for encoder channels: dragging it sets the
    /// volume. Rounded to whole percents so a drag hits the audio backend at most ~100 times.</summary>
    public double SliderVolume
    {
        get => Volume;
        set
        {
            var rounded = (float)Math.Round(Math.Clamp(value, 0, 100));
            if (Math.Abs(rounded - _volume) < 0.5f) return;
            _volume = rounded;
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumeText));
            _setVolume?.Invoke(ChannelId, rounded / 100f);
        }
    }

    private bool _isEncoder;
    public bool IsEncoder
    {
        get => _isEncoder;
        private set { if (SetProperty(ref _isEncoder, value)) OnPropertyChanged(nameof(IsPot)); }
    }
    public bool IsPot => !IsEncoder;

    private bool _hasSession;
    /// <summary>The target has an audio session to act on; the encoder fader is locked
    /// otherwise (a drag would just snap back to 0).</summary>
    public bool HasSession
    {
        get => _hasSession;
        private set => SetProperty(ref _hasSession, value);
    }
    public bool IsMuted  { get => _isMuted;  private set => SetProperty(ref _isMuted, value); }
    public bool IsActive { get => _isActive; private set => SetProperty(ref _isActive, value); }
    public LedState LedState
    {
        get => _ledState;
        private set
        {
            if (!SetProperty(ref _ledState, value)) return;
            OnPropertyChanged(nameof(IsLedGreen));
            OnPropertyChanged(nameof(IsLedRed));
        }
    }

    public string VolumeText => Math.Round(Volume).ToString("0");
    public bool IsLedGreen => LedState == LedState.Green;
    public bool IsLedRed   => LedState == LedState.Red;

    private readonly Action<int, float>? _setVolume;

    public ChannelStateViewModel(int channelId, Action<int, float>? setVolume = null)
    {
        ChannelId = channelId;
        _setVolume = setVolume;
    }

    public void UpdateFrom(ChannelState s, Channel? cfg)
    {
        IsEncoder   = string.Equals(s.Input, ChannelInput.Encoder, StringComparison.OrdinalIgnoreCase);
        Name      = s.Name;
        SlotLabel   = ChannelEditViewModel.FormatSlot(s.Input, s.ChannelId);
        TargetLabel = cfg != null ? ChannelEditViewModel.FormatTarget(cfg.TargetType, cfg.Target) : s.Target;
        Volume      = s.Volume;
        IsMuted     = s.IsMuted;
        IsActive    = s.IsActive;
        HasSession  = s.HasSession;
        LedState    = s.LedState;
    }
}

// ── ChannelEditViewModel (Assignations list rows + editor draft) ──
public class ChannelEditViewModel : ObservableObject
{
    private int    _slot;
    private string _name = "", _input = ChannelInput.Pot, _targetType = ChannelTargetType.Process, _target = "";
    private bool   _invert;
    private int    _step = 2;
    private string _ledMode = ChannelLedMode.Session;

    /// <summary>
    /// Synthetic per-row identity, generated once and preserved by <see cref="Clone"/> — used
    /// by Save/Delete to find "this exact row" instead of matching on <see cref="Slot"/>.
    /// Slot alone doesn't work: it's user-editable (changing a channel's slot must not drop the
    /// edit), and every brand-new row defaults to a value another row may already use until
    /// the user picks one, so matching on it could silently overwrite the wrong row.
    /// </summary>
    public Guid EditorId { get; private init; } = Guid.NewGuid();

    public int Slot
    {
        get => _slot;
        set
        {
            _slotText = value.ToString();
            OnPropertyChanged(nameof(SlotText));
            if (SetProperty(ref _slot, value)) RaiseLabels();
        }
    }

    // Text proxies for the numeric TextBoxes: binding a TextBox straight to an int makes
    // Avalonia show its raw InvalidCastException as soon as the field is empty. Typing
    // non-digits is blocked in the view (AssignPage, TextBox.digits); pasted text is filtered
    // here. An empty field is reported by MainViewModel.ValidateDraft on save.
    private string _slotText = "0";
    public string SlotText
    {
        get => _slotText;
        set
        {
            var digits = DigitsOnly(value);
            _slotText = digits;
            if (int.TryParse(digits, out var n) && SetProperty(ref _slot, n, nameof(Slot))) RaiseLabels();
        }
    }

    private string _stepText = "2";
    public string StepText
    {
        get => _stepText;
        set
        {
            var digits = DigitsOnly(value);
            _stepText = digits;
            if (int.TryParse(digits, out var n)) SetProperty(ref _step, n, nameof(Step));
        }
    }

    public bool HasSlotText => _slotText.Length > 0;
    public bool HasStepText => _stepText.Length > 0;

    private static string DigitsOnly(string? s)
    {
        var digits = new string((s ?? "").Where(char.IsAsciiDigit).ToArray());
        return digits.Length > 6 ? digits[..6] : digits; // also keeps int.Parse in range
    }
    public string Name
    {
        get => _name;
        set { if (SetProperty(ref _name, value ?? "")) RaiseLabels(); }
    }
    public string Input
    {
        get => _input;
        set
        {
            if (!SetProperty(ref _input, value)) return;
            OnPropertyChanged(nameof(IsEncoder));
            OnPropertyChanged(nameof(IsPot));
            RaiseLabels();
        }
    }
    public string TargetType
    {
        get => _targetType;
        set
        {
            if (!SetProperty(ref _targetType, value)) return;
            OnPropertyChanged(nameof(IsMaster));
            OnPropertyChanged(nameof(IsProcess));
            OnPropertyChanged(nameof(IsOthers));
            OnPropertyChanged(nameof(Summary));
        }
    }
    public string Target
    {
        get => _target;
        set { if (SetProperty(ref _target, value ?? "")) OnPropertyChanged(nameof(Summary)); }
    }
    public bool   Invert  { get => _invert;  set => SetProperty(ref _invert, value); }
    public int Step
    {
        get => _step;
        set
        {
            _stepText = value.ToString();
            OnPropertyChanged(nameof(StepText));
            SetProperty(ref _step, value);
        }
    }
    public string LedMode { get => _ledMode; set => SetProperty(ref _ledMode, value); }

    public bool IsMaster  => TargetType == ChannelTargetType.Master;
    public bool IsProcess => TargetType == ChannelTargetType.Process;
    public bool IsOthers  => TargetType == ChannelTargetType.Others;
    public bool IsEncoder => Input == ChannelInput.Encoder;
    public bool IsPot     => Input == ChannelInput.Pot;

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Sans nom" : Name;
    public string SlotLabel   => FormatSlot(Input, Slot);
    public string Summary     => FormatTarget(TargetType, Target);
    public string EditorTitle => $"{SlotLabel} — {DisplayName}";

    public static string FormatSlot(string input, int id)
        => string.Equals(input, ChannelInput.Encoder, StringComparison.OrdinalIgnoreCase) ? $"Encodeur {id}" : $"Pot {id}";

    public static string FormatTarget(string targetType, string target) => targetType switch
    {
        ChannelTargetType.Master => "master",
        ChannelTargetType.Others => "autres applis",
        _ => string.IsNullOrWhiteSpace(target) ? "aucune cible" : target,
    };

    private void RaiseLabels()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(SlotLabel));
        OnPropertyChanged(nameof(EditorTitle));
    }

    public ChannelEditViewModel() { }

    public ChannelEditViewModel(Channel ch)
    {
        Slot       = ch.Id;
        Name       = ch.Name;
        Input      = ch.Input;
        TargetType = ch.TargetType;
        Target     = ch.Target;
        Invert     = ch.Invert;
        Step       = ch.Step;
        LedMode    = ch.LedMode;
    }

    public ChannelEditViewModel Clone() => new()
    {
        EditorId = EditorId, // same logical row being edited, not a new one
        Slot = Slot, Name = Name, Input = Input, TargetType = TargetType, Target = Target,
        Invert = Invert, Step = Step, LedMode = LedMode,
    };

    public Channel ToChannel() => new()
    {
        Id         = Slot,
        Name       = Name,
        Input      = Input,
        TargetType = TargetType,
        Target     = IsProcess ? Target : "",
        Invert     = Invert,
        Step       = Step,
        LedMode    = LedMode,
    };
}

// ── Commands ──────────────────────────────────────────────────
public class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }
    public event EventHandler? CanExecuteChanged;
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    public bool CanExecute(object? p) => _canExecute?.Invoke() ?? true;
    public void Execute(object? p)    => _execute();
}

public class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Func<bool>? _canExecute;
    public RelayCommand(Action<T?> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }
    public event EventHandler? CanExecuteChanged;
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    public bool CanExecute(object? p) => _canExecute?.Invoke() ?? true;
    public void Execute(object? p)    => _execute(p is T t ? t : default);
}

public class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }
    public event EventHandler? CanExecuteChanged;
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    public bool CanExecute(object? p) => _canExecute?.Invoke() ?? true;
    public async void Execute(object? p)
    {
        try { await _execute(); }
        catch (Exception ex) { Console.WriteLine($"AsyncRelayCommand error: {ex.Message}"); }
    }
}
