using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeejControl.Models;
using DeejControl.Services;
using DeejControl.Views;

namespace DeejControl.ViewModels;

public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly DeejOrchestrator _orchestrator;
    private readonly DispatcherTimer _updateTimer;
    private string _statusMessage = "Initializing...";
    private string _serialLog = "";
    private bool _isConnected;
    private bool _autoScrollEnabled = true;

    public ObservableCollection<ChannelStateViewModel> ChannelStates { get; } = new();
    
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }
    
    public string SerialLog
    {
        get => _serialLog;
        set => SetProperty(ref _serialLog, value);
    }
    
    public bool IsConnected
    {
        get => _isConnected;
        set
        {
            if (!SetProperty(ref _isConnected, value))
                return;

            OnPropertyChanged(nameof(CanConnect));
            OnPropertyChanged(nameof(ConnectionStatusBrush));
            OnPropertyChanged(nameof(DetailedStatus));
            CommandManager.InvalidateRequerySuggested();
        }
    }
    
    public bool CanConnect => !IsConnected;
    
    public bool AutoScrollEnabled
    {
        get => _autoScrollEnabled;
        set => SetProperty(ref _autoScrollEnabled, value);
    }

    public Brush ConnectionStatusBrush => 
        IsConnected ? Brushes.LimeGreen : Brushes.Red;

    public string DetailedStatus => 
        IsConnected ? $"Connected - {ChannelStates.Count} channels" : "Disconnected";

    public string CurrentTime => DateTime.Now.ToString("HH:mm:ss");

    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand OpenConfigCommand { get; }
    public ICommand ClearLogCommand { get; }

    public MainViewModel()
    {
        _orchestrator = new DeejOrchestrator();
        
        // Setup commands
        ConnectCommand = new RelayCommand(async () => await ConnectAsync(), () => CanConnect);
        DisconnectCommand = new RelayCommand(async () => await DisconnectAsync(), () => IsConnected);
        OpenConfigCommand = new RelayCommand(OpenConfiguration);
        ClearLogCommand = new RelayCommand(() => SerialLog = "");

        // Setup event handlers
        _orchestrator.ConnectionStatusChanged += OnConnectionStatusChanged;
        _orchestrator.StatusMessageChanged += OnStatusMessageChanged;
        _orchestrator.DebugLog += OnDebugLog;

        // Setup update timer
        _updateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _updateTimer.Tick += UpdateChannelStates;
        _updateTimer.Start();
    }

    public async Task InitializeAsync()
    {
        try
        {
            await _orchestrator.InitializeAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Initialization failed: {ex.Message}";
        }
    }

    private async Task ConnectAsync()
    {
        try
        {
            await _orchestrator.StartAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Connection failed: {ex.Message}";
        }
    }

    private async Task DisconnectAsync()
    {
        try
        {
            await _orchestrator.StopAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Disconnection error: {ex.Message}";
        }
    }

    private void OpenConfiguration()
    {
        var configWindow = new ConfigWindow();
        var configViewModel = new ConfigViewModel(_orchestrator.GetConfigService());
        configWindow.DataContext = configViewModel;
        configWindow.Owner = App.Current.MainWindow;
        configWindow.ShowDialog();
    }

    private void OnConnectionStatusChanged(bool isConnected)
    {
        App.Current.Dispatcher.Invoke(() =>
        {
            IsConnected = isConnected;
        });
    }

    private void OnStatusMessageChanged(string message)
    {
        App.Current.Dispatcher.Invoke(() =>
        {
            StatusMessage = message;
            LogMessage($"[{DateTime.Now:HH:mm:ss}] {message}");
        });
    }

    private void OnDebugLog(string message)
    {
        App.Current.Dispatcher.Invoke(() =>
        {
            LogMessage($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
        });
    }

    private void LogMessage(string message)
    {
        SerialLog += message + Environment.NewLine;
        
        if (SerialLog.Length > 10000) // Limit log size
        {
            SerialLog = SerialLog.Substring(SerialLog.Length - 8000);
        }
    }

    private void UpdateChannelStates(object? sender, EventArgs e)
    {
        try
        {
            var states = _orchestrator.GetAllChannelStates();
            
            // Update existing or add new channel states
            foreach (var state in states)
            {
                var existingViewModel = ChannelStates.FirstOrDefault(c => c.ChannelId == state.ChannelId);
                if (existingViewModel != null)
                {
                    existingViewModel.UpdateFrom(state);
                }
                else
                {
                    ChannelStates.Add(new ChannelStateViewModel(state));
                }
            }
            
            // Remove channels that no longer exist
            var currentIds = states.Select(s => s.ChannelId).ToHashSet();
            var toRemove = ChannelStates.Where(c => !currentIds.Contains(c.ChannelId)).ToList();
            foreach (var item in toRemove)
            {
                ChannelStates.Remove(item);
            }

            OnPropertyChanged(nameof(DetailedStatus));
            OnPropertyChanged(nameof(CurrentTime));
        }
        catch
        {
            // Don't spam with errors during normal operation
        }
    }

    public void Dispose()
    {
        _updateTimer?.Stop();
        _orchestrator?.Dispose();
    }

    #region INotifyPropertyChanged
    public event PropertyChangedEventHandler? PropertyChanged;
    
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
    
    protected bool SetProperty<T>(ref T backingStore, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(backingStore, value)) return false;
        
        backingStore = value;
        OnPropertyChanged(propertyName);
        return true;
    }
    #endregion
}

public class ChannelStateViewModel : INotifyPropertyChanged
{
    public int ChannelId { get; }
    private string _name = "";
    private string _target = "";
    private float _volume;
    private bool _isMuted;
    private bool _isActive;
    private LedState _ledState;

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }
    
    public string Target
    {
        get => _target;
        set => SetProperty(ref _target, value);
    }
    
    public float Volume
    {
        get => _volume;
        set
        {
            SetProperty(ref _volume, value);
            OnPropertyChanged(nameof(VolumeDisplay));
            OnPropertyChanged(nameof(VolumeBrush));
        }
    }
    
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            SetProperty(ref _isMuted, value);
            OnPropertyChanged(nameof(MuteStatus));
            OnPropertyChanged(nameof(VolumeBrush));
        }
    }
    
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
    
    public LedState LedState
    {
        get => _ledState;
        set
        {
            SetProperty(ref _ledState, value);
            OnPropertyChanged(nameof(LedBrush));
        }
    }

    public string VolumeDisplay => $"{Volume:F0}%";
    public string MuteStatus => IsMuted ? "MUTED" : "Active";
    
    public Brush VolumeBrush => IsMuted ? Brushes.Red : Brushes.LimeGreen;
    
    public Brush LedBrush => LedState switch
    {
        Models.LedState.Off => Brushes.Gray,
        Models.LedState.Green => Brushes.LimeGreen,
        Models.LedState.Red => Brushes.Red,
        _ => Brushes.Gray
    };

    public ChannelStateViewModel(ChannelState state)
    {
        ChannelId = state.ChannelId;
        UpdateFrom(state);
    }

    public void UpdateFrom(ChannelState state)
    {
        Name = state.Name;
        Target = string.IsNullOrEmpty(state.Target) ? "Master" : state.Target;
        Volume = state.Volume;
        IsMuted = state.IsMuted;
        IsActive = state.IsActive;
        LedState = state.LedState;
    }

    #region INotifyPropertyChanged
    public event PropertyChangedEventHandler? PropertyChanged;
    
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
    
    protected bool SetProperty<T>(ref T backingStore, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(backingStore, value)) return false;
        
        backingStore = value;
        OnPropertyChanged(propertyName);
        return true;
    }
    #endregion
}

public class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => _execute();
}

