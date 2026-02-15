using System.Windows;
using System.Windows.Threading;
using DeejControl.Models;
using DeejControl.Views;

namespace DeejControl.Services;

public class OsdService
{
    private OsdWindow? _osdWindow;
    private DispatcherTimer? _hideTimer;
    private bool _enabled;
    private int _timeoutMs;

    public OsdService(OsdConfig config)
    {
        _enabled = config.Enabled;
        _timeoutMs = config.TimeoutMs;
    }

    public void UpdateConfig(OsdConfig config)
    {
        _enabled = config.Enabled;
        _timeoutMs = config.TimeoutMs;

        if (!_enabled)
        {
            Hide();
        }
    }

    public void ShowVolumeChange(ChannelState state)
    {
        if (!_enabled) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_osdWindow == null)
            {
                _osdWindow = new OsdWindow();
            }

            _osdWindow.UpdateDisplay(state);
            _osdWindow.Show();
            _osdWindow.Topmost = true;

            RestartHideTimer();
        });
    }

    private void RestartHideTimer()
    {
        _hideTimer?.Stop();
        
        _hideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_timeoutMs)
        };
        
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            _osdWindow?.Hide();
        };
        
        _hideTimer.Start();
    }

    public void Hide()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            _hideTimer?.Stop();
            _osdWindow?.Hide();
        });
    }

    public void Dispose()
    {
        _hideTimer?.Stop();
        _osdWindow?.Close();
    }
}
