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
        if (OperatingSystem.IsLinux())
            TryMakeOverrideRedirect();
    }

    public void UpdateDisplay(ChannelState state)
    {
        ChannelNameText.Text = state.Name;
        TargetText.Text = string.IsNullOrEmpty(state.Target) ? "Master Volume" : state.Target;
        VolumeBar.Value = state.Volume;
        VolumeText.Text = $"{state.Volume:F0}%";

        if (state.IsMuted)
        {
            MuteIcon.IsVisible = true;
            VolumeBar.Foreground = Brushes.Red;
        }
        else
        {
            MuteIcon.IsVisible = false;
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
#if WINDOWS
        // Topmost is already true from the XAML, so the line above is a no-op for Avalonia: the
        // window would keep whatever z-order it had when it was last hidden, and another topmost
        // window (fullscreen app, overlay, shell flyout) can end up above it. Re-assert explicitly.
        BringToTopmost();
#endif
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

    // ── X11: take the overlay out of the window manager's hands ─────────────
    // As a regular (WM-managed) window, GNOME/mutter's focus-stealing prevention kicks in every
    // time the OSD maps without the user having just interacted with the app — i.e. always:
    // it gets stacked *under* the focused window and a "“Window” is ready" notification shows up
    // instead. ShowActivated=False doesn't avoid that. An override-redirect window (what menus
    // and tooltips use) is never managed, focused or restacked by the WM: it just appears on top.
    // The X window already exists at this point (created by the Window constructor) but isn't
    // mapped yet, so the attribute applies from the very first Show().
    private void TryMakeOverrideRedirect()
    {
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle == null || handle.HandleDescriptor != "XID") return; // not the X11 backend

            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero) return;
            try
            {
                var attrs = new XSetWindowAttributes { override_redirect = 1 };
                XChangeWindowAttributes(display, handle.Handle, CWOverrideRedirect, ref attrs);
                XFlush(display);
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (Exception ex)
        {
            // Worst case the OSD keeps the old behavior; never fail the volume change over it.
            Console.WriteLine($"[OsdWindow] override-redirect failed: {ex.Message}");
        }
    }

    private const nint CWOverrideRedirect = 1 << 9;

    // Mirrors Xlib's XSetWindowAttributes (unsigned long/long → nint, Bool/int → int), so the
    // field offsets match on 64-bit; only override_redirect is read, per the value mask.
    [StructLayout(LayoutKind.Sequential)]
    private struct XSetWindowAttributes
    {
        public nint background_pixmap;
        public nint background_pixel;
        public nint border_pixmap;
        public nint border_pixel;
        public int bit_gravity;
        public int win_gravity;
        public int backing_store;
        public nint backing_planes;
        public nint backing_pixel;
        public int save_under;
        public nint event_mask;
        public nint do_not_propagate_mask;
        public int override_redirect;
        public nint colormap;
        public nint cursor;
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XChangeWindowAttributes(IntPtr display, IntPtr window, nint valueMask, ref XSetWindowAttributes attributes);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);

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

        // A layered window isn't guaranteed to be drawn until SetLayeredWindowAttributes (or
        // UpdateLayeredWindow) has been called on it: without this the OSD was sometimes "shown"
        // (IsWindowVisible = true, right position) yet nothing appeared on screen.
        const uint LWA_ALPHA = 0x2;
        SetLayeredWindowAttributes(handle, 0, 255, LWA_ALPHA);
    }

    private void BringToTopmost()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;

        var HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
#endif
}
