#if WINDOWS
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using DeejControl.Models;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DeejControl.Services;

/// <summary>
/// Windows audio backend using NAudio / Windows Core Audio (WASAPI).
/// Compiled only for the net10.0-windows target.
///
/// Every public method takes <see cref="_lockObject"/> for its *entire* body (not just the
/// session lookup) and does all COM/session work while holding it. That single change fixes a
/// real race: the previous version fetched sessions under the lock, returned them, and only
/// *then* (lock released) read/wrote their volume — so a concurrent caller could refresh (and
/// dispose) the device's session manager in between, leaving the caller holding disposed COM
/// objects and silently no-op'ing. Session lookups are also cached for <see cref="SnapshotTtl"/>
/// instead of forcing a full device + session re-enumeration on every single call: this backend
/// is polled at 10 Hz per channel by the LED controller plus ~2 Hz by the UI, and each
/// enumeration re-resolves every session's owning process name.
///
/// Store (MSIX) apps can spread their audio over several processes of the same package — e.g.
/// Apple Music opens one session for AppleMusic.exe and plays the actual sound through
/// AMPLibraryAgent.exe. The Windows mixer shows both as "Apple Music", so a process target also
/// covers every session whose process belongs to the same package as the target process (see
/// <see cref="GetSessionsForProcessLocked"/>); "others" excludes those sessions accordingly.
/// </summary>
public class WindowsAudioService : IAudioService
{
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromMilliseconds(300);

    private MMDeviceEnumerator? _deviceEnumerator;
    private MMDevice? _defaultDevice;
    private readonly object _lockObject = new();

    private SessionSnapshot? _snapshot;
    private DateTime _snapshotAt = DateTime.MinValue;

    // Swapped as a whole on config change, never mutated → safe to read without the lock.
    private volatile IReadOnlySet<string> _mappedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private sealed class SessionSnapshot
    {
        public SessionSnapshot(List<SessionEntry> entries) => Entries = entries;
        public List<SessionEntry> Entries { get; }

        /// <summary>Package family of each target looked up during this snapshot's lifetime
        /// (null = not a packaged app / not running), so the lookup isn't repeated at 10 Hz.</summary>
        public Dictionary<string, string?> PackageByTarget { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="Package">MSIX package family name of the owning process, null for a classic Win32 app.</param>
    private sealed record SessionEntry(AudioSessionControl Session, string ProcessName, string? Package);

    public void Initialize()
    {
        try
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _defaultDevice = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error initializing audio service: {ex.Message}");
            throw;
        }
    }

    // ── Master ──────────────────────────────────────────────────────────
    public float GetMasterVolume()
    {
        lock (_lockObject) return GetMasterVolumeLocked();
    }

    public void SetMasterVolume(float volume)
    {
        lock (_lockObject) SetMasterVolumeLocked(volume);
    }

    public bool GetMasterMute()
    {
        lock (_lockObject) return GetMasterMuteLocked();
    }

    public void SetMasterMute(bool mute)
    {
        lock (_lockObject) SetMasterMuteLocked(mute);
    }

    public void ToggleMasterMute()
    {
        lock (_lockObject) SetMasterMuteLocked(!GetMasterMuteLocked());
    }

    private float GetMasterVolumeLocked()
    {
        try
        {
            using var masterDevice = GetMasterEndpointLocked();
            return masterDevice?.AudioEndpointVolume?.MasterVolumeLevelScalar ?? 0f;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error getting master volume: {ex.Message}");
            return 0f;
        }
    }

    private void SetMasterVolumeLocked(float volume)
    {
        try
        {
            using var masterDevice = GetMasterEndpointLocked();
            if (masterDevice?.AudioEndpointVolume != null)
                masterDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error setting master volume: {ex.Message}");
        }
    }

    private bool GetMasterMuteLocked()
    {
        try
        {
            using var masterDevice = GetMasterEndpointLocked();
            return masterDevice?.AudioEndpointVolume?.Mute ?? false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error getting master mute: {ex.Message}");
            return false;
        }
    }

    private void SetMasterMuteLocked(bool mute)
    {
        try
        {
            using var masterDevice = GetMasterEndpointLocked();
            if (masterDevice?.AudioEndpointVolume != null)
                masterDevice.AudioEndpointVolume.Mute = mute;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error setting master mute: {ex.Message}");
        }
    }

    // ── Per-process (sessions) ────────────────────────────────────────────
    public float GetProcessVolume(string processName)
    {
        lock (_lockObject) return GetVolumeLocked(GetSessionsForProcessLocked(processName), processName);
    }

    public void SetProcessVolume(string processName, float volume)
    {
        lock (_lockObject) SetVolumeLocked(GetSessionsForProcessLocked(processName), volume);
    }

    public bool GetProcessMute(string processName)
    {
        lock (_lockObject)
        {
            try
            {
                return IsMutedLocked(GetSessionsForProcessLocked(processName));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting process mute for '{processName}': {ex.Message}");
                return false;
            }
        }
    }

    public void SetProcessMute(string processName, bool mute)
    {
        lock (_lockObject) SetMuteLocked(GetSessionsForProcessLocked(processName), mute);
    }

    public void ToggleProcessMute(string processName)
    {
        lock (_lockObject) ToggleMuteLocked(GetSessionsForProcessLocked(processName));
    }

    // ── "Others" (every session no process channel claims) ─────────────
    public void SetMappedProcesses(IReadOnlySet<string> processNames)
    {
        _mappedProcesses = processNames;
    }

    public float GetOthersVolume()
    {
        lock (_lockObject) return GetVolumeLocked(GetUnmappedSessionsLocked(), "others");
    }

    public void SetOthersVolume(float volume)
    {
        lock (_lockObject) SetVolumeLocked(GetUnmappedSessionsLocked(), volume);
    }

    public void ToggleOthersMute()
    {
        lock (_lockObject) ToggleMuteLocked(GetUnmappedSessionsLocked());
    }

    // ── Session-list helpers (must only be called while holding _lockObject) ─
    private static float GetVolumeLocked(List<AudioSessionControl> sessions, string label)
    {
        try
        {
            // Browsers can expose multiple sessions with different per-session volumes.
            // Use the highest session volume to avoid reporting 0 from an unrelated sub-session.
            return sessions.Where(s => s.SimpleAudioVolume != null)
                           .Select(s => s.SimpleAudioVolume.Volume)
                           .DefaultIfEmpty(0f).Max();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error getting volume for '{label}': {ex.Message}");
            return 0f;
        }
    }

    private void SetVolumeLocked(List<AudioSessionControl> sessions, float volume)
    {
        var clampedVolume = Math.Clamp(volume, 0f, 1f);
        try
        {
            foreach (var session in sessions)
            {
                try
                {
                    if (session.SimpleAudioVolume != null)
                        session.SimpleAudioVolume.Volume = clampedVolume;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error setting volume for session: {ex.Message}");
                }
            }
        }
        finally
        {
            InvalidateSnapshotLocked(); // the very next read (LED/OSD) must see the new value
        }
    }

    private static bool IsMutedLocked(List<AudioSessionControl> sessions)
        => sessions.Count > 0 &&
           sessions.Where(s => s.SimpleAudioVolume != null).All(s => s.SimpleAudioVolume.Mute);

    private void ToggleMuteLocked(List<AudioSessionControl> sessions)
        => SetMuteLocked(sessions, !IsMutedLocked(sessions));

    private void SetMuteLocked(List<AudioSessionControl> sessions, bool mute)
    {
        try
        {
            foreach (var session in sessions)
            {
                try
                {
                    if (session.SimpleAudioVolume != null)
                        session.SimpleAudioVolume.Mute = mute;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error setting mute for session: {ex.Message}");
                }
            }
        }
        finally
        {
            InvalidateSnapshotLocked();
        }
    }

    public List<string> GetRunningAudioProcesses()
    {
        lock (_lockObject)
        {
            try
            {
                return GetSnapshotLocked().Entries
                    .Select(e => e.ProcessName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting running audio processes: {ex.Message}");
                return new List<string>();
            }
        }
    }

    public ChannelState GetChannelState(Channel channel)
    {
        lock (_lockObject)
        {
            var state = new ChannelState
            {
                ChannelId = channel.Id,
                Name = channel.Name,
                Target = AudioStateHelper.DisplayTarget(channel),
                Input = channel.Input
            };

            if (channel.TargetType == ChannelTargetType.Master)
            {
                state.Volume = GetMasterVolumeLocked() * 100f;
                state.IsMuted = GetMasterMuteLocked();
                state.IsActive = true;
                state.HasSession = true;
            }
            else
            {
                var isOthers = channel.TargetType == ChannelTargetType.Others;
                var sessions = isOthers ? GetUnmappedSessionsLocked() : GetSessionsForProcessLocked(channel.Target);

                state.Volume = GetVolumeLocked(sessions, channel.Name) * 100f;
                state.IsMuted = IsMutedLocked(sessions);
                state.HasSession = sessions.Count > 0;

                // "Process running" has no single process to look for on an "others" channel:
                // there, having any unmapped session at all counts as running.
                state.IsActive = channel.LedMode == ChannelLedMode.Session
                    ? sessions.Any(s => s.State == AudioSessionState.AudioSessionStateActive)
                    : isOthers ? sessions.Count > 0 : ProcessIsRunning(channel.Target);
            }

            state.Volume = AudioStateHelper.RoundVolumeForDisplay(state.Volume);
            state.LedState = AudioStateHelper.ComputeLedState(state.IsActive, state.IsMuted);
            return state;
        }
    }

    // ── Session snapshot (must only be called while holding _lockObject) ─
    private SessionSnapshot GetSnapshotLocked()
    {
        var now = DateTime.UtcNow;
        if (_snapshot != null && now - _snapshotAt < SnapshotTtl)
            return _snapshot;

        EnsureDefaultDeviceLocked(forceRefresh: true);

        var entries = new List<SessionEntry>();
        var sessions = _defaultDevice?.AudioSessionManager?.Sessions;
        if (sessions != null)
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (session == null) continue;

                var processId = session.GetProcessID;
                if (processId == 0) continue;

                try
                {
                    var name = Process.GetProcessById((int)processId).ProcessName;
                    entries.Add(new SessionEntry(session, name, GetPackageFamily(processId)));
                }
                catch
                {
                    // Process might not exist anymore.
                }
            }
        }

        _snapshot = new SessionSnapshot(entries);
        _snapshotAt = now;
        return _snapshot;
    }

    private void InvalidateSnapshotLocked() => _snapshotAt = DateTime.MinValue;

    /// <summary>Sessions of the target process, plus those of any process from the same MSIX
    /// package (see the class comment).</summary>
    private List<AudioSessionControl> GetSessionsForProcessLocked(string processName)
    {
        var normalizedTarget = AudioStateHelper.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(normalizedTarget))
            return new List<AudioSessionControl>();

        var snapshot = GetSnapshotLocked();
        var package = GetTargetPackageLocked(snapshot, normalizedTarget);
        return snapshot.Entries
            .Where(e => string.Equals(e.ProcessName, normalizedTarget, StringComparison.OrdinalIgnoreCase)
                        || (package != null && string.Equals(e.Package, package, StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.Session)
            .ToList();
    }

    private List<AudioSessionControl> GetUnmappedSessionsLocked()
    {
        var mapped = _mappedProcesses;
        var snapshot = GetSnapshotLocked();
        var mappedPackages = mapped
            .Select(m => GetTargetPackageLocked(snapshot, m))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return snapshot.Entries
            .Where(e => !mapped.Contains(e.ProcessName) && (e.Package == null || !mappedPackages.Contains(e.Package)))
            .Select(e => e.Session)
            .ToList();
    }

    /// <summary>Package family of the (normalized) target process: taken from its own audio
    /// session when it has one, otherwise from the running process — a packaged app's main
    /// process doesn't necessarily own a session (only its helper might).</summary>
    private static string? GetTargetPackageLocked(SessionSnapshot snapshot, string normalizedTarget)
    {
        if (snapshot.PackageByTarget.TryGetValue(normalizedTarget, out var cached))
            return cached;

        var package = snapshot.Entries
            .FirstOrDefault(e => string.Equals(e.ProcessName, normalizedTarget, StringComparison.OrdinalIgnoreCase))?.Package;

        if (package == null)
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(normalizedTarget))
                {
                    using (process)
                        package ??= GetPackageFamily((uint)process.Id);
                }
            }
            catch { /* process list unavailable: treat as unpackaged */ }
        }

        snapshot.PackageByTarget[normalizedTarget] = package;
        return package;
    }

    // ── MSIX package lookup ──────────────────────────────────────────────
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder? name);

    /// <summary>MSIX package family name of a process, or null for a classic (unpackaged) app or
    /// a process we can't open (e.g. elevated).</summary>
    private static string? GetPackageFamily(uint processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            uint length = 0;
            if (GetPackageFamilyName(handle, ref length, null) != ErrorInsufficientBuffer || length == 0)
                return null; // APPMODEL_ERROR_NO_PACKAGE for unpackaged apps

            var name = new StringBuilder((int)length);
            return GetPackageFamilyName(handle, ref length, name) == 0 ? name.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool ProcessIsRunning(string processName)
    {
        try
        {
            var normalizedTarget = AudioStateHelper.NormalizeProcessName(processName);
            return !string.IsNullOrWhiteSpace(normalizedTarget) && Process.GetProcessesByName(normalizedTarget).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private MMDevice? GetMasterEndpointLocked()
    {
        _deviceEnumerator ??= new MMDeviceEnumerator();

        try { return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console); }
        catch { /* try next role */ }

        try { return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch { /* try next role */ }

        try { return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications); }
        catch { return null; }
    }

    private void EnsureDefaultDeviceLocked(bool forceRefresh)
    {
        _deviceEnumerator ??= new MMDeviceEnumerator();

        if (forceRefresh && _defaultDevice != null)
        {
            _defaultDevice.Dispose();
            _defaultDevice = null;
        }

        _defaultDevice ??= _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    public void Dispose()
    {
        lock (_lockObject)
        {
            _defaultDevice?.Dispose();
            _deviceEnumerator?.Dispose();
        }
    }
}
#endif
