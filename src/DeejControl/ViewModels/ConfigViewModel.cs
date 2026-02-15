using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.ViewModels;

public class ConfigViewModel : INotifyPropertyChanged
{
    private readonly ConfigService _configService;
    private string _comPort = "COM4";
    private int _baudRate = 9600;
    private bool _osdEnabled = true;
    private int _osdTimeoutMs = 1000;
    private Channel? _selectedChannel;

    public ObservableCollection<Channel> Channels { get; } = new();
    
    public string ComPort
    {
        get => _comPort;
        set => SetProperty(ref _comPort, value);
    }
    
    public int BaudRate
    {
        get => _baudRate;
        set => SetProperty(ref _baudRate, value);
    }
    
    public bool OsdEnabled
    {
        get => _osdEnabled;
        set => SetProperty(ref _osdEnabled, value);
    }
    
    public int OsdTimeoutMs
    {
        get => _osdTimeoutMs;
        set => SetProperty(ref _osdTimeoutMs, value);
    }
    
    public Channel? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            SetProperty(ref _selectedChannel, value);
            OnPropertyChanged(nameof(CanRemoveChannel));
        }
    }
    
    public bool CanRemoveChannel => SelectedChannel != null;

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand LoadDefaultCommand { get; }
    public ICommand AddChannelCommand { get; }
    public ICommand RemoveChannelCommand { get; }

    public ConfigViewModel(ConfigService configService)
    {
        _configService = configService;
        
        SaveCommand = new RelayCommand(SaveConfig);
        CancelCommand = new RelayCommand(CloseWindow);
        LoadDefaultCommand = new RelayCommand(LoadDefaultConfig);
        AddChannelCommand = new RelayCommand(AddChannel);
        RemoveChannelCommand = new RelayCommand(RemoveChannel, () => CanRemoveChannel);
        
        LoadCurrentConfig();
    }

    private void LoadCurrentConfig()
    {
        var config = _configService.Config;
        
        ComPort = config.ComPort;
        BaudRate = config.BaudRate;
        OsdEnabled = config.Osd.Enabled;
        OsdTimeoutMs = config.Osd.TimeoutMs;
        
        Channels.Clear();
        foreach (var channel in config.Channels)
        {
            Channels.Add(new Channel
            {
                Id = channel.Id,
                Name = channel.Name,
                TargetType = channel.TargetType,
                Target = channel.Target,
                Input = channel.Input,
                Invert = channel.Invert,
                Step = channel.Step,
                LedMode = channel.LedMode
            });
        }
    }

    private async void SaveConfig()
    {
        try
        {
            var newConfig = new DeejConfig
            {
                ComPort = ComPort,
                BaudRate = BaudRate,
                Osd = new OsdConfig
                {
                    Enabled = OsdEnabled,
                    TimeoutMs = OsdTimeoutMs
                },
                Channels = Channels.ToList()
            };
            
            _configService.UpdateConfig(newConfig);
            await _configService.SaveConfigAsync();
            
            CloseWindow();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error saving configuration: {ex.Message}", 
                "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private void CloseWindow()
    {
        if (System.Windows.Application.Current.Windows
            .OfType<Views.ConfigWindow>().FirstOrDefault() is { } window)
        {
            window.Close();
        }
    }

    private void LoadDefaultConfig()
    {
        if (System.Windows.MessageBox.Show(
            "This will reset all settings to default values. Are you sure?",
            "Confirm Reset", 
            System.Windows.MessageBoxButton.YesNo, 
            System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes)
        {
            // Create a temporary config service to get defaults
            var tempService = new ConfigService();
            var defaultConfig = tempService.Config;
            
            ComPort = defaultConfig.ComPort;
            BaudRate = defaultConfig.BaudRate;
            OsdEnabled = defaultConfig.Osd.Enabled;
            OsdTimeoutMs = defaultConfig.Osd.TimeoutMs;
            
            Channels.Clear();
            foreach (var channel in defaultConfig.Channels)
            {
                Channels.Add(channel);
            }
        }
    }

    private void AddChannel()
    {
        var newId = Channels.Count > 0 ? Channels.Max(c => c.Id) + 1 : 0;
        var newChannel = new Channel
        {
            Id = newId,
            Name = $"Channel {newId}",
            TargetType = "process",
            Target = "",
            Input = "encoder",
            Invert = false,
            Step = 2,
            LedMode = "session"
        };
        
        Channels.Add(newChannel);
        SelectedChannel = newChannel;
    }

    private void RemoveChannel()
    {
        if (SelectedChannel != null)
        {
            Channels.Remove(SelectedChannel);
            SelectedChannel = null;
        }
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
