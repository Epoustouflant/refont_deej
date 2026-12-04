using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DeejControl.Services;

/// <summary>
/// Auto-update of an installed build (Windows and Linux) from the GitHub releases that CI
/// publishes on every push to main (.github/workflows/release.yml).
///
/// Loop: 15 s after start, then every 10 min, ask for the latest release; a newer one is
/// downloaded and extracted next to the install dir (<c>&lt;install&gt;.update</c>). If the window
/// is hidden (tray) it is installed right away, otherwise when the window is next hidden, or
/// from the button of the Appareil tab. Installing = start a detached script that waits for this
/// process to exit, swaps the directories and relaunches; then the app quits.
///
/// Only builds published with <c>-p:DeejAutoUpdate=true</c> update themselves (CI and the install
/// scripts set it): a <c>dotnet run</c> from a checkout never touches its bin/ directory.
/// <c>DEEJ_NO_UPDATE=1</c> disables it. A private repository needs a read token, from
/// <c>DEEJ_UPDATE_TOKEN</c> or the file <c>update-token</c> next to config.json.
/// </summary>
public sealed class AppUpdater : IDisposable
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);

    private readonly UpdateService _service;
    private readonly string _installDir;
    private readonly string _stagingDir;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _checkLock = new(1, 1);
    private Func<bool> _isWindowVisible = () => false;
    private Action<bool>? _restart;

    private AvailableUpdate? _staged;

    public Version CurrentVersion => _service.CurrentVersion;
    public string Status { get; private set; } = "À jour";
    public bool ReadyToInstall => _staged != null;
    public Version? StagedVersion => _staged?.Version;

    /// <summary>Raised (on a worker thread) when Status/ReadyToInstall change.</summary>
    public event Action? StateChanged;

    private AppUpdater(UpdateService service, string installDir)
    {
        _service = service;
        _installDir = installDir;
        _stagingDir = installDir + ".update";
    }

    /// <summary>The running version (from the assembly), for display even when updates are off.</summary>
    public static Version RunningVersion() =>
        UpdatePlanner.ParseVersion(Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? new Version(0, 0, 0);

    /// <summary>Null when this build must not update itself (dev build, opt-out, unsupported OS…).</summary>
    public static AppUpdater? TryCreate()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("DEEJ_NO_UPDATE") == "1") return null;
            var enabled = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Any(a => a.Key == "DeejAutoUpdate" && a.Value == "true") == true;
            if (!enabled) return null;
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return null;

            var installDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (!CanWriteNextTo(installDir))
            {
                Console.WriteLine($"[Update] {installDir} is not writable: auto-update disabled");
                return null;
            }

            var repo = Environment.GetEnvironmentVariable("DEEJ_UPDATE_REPO");
            if (string.IsNullOrWhiteSpace(repo)) repo = UpdateService.DefaultRepository;
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var service = new UpdateService(http, repo, ReadToken(), RunningVersion(), RuntimeInformation.RuntimeIdentifier);
            return new AppUpdater(service, installDir);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Update] disabled: {ex.Message}");
            return null;
        }
    }

    private static string? ReadToken()
    {
        var env = Environment.GetEnvironmentVariable("DEEJ_UPDATE_TOKEN");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
            "DeejControl", "update-token");
        return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
    }

    private static bool CanWriteNextTo(string dir)
    {
        var parent = Path.GetDirectoryName(dir);
        if (parent == null) return false;
        var probe = Path.Combine(parent, $".deej-write-test-{Environment.ProcessId}");
        try
        {
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <param name="isWindowVisible">Whether the main window is on screen (read on a worker thread).</param>
    /// <param name="restart">Quits the app; the argument says whether to reopen the window after.</param>
    public void Start(Func<bool> isWindowVisible, Action<bool> restart)
    {
        _isWindowVisible = isWindowVisible;
        _restart = restart;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FirstCheckDelay, _cts.Token).ConfigureAwait(false);
                while (!_cts.IsCancellationRequested)
                {
                    await CheckNowAsync().ConfigureAwait(false);
                    await Task.Delay(CheckInterval, _cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>One check: download + stage a newer release, install it if nobody is looking.</summary>
    public async Task CheckNowAsync()
    {
        if (!await _checkLock.WaitAsync(0).ConfigureAwait(false)) return; // already checking
        try
        {
            SetStatus("Recherche de mise à jour…");
            var update = await _service.CheckAsync(_cts.Token).ConfigureAwait(false);
            if (update == null)
            {
                SetStatus(_staged != null ? StagedStatus()
                    : _service.LastCheckNotFound ? "Aucune release trouvée (dépôt privé sans jeton ?)"
                    : $"À jour (vérifié à {DateTime.Now:HH:mm})");
                return;
            }
            if (_staged?.Version != update.Version)
            {
                SetStatus($"Téléchargement de la version {update.Version}…");
                await _service.DownloadAndStageAsync(update, _stagingDir, _cts.Token).ConfigureAwait(false);
                _staged = update;
                Console.WriteLine($"[Update] {update.Version} staged in {_stagingDir}");
            }
            SetStatus(StagedStatus());
            if (!_isWindowVisible()) InstallAndRestart();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Console.WriteLine($"[Update] check failed: {ex.Message}");
            SetStatus(_staged != null ? StagedStatus() : $"Échec de la vérification : {ex.Message}");
        }
        finally
        {
            _checkLock.Release();
        }
    }

    /// <summary>Called when the window goes to the tray: a staged update is installed then.</summary>
    public void OnWindowHidden()
    {
        if (_staged != null) InstallAndRestart();
    }

    /// <summary>Starts the swap script and quits the app (it is relaunched by the script).</summary>
    public void InstallAndRestart()
    {
        if (_staged == null || _restart == null || !Directory.Exists(_stagingDir)) return;
        var showWindow = _isWindowVisible();
        try
        {
            if (OperatingSystem.IsWindows()) StartWindowsSwapper(showWindow);
            else StartLinuxSwapper(showWindow);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Update] could not start the installer: {ex.Message}");
            SetStatus($"Échec de l'installation : {ex.Message}");
            return;
        }
        Console.WriteLine($"[Update] installing {_staged.Version} and restarting");
        _staged = null;
        _restart(showWindow);
    }

    private string StagedStatus() => $"Version {_staged!.Version} prête : installée au prochain passage dans le tray";

    private void SetStatus(string status)
    {
        Status = status;
        StateChanged?.Invoke();
    }

    // The script outlives this process: it waits for it to exit (the exe/dir is in use until
    // then), renames install → install.old and install.update → install (same parent, so
    // atomic renames), rolls back if the second rename fails, then relaunches.

    private const string LinuxSwapScript = """
        #!/bin/sh
        pid="$1"; app="$2"; new="$3"; mode="$4"
        i=0
        while kill -0 "$pid" 2>/dev/null && [ "$i" -lt 150 ]; do sleep 0.2; i=$((i+1)); done
        old="$app.old"
        rm -rf "$old"
        if mv "$app" "$old"; then
          if mv "$new" "$app"; then rm -rf "$old"; else mv "$old" "$app"; fi
        fi
        chmod +x "$app/DeejControl" 2>/dev/null
        rm -f "$0"
        if [ "$mode" = "show" ]; then exec "$app/DeejControl" </dev/null >/dev/null 2>&1
        else exec "$app/DeejControl" --minimized </dev/null >/dev/null 2>&1; fi
        """;

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private void StartLinuxSwapper(bool showWindow)
    {
        var script = Path.Combine(Path.GetTempPath(), $"deej-update-{Environment.ProcessId}.sh");
        File.WriteAllText(script, LinuxSwapScript.Replace("\r\n", "\n") + "\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string[] args = [script, Environment.ProcessId.ToString(), _installDir, _stagingDir, showWindow ? "show" : "min"];
        // Under GNOME the app runs in a systemd unit (autostart service or app scope): when this
        // process exits, systemd kills what is left in that cgroup — including the script. A
        // transient scope of its own keeps the script (and the relaunched app) alive.
        var systemdRun = FindOnPath("systemd-run");
        var psi = systemdRun != null
            ? new ProcessStartInfo(systemdRun) { ArgumentList = { "--user", "--scope", "--quiet", "--collect", "/bin/sh" } }
            : new ProcessStartInfo("/bin/sh");
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.UseShellExecute = false;
        psi.WorkingDirectory = Path.GetTempPath();
        Process.Start(psi);
    }

    private const string WindowsSwapScript = """
        param([int]$AppPid, [string]$App, [string]$New, [int]$Show)
        Wait-Process -Id $AppPid -Timeout 30 -ErrorAction SilentlyContinue
        $old = "$App.old"
        Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue
        $moved = $false
        for ($i = 0; $i -lt 20 -and -not $moved; $i++) {
            try { Move-Item -LiteralPath $App -Destination $old -ErrorAction Stop; $moved = $true }
            catch { Start-Sleep -Milliseconds 500 }
        }
        if ($moved) {
            try { Move-Item -LiteralPath $New -Destination $App -ErrorAction Stop }
            catch { Move-Item -LiteralPath $old -Destination $App }
            Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue
        } else {
            # Something (an Explorer window…) holds the folder: overwrite the files in place.
            Copy-Item -Path (Join-Path $New '*') -Destination $App -Recurse -Force
            Remove-Item -LiteralPath $New -Recurse -Force -ErrorAction SilentlyContinue
        }
        $exe = Join-Path $App 'DeejControl.exe'
        if ($Show -eq 1) { Start-Process -FilePath $exe -WorkingDirectory $App }
        else { Start-Process -FilePath $exe -WorkingDirectory $App -ArgumentList '--minimized' }
        Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
        """;

    private void StartWindowsSwapper(bool showWindow)
    {
        var script = Path.Combine(Path.GetTempPath(), $"deej-update-{Environment.ProcessId}.ps1");
        File.WriteAllText(script, WindowsSwapScript);
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
            ArgumentList =
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden",
                "-File", script,
                "-AppPid", Environment.ProcessId.ToString(),
                "-App", _installDir,
                "-New", _stagingDir,
                "-Show", showWindow ? "1" : "0",
            },
        };
        Process.Start(psi);
    }

    private static string? FindOnPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Length == 0) continue;
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _service.Dispose();
    }
}
