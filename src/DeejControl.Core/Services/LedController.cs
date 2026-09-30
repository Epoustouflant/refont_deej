using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// Polls channel state at 10 Hz and pushes LED color changes to the device.
/// Uses a cross-platform timer (no WPF DispatcherTimer) so it runs on Windows and Linux.
/// </summary>
public class LedController : IDisposable
{
    private readonly SerialService _serialService;
    private readonly IAudioService _audioService;
    private readonly List<Channel> _channels;
    private readonly Dictionary<int, LedState> _lastLedStates = new();
    private readonly object _lock = new();
    private System.Timers.Timer? _updateTimer;
    private int _ticking; // re-entrancy guard
    private volatile bool _resendPending;

    public LedController(SerialService serialService, IAudioService audioService, List<Channel> channels)
    {
        _serialService = serialService;
        _audioService = audioService;
        _channels = channels;
    }

    public void Start()
    {
        Stop();
        _updateTimer = new System.Timers.Timer(100) { AutoReset = true }; // 10 Hz
        _updateTimer.Elapsed += (_, _) => UpdateLeds();
        _updateTimer.Start();
    }

    public void Stop()
    {
        if (_updateTimer != null)
        {
            _updateTimer.Stop();
            _updateTimer.Dispose();
            _updateTimer = null;
        }

        // Turn off all LEDs
        Channel[] snapshot;
        lock (_lock) snapshot = _channels.ToArray();
        foreach (var channel in snapshot)
            _serialService.SendLedState(channel.Id, LedState.Off);
    }

    private void UpdateLeds()
    {
        // Skip this tick if the previous one is still running (audio queries can stall).
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            // _channels and _lastLedStates are read and written together under the same lock
            // as UpdateChannels — otherwise a config reload racing with a tick can corrupt the
            // dictionary (concurrent Dictionary access is not just "stale data", it can throw).
            lock (_lock)
            {
                if (_resendPending)
                {
                    _resendPending = false;
                    _lastLedStates.Clear();
                }

                foreach (var channel in _channels)
                {
                    var state = _audioService.GetChannelState(channel);

                    if (!_lastLedStates.TryGetValue(channel.Id, out var last) || last != state.LedState)
                    {
                        _serialService.SendLedState(channel.Id, state.LedState);
                        _lastLedStates[channel.Id] = state.LedState;
                    }
                }
            }
        }
        catch
        {
            // Polling must never crash the app.
        }
        finally
        {
            Interlocked.Exchange(ref _ticking, 0);
        }
    }

    public void UpdateChannels(List<Channel> newChannels)
    {
        lock (_lock)
        {
            _channels.Clear();
            _channels.AddRange(newChannels);
            _lastLedStates.Clear();
        }
    }

    /// <summary>Forgets what was last sent so the next tick pushes every channel's LED again —
    /// needed after the board reboots (its LEDs come back blank).</summary>
    public void ResendAll() => _resendPending = true; // flag, not the lock: a tick may hold it while querying audio

    public void Dispose()
    {
        Stop();
    }
}
