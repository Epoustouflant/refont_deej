using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeejControl.Models;

namespace DeejControl.Views;

public partial class OsdWindow : Window
{
    public OsdWindow()
    {
        InitializeComponent();
    }

    public void UpdateDisplay(ChannelState state)
    {
        ChannelNameText.Text = state.Name;
        TargetText.Text = string.IsNullOrEmpty(state.Target) ? "Master Volume" : state.Target;
        VolumeBar.Value = state.Volume;
        VolumeText.Text = $"{state.Volume:F0}%";

        if (state.IsMuted)
        {
            MuteText.Text = "MUTED";
            VolumeBar.Foreground = Brushes.Red;
        }
        else
        {
            MuteText.Text = "";
            VolumeBar.Foreground = new SolidColorBrush(Color.Parse("#4CAF50"));
        }
    }

    public void ShowOsd()
    {
        // Only act on the hidden -> shown transition. Repositioning and re-asserting Topmost on
        // every volume event meant a SetWindowPos per frame while a pot was being swept, which
        // shows up as flicker; the content itself is refreshed by UpdateDisplay, not by this.
        if (IsVisible) return;

        Show();
        Reposition();
        Topmost = true;
    }

    private void Reposition()
    {
        var screen = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
        if (screen == null) return;

        var wa = screen.WorkingArea;
        var scale = screen.Scaling;
        var w = (int)(Width * scale);
        var h = (int)(Height * scale);
        var margin = (int)(10 * scale);

        Position = new PixelPoint(
            wa.X + wa.Width - w - margin,
            wa.Y + wa.Height - h - margin);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
#if WINDOWS
        TryMakeClickThrough();
#endif
    }

#if WINDOWS
    // Make the overlay click-through on Windows (WS_EX_LAYERED | WS_EX_TRANSPARENT).
    private void TryMakeClickThrough()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;

        const int GWL_EXSTYLE = -20;
        const int WS_EX_LAYERED = 0x80000;
        const int WS_EX_TRANSPARENT = 0x20;

        var ex = GetWindowLong(handle, GWL_EXSTYLE);
        SetWindowLong(handle, GWL_EXSTYLE, ex | WS_EX_LAYERED | WS_EX_TRANSPARENT);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
#endif
}
