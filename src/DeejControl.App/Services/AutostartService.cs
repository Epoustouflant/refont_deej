namespace DeejControl.Services;

/// <summary>
/// "Start with the system": registers the running binary to start at login, in the tray
/// (<c>--minimized</c>), or removes that registration — following <c>DeejConfig.StartWithSystem</c>.
/// <list type="bullet">
/// <item>Windows: scheduled task <c>Deej Autostart</c> with a logon trigger (see
/// <see cref="AutostartPlanner.WindowsTaskXml"/>: it starts earlier than a Run key entry).
/// Takes over the task Léo had made by hand, which lacked <c>--minimized</c>.</item>
/// <item>Linux: <c>$XDG_CONFIG_HOME/autostart/deejcontrol.desktop</c> (XDG autostart, GNOME and
/// others) — the same file scripts/install-linux.sh used to write.</item>
/// </list>
/// Called at every start: an entry pointing to another path (app moved) is rewritten, an
/// identical one is left untouched. Only installed builds register themselves (a
/// <c>dotnet run</c> would otherwise put its bin/ in the login items).
/// </summary>
public static class AutostartService
{
    private const string WindowsTaskName = "Deej Autostart";

    /// <summary>Null when this build can register itself, else why not (shown in the UI).</summary>
    public static string? UnavailableReason
    {
        get
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return "Système non pris en charge";
            if (!BuildInfo.IsInstalledBuild) return "Build de développement : pas de lancement au démarrage";
            if (string.IsNullOrEmpty(Environment.ProcessPath)) return "Chemin de l'app introuvable";
            return null;
        }
    }

    public static bool IsAvailable => UnavailableReason == null;

    /// <summary>Brings the OS registration in line with <paramref name="wanted"/>. Never throws:
    /// returns an error message instead (null = fine).</summary>
    public static string? Apply(bool wanted)
    {
        if (!IsAvailable) return null;
        try
        {
            var exe = Environment.ProcessPath!;
            if (OperatingSystem.IsWindows()) ApplyWindows(wanted, exe);
            else ApplyLinux(wanted, exe);
            return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Autostart] {ex.Message}");
            return ex.Message;
        }
    }

    private static void ApplyLinux(bool wanted, string exe)
    {
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(configHome))
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        var file = Path.Combine(configHome, "autostart", "deejcontrol.desktop");

        var expected = AutostartPlanner.LinuxDesktopEntry(exe);
        var current = File.Exists(file) ? File.ReadAllText(file) : null;
        switch (AutostartPlanner.Decide(wanted, current, expected))
        {
            case AutostartAction.Write:
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var tmp = file + ".tmp";
                File.WriteAllText(tmp, expected);
                File.Move(tmp, file, overwrite: true);
                Console.WriteLine($"[Autostart] wrote {file}");
                break;
            case AutostartAction.Remove:
                File.Delete(file);
                Console.WriteLine($"[Autostart] removed {file}");
                break;
        }
    }

    private static void ApplyWindows(bool wanted, string exe)
    {
#if WINDOWS
        // schtasks rather than the COM Task Scheduler API: no interop to maintain, and creating
        // from XML works without admin rights for a task running as the current user (checked on
        // Léo's PC). Not "schtasks /Change /TR": that one asks for the user's password.
        var (found, xml) = RunSchtasks($"/Query /TN \"{WindowsTaskName}\" /XML");
        var current = found == 0 ? AutostartPlanner.WindowsTaskCommand(xml) : null;
        switch (AutostartPlanner.Decide(wanted, current, AutostartPlanner.WindowsCommand(exe)))
        {
            case AutostartAction.Write:
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value
                    ?? throw new InvalidOperationException("SID de l'utilisateur introuvable");
                var file = Path.Combine(Path.GetTempPath(), $"deej-autostart-{Environment.ProcessId}.xml");
                try
                {
                    // schtasks wants the encoding the XML declares: UTF-16 with its BOM.
                    File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                        + AutostartPlanner.WindowsTaskXml(exe, sid), System.Text.Encoding.Unicode);
                    var created = RunSchtasks($"/Create /TN \"{WindowsTaskName}\" /XML \"{file}\" /F");
                    // A task made from an elevated prompt (Léo's original one) is read-only for
                    // the user: schtasks says "access denied" and only an admin can replace it.
                    if (created.ExitCode != 0 && found == 0)
                        throw new InvalidOperationException(
                            $"la tâche « {WindowsTaskName} » existante n'est pas modifiable sans droits administrateur "
                            + $"({created.Output.Trim()}). Supprime-la une fois depuis un terminal administrateur : "
                            + $"schtasks /Delete /TN \"{WindowsTaskName}\" /F — l'app la recrée au lancement suivant.");
                    Check(created, "créer");
                }
                finally { File.Delete(file); }
                Console.WriteLine($"[Autostart] scheduled task \"{WindowsTaskName}\" set to {AutostartPlanner.WindowsCommand(exe)}");
                break;
            case AutostartAction.Remove:
                Check(RunSchtasks($"/Delete /TN \"{WindowsTaskName}\" /F"), "supprimer");
                Console.WriteLine($"[Autostart] scheduled task \"{WindowsTaskName}\" removed");
                break;
        }
#else
        // The Windows release is the net10.0-windows target; a net10.0 build running on
        // Windows (dotnet run -f net10.0) is never an installed build.
        _ = wanted; _ = exe;
        throw new PlatformNotSupportedException("build sans la cible Windows");
#endif
    }

    private static void Check((int ExitCode, string Output) result, string action)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException(
                $"impossible de {action} la tâche planifiée « {WindowsTaskName} » (schtasks : {result.ExitCode}) {result.Output.Trim()}");
    }

    /// <summary>Runs schtasks.exe; Output = stdout, or stderr when it failed.</summary>
    private static (int ExitCode, string Output) RunSchtasks(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
#if WINDOWS
        // schtasks writes in the console (OEM) code page: "Accès refusé", not "AccŠs refus‚".
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        psi.StandardOutputEncoding = oem;
        psi.StandardErrorEncoding = oem;
#endif
        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(15_000)) { try { p.Kill(); } catch { } return (-1, "délai dépassé"); }
        return p.ExitCode == 0 ? (0, stdout.Result) : (p.ExitCode, stderr.Result);
    }
}
