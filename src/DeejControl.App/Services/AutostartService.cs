namespace DeejControl.Services;

/// <summary>
/// "Start with the system": registers the running binary to start at login, in the tray
/// (<c>--minimized</c>), or removes that registration — following <c>DeejConfig.StartWithSystem</c>.
/// <list type="bullet">
/// <item>Windows: value <c>DeejControl</c> of <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>
/// (no admin rights, shows in Task Manager's Startup tab). Also removes the old hand-made
/// scheduled task "Deej Autostart" pointing to the same exe.</item>
/// <item>Linux: <c>$XDG_CONFIG_HOME/autostart/deejcontrol.desktop</c> (XDG autostart, GNOME and
/// others) — the same file scripts/install-linux.sh used to write.</item>
/// </list>
/// Called at every start: an entry pointing to another path (app moved) is rewritten, an
/// identical one is left untouched. Only installed builds register themselves (a
/// <c>dotnet run</c> would otherwise put its bin/ in the login items).
/// </summary>
public static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DeejControl";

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
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        var expected = AutostartPlanner.WindowsRunCommand(exe);
        var current = key.GetValue(RunValueName) as string;
        switch (AutostartPlanner.Decide(wanted, current, expected))
        {
            case AutostartAction.Write:
                key.SetValue(RunValueName, expected);
                Console.WriteLine($"[Autostart] Run key set to {expected}");
                break;
            case AutostartAction.Remove:
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
                Console.WriteLine("[Autostart] Run key removed");
                break;
        }
        RemoveLegacyScheduledTask(exe);
#else
        // The Windows release is the net10.0-windows target; a net10.0 build running on
        // Windows (dotnet run -f net10.0) is never an installed build.
        _ = wanted; _ = exe;
        throw new PlatformNotSupportedException("build sans la cible Windows");
#endif
    }

    /// <summary>Before this setting existed, Windows autostart was a hand-made scheduled task
    /// "Deej Autostart" launching the exe without <c>--minimized</c> (window popping up at every
    /// login). The Run key replaces it: delete it, but only if it launches this very exe.</summary>
    private static void RemoveLegacyScheduledTask(string exe)
    {
        const string task = "Deej Autostart";
        var (code, xml) = RunSchtasks($"/Query /TN \"{task}\" /XML");
        if (code != 0 || !xml.Contains(exe, StringComparison.OrdinalIgnoreCase)) return;
        var (deleted, _) = RunSchtasks($"/Delete /TN \"{task}\" /F");
        Console.WriteLine(deleted == 0
            ? $"[Autostart] removed the legacy scheduled task \"{task}\""
            : $"[Autostart] could not remove the scheduled task \"{task}\" (exit {deleted})");
    }

    private static (int ExitCode, string Output) RunSchtasks(string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(10_000)) { try { p.Kill(); } catch { } return (-1, ""); }
        return (p.ExitCode, stdout.Result);
    }
}
