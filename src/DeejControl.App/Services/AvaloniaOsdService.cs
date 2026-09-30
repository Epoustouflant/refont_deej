using Avalonia.Threading;
using DeejControl.Models;
using DeejControl.Views;

namespace DeejControl.Services;

/// <summary>
/// Avalonia implementation of the OSD popup (bottom-right volume overlay).
/// Lives in the UI layer; the core only knows about <see cref="IOsdService"/>.
/// </summary>
public class AvaloniaOsdService : IOsdService
{
    private OsdWindow? _window;
    private DispatcherTimer? _hideTimer;
    private bool _enabled = true;
    private int _timeoutMs = 1000;

    // The orchestrator starts before Avalonia (see App.StartCore). Touching Dispatcher.UIThread
    // before the framework is up would bind it to a null dispatcher for good, so every call is
    // dropped until the app says the UI thread exists. Nothing is lost: there's no OSD to show yet.
    private volatile bool _uiReady;

    public void MarkUiReady() => _uiReady = true;

    public void UpdateConfig(OsdConfig config)
    {
        _enabled = config.Enabled;
        _timeoutMs = config.TimeoutMs;
        if (!_enabled) Hide();
    }

    public void ShowVolumeChange(ChannelState state)
    {
        if (!_enabled || !_uiReady) return;

        Dispatcher.UIThread.Post(() =>
        {
            _window ??= new OsdWindow();
            _window.UpdateDisplay(state);
            _window.ShowOsd();
            RestartHideTimer();
        });
    }

    private void RestartHideTimer()
    {
        if (_hideTimer == null)
        {
            _hideTimer = new DispatcherTimer();
            _hideTimer.Tick += (_, _) =>
            {
                _hideTimer!.Stop();
                _window?.Hide();
            };
        }

        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromMilliseconds(_timeoutMs);
        _hideTimer.Start();
    }

    public void Hide()
    {
        if (!_uiReady) return;
        Dispatcher.UIThread.Post(() =>
        {
            _hideTimer?.Stop();
            _window?.Hide();
        });
    }

    public void Dispose()
    {
        if (!_uiReady) return;
        Dispatcher.UIThread.Post(() =>
        {
            _hideTimer?.Stop();
            _window?.Close();
        });
    }
}
