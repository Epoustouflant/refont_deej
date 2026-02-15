using System.Windows;
using System.Windows.Media;
using DeejControl.Models;

namespace DeejControl.Views;

public partial class OsdWindow : Window
{
    public OsdWindow()
    {
        InitializeComponent();
        PositionWindow();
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
            VolumeBar.Foreground = new SolidColorBrush(Colors.Red);
        }
        else
        {
            MuteText.Text = "";
            VolumeBar.Foreground = new SolidColorBrush(Colors.LimeGreen);
        }
    }

    private void PositionWindow()
    {
        // Position in bottom-right corner
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 20;
        Top = workArea.Bottom - Height - 20;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        
        // Make window click-through
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var extendedStyle = GetWindowLong(hwnd, -20);
        SetWindowLong(hwnd, -20, extendedStyle | 0x80000 | 0x20);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
}