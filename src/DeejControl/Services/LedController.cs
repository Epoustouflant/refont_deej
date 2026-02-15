using System.Windows.Threading;
using DeejControl.Models;

namespace DeejControl.Services;

public class LedController
{
    private readonly SerialService _serialService;
    private readonly AudioService _audioService;
    private readonly List<Channel> _channels;
    private readonly Dictionary<int, LedState> _lastLedStates = new();
    private DispatcherTimer? _updateTimer;

    public LedController(SerialService serialService, AudioService audioService, List<Channel> channels)
    {
        _serialService = serialService;
        _audioService = audioService;
        _channels = channels;
    }

    public void Start()
    {
        _updateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100) // 10 Hz
        };
        
        _updateTimer.Tick += UpdateLeds;
        _updateTimer.Start();
    }

    public void Stop()
    {
        _updateTimer?.Stop();
        
        // Turn off all LEDs
        foreach (var channel in _channels)
        {
            _serialService.SendLedState(channel.Id, LedState.Off);
        }
    }

    private void UpdateLeds(object? sender, EventArgs e)
    {
        foreach (var channel in _channels)
        {
            var state = _audioService.GetChannelState(channel);
            
            if (!_lastLedStates.ContainsKey(channel.Id) || _lastLedStates[channel.Id] != state.LedState)
            {
                _serialService.SendLedState(channel.Id, state.LedState);
                _lastLedStates[channel.Id] = state.LedState;
            }
        }
    }

    public void UpdateChannels(List<Channel> newChannels)
    {
        _channels.Clear();
        _channels.AddRange(newChannels);
        _lastLedStates.Clear();
    }

    public void Dispose()
    {
        Stop();
    }
}