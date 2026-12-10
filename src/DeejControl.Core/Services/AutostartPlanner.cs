using System.Text;

namespace DeejControl.Services;

public enum AutostartAction { None, Write, Remove }

/// <summary>
/// Pure part of "start with the system" (the OS side lives in the app's AutostartService):
/// what to register for the running binary, and whether what's registered must change.
/// Both entries pass <c>--minimized</c>: at login the app starts in the tray, without a window.
/// </summary>
public static class AutostartPlanner
{
    public const string MinimizedArg = "--minimized";

    /// <summary>Content of <c>~/.config/autostart/deejcontrol.desktop</c> (XDG autostart).</summary>
    public static string LinuxDesktopEntry(string exePath)
    {
        var sb = new StringBuilder();
        sb.Append("[Desktop Entry]\n");
        sb.Append("Type=Application\n");
        sb.Append("Name=deej·studio\n");
        sb.Append("Comment=Arduino volume mixer (tray)\n");
        sb.Append($"Exec={QuoteDesktopExecArg(exePath)} {MinimizedArg}\n");
        sb.Append("Icon=deejcontrol\n");
        sb.Append("Terminal=false\n");
        sb.Append("X-GNOME-Autostart-enabled=true\n");
        sb.Append("X-GNOME-Autostart-Delay=0\n");
        return sb.ToString();
    }

    /// <summary>Value of the <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> entry.</summary>
    public static string WindowsRunCommand(string exePath) => $"\"{exePath}\" {MinimizedArg}";

    /// <summary>What to do given what is registered now (null = nothing) and what should be.</summary>
    public static AutostartAction Decide(bool wanted, string? current, string expected) =>
        wanted
            ? (current == expected ? AutostartAction.None : AutostartAction.Write)
            : (current == null ? AutostartAction.None : AutostartAction.Remove);

    // Desktop Entry spec, "Exec key": an argument with reserved characters goes in double
    // quotes, where " ` $ \ are backslash-escaped; then the value itself escapes \ again.
    private static string QuoteDesktopExecArg(string arg)
    {
        const string reserved = " \t\n\"'\\><~|&;$*?#()`";
        if (arg.IndexOfAny(reserved.ToCharArray()) < 0) return arg;
        var inner = new StringBuilder();
        foreach (var c in arg)
        {
            if (c is '"' or '`' or '$' or '\\') inner.Append('\\');
            inner.Append(c);
        }
        return "\"" + inner.ToString().Replace("\\", "\\\\") + "\"";
    }
}
