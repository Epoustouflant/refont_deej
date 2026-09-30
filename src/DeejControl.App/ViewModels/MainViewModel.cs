using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Threading;
using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.ViewModels;

public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly DeejOrchestrator _orchestrator;
    private readonly DispatcherTimer _updateTimer;

    // ── Mixer ──────────────────────────────────────────────────
    public ObservableCollection<ChannelStateViewModel> ChannelStates { get; } = new();

    // ── Status ─────────────────────────────────────────────────
    private string _statusMessage = "Initializing...";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private bool _isConnected;
    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (!SetProperty(ref _isConnected, value)) return;
            OnPropertyChanged(nameof(CanConnect));
            _connectCommand.RaiseCanExecuteChanged();
            _disconnectCommand.RaiseCanExecuteChanged();
            _sendSerialCommand.RaiseCanExecuteChanged();
        }
    }
    public bool CanConnect => !IsConnected;

    // ── Tab navigation ─────────────────────────────────────────
    private string _activeTab = "mixer";
    public string ActiveTab
    {
        get => _activeTab;
        set
        {
            if (!SetProperty(ref _activeTab, value)) return;
            OnPropertyChanged(nameof(IsMixerTabActive));
            OnPropertyChanged(nameof(IsChannelsTabActive));
            OnPropertyChanged(nameof(IsConnectionTabActive));
            OnPropertyChanged(nameof(IsMonitorTabActive));
        }
    }
    public bool IsMixerTabActive      => ActiveTab == "mixer";
    public bool IsChannelsTabActive   => ActiveTab == "channels";
    public bool IsConnectionTabActive => ActiveTab == "connection";
    public bool IsMonitorTabActive    => ActiveTab == "monitor";
    public ICommand NavigateCommand { get; }

    // ── Connection page ────────────────────────────────────────
    public ObservableCollection<string> AvailablePorts { get; } = new();

    private string _selectedPort = ConfigService.DefaultPort();
    public string SelectedPort
    {
        get => _selectedPort;
        set => SetProperty(ref _selectedPort, value);
    }

    private int _selectedBaud = 115200;
    public int SelectedBaud
    {
        get => _selectedBaud;
        set => SetProperty(ref _selectedBaud, value);
    }

    public static int[] BaudRates { get; } = { 9600, 19200, 38400, 57600, 115200 };

    // OS-specific guidance shown on the Connection page.
    public string PlatformPortHint => OperatingSystem.IsWindows()
        ? "Detected serial devices on this PC. The deej board usually appears as a CH340 or Arduino device (COMx)."
        : "Detected serial devices (/dev/ttyACM*, /dev/ttyUSB*). If none appear, add yourself to the 'dialout' group:\nsudo usermod -aG dialout $USER  — then log out and back in.";

    public string PortPlaceholder => ConfigService.DefaultPort();

    public ICommand ConnectCommand      => _connectCommand;
    public ICommand DisconnectCommand   => _disconnectCommand;
    public ICommand RefreshPortsCommand { get; }
    public ICommand SelectPortCommand   { get; }

    private readonly AsyncRelayCommand _connectCommand;
    private readonly AsyncRelayCommand _disconnectCommand;

    // ── Channels page ──────────────────────────────────────────
    public ObservableCollection<ChannelEditViewModel> ConfigChannels { get; } = new();

    private ChannelEditViewModel? _channelDraft;
    public ChannelEditViewModel? ChannelDraft
    {
        get => _channelDraft;
        set
        {
            SetProperty(ref _channelDraft, value);
            OnPropertyChanged(nameof(IsEditingChannel));
            _saveDraftCommand.RaiseCanExecuteChanged();
            _cancelDraftCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsEditingChannel => ChannelDraft != null;

    private bool _isNewChannel;
    public bool IsNewChannel
    {
        get => _isNewChannel;
        set => SetProperty(ref _isNewChannel, value);
    }

    public ObservableCollection<string> RunningAudioProcesses { get; } = new();

    public ICommand AddChannelCommand           { get; }
    public ICommand EditChannelCommand          { get; }
    public ICommand DeleteChannelCommand        { get; }
    public ICommand SaveDraftCommand            => _saveDraftCommand;
    public ICommand CancelDraftCommand          => _cancelDraftCommand;
    public ICommand RefreshProcessesCommand     { get; }
    public ICommand ToggleProcessInDraftCommand { get; }
    public ICommand MuteChannelCommand          { get; }
    public ICommand SaveConnectionCommand       { get; }

    private readonly RelayCommand _saveDraftCommand;
    private readonly RelayCommand _cancelDraftCommand;

    // ── Monitor page ───────────────────────────────────────────
    public ObservableCollection<LogEntry> LogEntries { get; } = new();

    private string _sendText = "";
    public string SendText
    {
        get => _sendText;
        set
        {
            if (SetProperty(ref _sendText, value))
                _sendSerialCommand.RaiseCanExecuteChanged();
        }
    }

    private bool _autoScrollEnabled = true;
    public bool AutoScrollEnabled
    {
        get => _autoScrollEnabled;
        set => SetProperty(ref _autoScrollEnabled, value);
    }

    public ICommand SendSerialCommand => _sendSerialCommand;
    public ICommand ClearLogCommand   { get; }

    private readonly RelayCommand _sendSerialCommand;

    // ──────────────────────────────────────────────────────────
    public MainViewModel(DeejOrchestrator orchestrator)
    {
        _orchestrator = orchestrator;

        NavigateCommand = new RelayCommand<string>(tab => ActiveTab = tab ?? "mixer");

        _connectCommand     = new AsyncRelayCommand(ConnectAsync,    () => CanConnect);
        _disconnectCommand  = new AsyncRelayCommand(DisconnectAsync, () => IsConnected);
        RefreshPortsCommand = new RelayCommand(RefreshPorts);
        SelectPortCommand   = new RelayCommand<string>(p => { if (p != null) SelectedPort = p; });

        AddChannelCommand    = new RelayCommand(AddChannel);
        EditChannelCommand   = new RelayCommand<ChannelEditViewModel>(EditChannel);
        DeleteChannelCommand = new RelayCommand<ChannelEditViewModel>(DeleteChannel);
        _saveDraftCommand    = new RelayCommand(SaveDraft,   () => IsEditingChannel);
        _cancelDraftCommand  = new RelayCommand(CancelDraft, () => IsEditingChannel);
        RefreshProcessesCommand     = new RelayCommand(RefreshProcesses);
        ToggleProcessInDraftCommand = new RelayCommand<string>(SetProcessInDraft);
        MuteChannelCommand          = new RelayCommand<int>(id => _orchestrator.ToggleChannelMute(id));
        SaveConnectionCommand       = new RelayCommand(SaveConnectionSettings);

        _sendSerialCommand = new RelayCommand(SendSerial, () => IsConnected && !string.IsNullOrWhiteSpace(SendText));
        ClearLogCommand    = new RelayCommand(() => LogEntries.Clear());

        _orchestrator.ConnectionStatusChanged += OnConnectionStatusChanged;
        _orchestrator.StatusMessageChanged    += OnStatusMessageChanged;
        _orchestrator.DebugLog                += OnDebugLog;
        // The serial link starts before this VM exists and may already be up.
        IsConnected = _orchestrator.IsConnected;

        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _updateTimer.Tick += UpdateChannelStates;
        _updateTimer.Start();

        RefreshPorts();
        LoadConfigChannels();
    }

    /// <summary>Waits for the orchestrator's startup (already kicked off by App.StartCore
    /// before the UI existed), then loads what it produced.</summary>
    public async Task InitializeAsync(Task orchestratorInit)
    {
        try
        {
            await orchestratorInit;
            LoadConfigChannels();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Initialization failed: {ex.Message}";
        }
    }

    // ── Connection ─────────────────────────────────────────────
    private async Task ConnectAsync()
    {
        try { await _orchestrator.StartAsync(SelectedPort, SelectedBaud); }
        catch (Exception ex) { StatusMessage = $"Connection failed: {ex.Message}"; }
    }

    private async Task DisconnectAsync()
    {
        try { await _orchestrator.StopAsync(); }
        catch (Exception ex) { StatusMessage = $"Disconnection error: {ex.Message}"; }
    }

    private void RefreshPorts()
    {
        var ports = DeejOrchestrator.GetAvailablePorts();
        AvailablePorts.Clear();
        foreach (var p in ports) AvailablePorts.Add(p);
        if (!AvailablePorts.Contains(SelectedPort) && AvailablePorts.Count > 0)
            SelectedPort = AvailablePorts[0];
    }

    private void SaveConnectionSettings()
    {
        try
        {
            var svc = _orchestrator.GetConfigService();
            var next = svc.Config.Clone();
            next.ComPort  = SelectedPort;
            next.BaudRate = SelectedBaud;
            svc.UpdateConfig(next);
            _ = svc.SaveConfigAsync();
        }
        catch (Exception ex) { StatusMessage = $"Save error: {ex.Message}"; }
    }

    // ── Channels ───────────────────────────────────────────────
    private void LoadConfigChannels()
    {
        var config = _orchestrator.GetConfigService().Config;
        SelectedPort = config.ComPort;
        SelectedBaud = config.BaudRate;
        ConfigChannels.Clear();
        foreach (var ch in config.Channels.OrderBy(c => c.Id))
            ConfigChannels.Add(new ChannelEditViewModel(ch));
    }

    private void AddChannel()
    {
        var nextSlot = ConfigChannels.Count > 0 ? ConfigChannels.Max(c => c.Slot) + 1 : 0;
        ChannelDraft = new ChannelEditViewModel
        {
            Slot = nextSlot, Name = "", Input = ChannelInput.Pot, TargetType = ChannelTargetType.Process, Target = ""
        };
        IsNewChannel = true;
        RefreshProcesses();
    }

    private void EditChannel(ChannelEditViewModel? ch)
    {
        if (ch == null) return;
        ChannelDraft = ch.Clone();
        IsNewChannel = false;
        RefreshProcesses();
    }

    private void DeleteChannel(ChannelEditViewModel? ch)
    {
        if (ch == null) return;
        ConfigChannels.Remove(ch);
        if (!IsNewChannel && ChannelDraft?.EditorId == ch.EditorId)
            ChannelDraft = null;
        PersistChannels();
    }

    private void SaveDraft()
    {
        if (ChannelDraft == null) return;

        // A row is a collision if some *other* channel already owns this slot number
        // ("other" = not the row we're currently editing, identified by EditorId).
        var collision = ConfigChannels.Any(c => c.EditorId != ChannelDraft.EditorId && c.Slot == ChannelDraft.Slot);
        if (collision)
        {
            StatusMessage = $"Slot {ChannelDraft.Slot} is already used by another channel.";
            return;
        }

        if (IsNewChannel)
        {
            ConfigChannels.Add(ChannelDraft);
        }
        else
        {
            // Match by EditorId, not by Slot — Slot is user-editable (renaming a channel's
            // slot must not lose the edit) and, worse, two freshly-added channels both default
            // to the same value until saved, so matching on anything but a real per-row
            // identity can silently overwrite the wrong row (see EditorId's doc comment).
            var existing = ConfigChannels.FirstOrDefault(c => c.EditorId == ChannelDraft.EditorId);
            if (existing != null)
                ConfigChannels[ConfigChannels.IndexOf(existing)] = ChannelDraft;
        }
        ChannelDraft = null;
        PersistChannels();
    }

    private void CancelDraft() => ChannelDraft = null;

    private async void PersistChannels()
    {
        try
        {
            var svc = _orchestrator.GetConfigService();
            // Build a fresh config instead of mutating svc.Config in place: UpdateConfig
            // validates a clone before it becomes the active config, but that safety net only
            // works if callers hand it an object they haven't already mutated.
            var next = svc.Config.Clone();
            next.Channels = ConfigChannels.Select(c => c.ToChannel()).ToList();
            svc.UpdateConfig(next);
            await svc.SaveConfigAsync();
        }
        catch (Exception ex) { StatusMessage = $"Save error: {ex.Message}"; }
    }

    private void RefreshProcesses()
    {
        var procs = _orchestrator.GetRunningAudioProcesses();
        RunningAudioProcesses.Clear();
        foreach (var p in procs) RunningAudioProcesses.Add(p);
    }

    private void SetProcessInDraft(string? proc)
    {
        if (ChannelDraft == null || proc == null) return;
        ChannelDraft.Target = proc;
    }

    // ── Monitor ────────────────────────────────────────────────
    private void SendSerial()
    {
        if (!IsConnected || string.IsNullOrWhiteSpace(SendText)) return;
        _orchestrator.SendLine(SendText.Trim());
        SendText = "";
    }

    private void OnConnectionStatusChanged(bool connected)
    {
        Dispatcher.UIThread.Post(() => IsConnected = connected);
    }

    private void OnStatusMessageChanged(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StatusMessage = message;
            AddLogEntry("sys", message);
        });
    }

    private void OnDebugLog(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var dir = message.StartsWith("SERIAL RX:", StringComparison.Ordinal) ? "rx"
                    : message.StartsWith("SERIAL TX:", StringComparison.Ordinal) ? "tx"
                    : "sys";
            var data = dir == "sys" ? message : message[(message.IndexOf(": ") + 2)..];
            AddLogEntry(dir, data);
        });
    }

    private void AddLogEntry(string direction, string data)
    {
        LogEntries.Add(new LogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Direction = direction,
            Data = data
        });
        while (LogEntries.Count > 500) LogEntries.RemoveAt(0);
    }

    // ── Channel state update timer ─────────────────────────────
    private void UpdateChannelStates(object? sender, EventArgs e)
    {
        try
        {
            var states = _orchestrator.GetAllChannelStates();
            foreach (var state in states)
            {
                var existing = ChannelStates.FirstOrDefault(c => c.ChannelId == state.ChannelId);
                if (existing != null) existing.UpdateFrom(state);
                else ChannelStates.Add(new ChannelStateViewModel(state));
            }
            var currentIds = states.Select(s => s.ChannelId).ToHashSet();
            var toRemove = ChannelStates.Where(c => !currentIds.Contains(c.ChannelId)).ToList();
            foreach (var item in toRemove) ChannelStates.Remove(item);
        }
        catch { }
    }

    public void Dispose()
    {
        _updateTimer?.Stop();
        _orchestrator?.Dispose();
    }

    #region INotifyPropertyChanged
    public event PropertyChangedEventHandler? PropertyChanged;
    protected virtual void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
    #endregion
}

// ── ChannelStateViewModel ─────────────────────────────────────
public class ChannelStateViewModel : INotifyPropertyChanged
{
    public int ChannelId { get; }
    private string _name = "", _target = "", _input = "pot";
    private float _volume;
    private bool _isMuted, _isActive;
    private LedState _ledState;

    public string Name   { get => _name;   set { SetProperty(ref _name,   value); } }
    public string Target { get => _target; set { SetProperty(ref _target, value); } }
    public string Input  { get => _input;  set { SetProperty(ref _input,  value); } }
    public float  Volume { get => _volume; set { SetProperty(ref _volume, value); OnPropertyChanged(nameof(VolumeDisplay)); } }
    public bool   IsMuted { get => _isMuted; set { SetProperty(ref _isMuted, value); OnPropertyChanged(nameof(VolumeDisplay)); } }
    public bool   IsActive { get => _isActive; set { SetProperty(ref _isActive, value); } }
    public LedState LedState { get => _ledState; set { SetProperty(ref _ledState, value); } }

    public string VolumeDisplay => IsMuted ? "—" : $"{Volume:F0}%";

    public ChannelStateViewModel(ChannelState s) { ChannelId = s.ChannelId; UpdateFrom(s); }

    public void UpdateFrom(ChannelState s)
    {
        Name     = s.Name;
        Target   = string.IsNullOrEmpty(s.Target) ? "master" : s.Target;
        Input    = s.Input;
        Volume   = s.Volume;
        IsMuted  = s.IsMuted;
        IsActive = s.IsActive;
        LedState = s.LedState;
    }

    #region INotifyPropertyChanged
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    protected bool SetProperty<T>(ref T f, T v, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(f, v)) return false;
        f = v; OnPropertyChanged(n); return true;
    }
    #endregion
}

// ── ChannelEditViewModel ──────────────────────────────────────
public class ChannelEditViewModel : INotifyPropertyChanged
{
    private int    _slot;
    private string _name = "", _input = ChannelInput.Pot, _targetType = ChannelTargetType.Process, _target = "";
    private bool   _invert;
    private int    _step = 2;
    private string _ledMode = ChannelLedMode.Session;

    /// <summary>
    /// Synthetic per-row identity, generated once and preserved by <see cref="Clone"/> — used
    /// by Save/Edit/Delete to find "this exact row" instead of matching on <see cref="Slot"/>.
    /// Slot alone doesn't work: it's user-editable (renaming a channel's slot must not drop the
    /// edit), and — the actual bug this replaced — every brand-new row defaults to the same
    /// value (0) until the user picks one, so two freshly-added channels used to be
    /// indistinguishable: saving an edit to either of them could silently overwrite the other.
    /// </summary>
    public Guid EditorId { get; private init; } = Guid.NewGuid();

    public int    Slot       { get => _slot;       set => SetProperty(ref _slot, value); }
    public string Name       { get => _name;       set => SetProperty(ref _name, value); }
    public string Input      { get => _input;      set { SetProperty(ref _input, value); OnPropertyChanged(nameof(IsEncoder)); OnPropertyChanged(nameof(IsPot)); } }
    public string TargetType { get => _targetType; set { SetProperty(ref _targetType, value); OnPropertyChanged(nameof(IsMaster)); OnPropertyChanged(nameof(IsProcess)); OnPropertyChanged(nameof(IsOthers)); } }
    public string Target     { get => _target;     set => SetProperty(ref _target, value); }
    public bool   Invert     { get => _invert;     set => SetProperty(ref _invert, value); }
    public int    Step       { get => _step;       set => SetProperty(ref _step, value); }
    public string LedMode    { get => _ledMode;    set => SetProperty(ref _ledMode, value); }

    public bool IsMaster  => TargetType == ChannelTargetType.Master;
    public bool IsProcess => TargetType == ChannelTargetType.Process;
    public bool IsOthers  => TargetType == ChannelTargetType.Others;
    public bool IsEncoder => Input == ChannelInput.Encoder;
    public bool IsPot     => Input == ChannelInput.Pot;

    public ChannelEditViewModel() { }

    public ChannelEditViewModel(Channel ch)
    {
        // EditorId keeps its field-initializer value (a fresh Guid) — this instance represents
        // "this row, right now", which is exactly what we want whether it came from disk or not.
        Slot         = ch.Id;
        Name         = ch.Name;
        Input        = ch.Input;
        TargetType   = ch.TargetType;
        Target       = ch.Target;
        Invert       = ch.Invert;
        Step         = ch.Step;
        LedMode      = ch.LedMode;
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

    #region INotifyPropertyChanged
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    protected bool SetProperty<T>(ref T f, T v, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(f, v)) return false;
        f = v; OnPropertyChanged(n); return true;
    }
    #endregion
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
