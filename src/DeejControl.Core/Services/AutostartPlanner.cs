using System.Text;
using System.Xml.Linq;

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

    /// <summary>Command line the Windows login task runs (compared with <see cref="WindowsTaskCommand"/>).</summary>
    public static string WindowsCommand(string exePath) => $"\"{exePath}\" {MinimizedArg}";

    private static readonly XNamespace TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>
    /// Definition of the "Deej Autostart" scheduled task, for <c>schtasks /Create /XML</c>.
    /// A logon task rather than the HKCU Run key: Windows starts it right at logon, before the
    /// Run entries (which Explorer launches late, one after the other) — deej answers much
    /// sooner after a boot. Interactive token of the user (no password, no admin rights), same
    /// settings as the task Léo first made by hand: priority 4 (normal, not the default
    /// below-normal 7), no time limit, kept on battery, one instance.
    /// </summary>
    public static string WindowsTaskXml(string exePath, string userSid)
    {
        XElement E(string name, params object[] content) => new(TaskNs + name, content);
        var doc = new XDocument(
            E("Task", new XAttribute("version", "1.3"),
                E("RegistrationInfo", E("Description", "Lance deej·studio à l'ouverture de session, dans la zone de notification")),
                E("Principals", E("Principal", new XAttribute("id", "Author"),
                    E("UserId", userSid),
                    E("LogonType", "InteractiveToken"),
                    E("RunLevel", "LeastPrivilege"))),
                E("Settings",
                    E("DisallowStartIfOnBatteries", "false"),
                    E("StopIfGoingOnBatteries", "false"),
                    E("ExecutionTimeLimit", "PT0S"),
                    E("MultipleInstancesPolicy", "IgnoreNew"),
                    E("Priority", "4"),
                    E("StartWhenAvailable", "true")),
                E("Triggers", E("LogonTrigger", E("UserId", userSid))),
                E("Actions", new XAttribute("Context", "Author"),
                    E("Exec",
                        E("Command", exePath),
                        E("Arguments", MinimizedArg),
                        E("WorkingDirectory", exePath[..Math.Max(exePath.LastIndexOfAny(['\\', '/']), 0)])))));
        return doc.ToString();
    }

    /// <summary>Command line of a task's first Exec action, as <see cref="WindowsCommand"/> writes
    /// it; null if <paramref name="taskXml"/> isn't a task (e.g. schtasks' "not found" message).</summary>
    public static string? WindowsTaskCommand(string? taskXml)
    {
        if (string.IsNullOrWhiteSpace(taskXml)) return null;
        try
        {
            var exec = XDocument.Parse(taskXml.Trim()).Descendants(TaskNs + "Exec").FirstOrDefault();
            var command = exec?.Element(TaskNs + "Command")?.Value.Trim();
            if (string.IsNullOrEmpty(command)) return null;
            var args = exec!.Element(TaskNs + "Arguments")?.Value.Trim();
            var quoted = $"\"{command.Trim('"')}\"";
            return string.IsNullOrEmpty(args) ? quoted : $"{quoted} {args}";
        }
        catch (System.Xml.XmlException) { return null; }
    }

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
