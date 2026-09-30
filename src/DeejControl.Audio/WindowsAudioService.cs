#if WINDOWS
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using DeejControl.Models;
using System.Diagnostics;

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
        public SessionSnapshot(List<(AudioSessionControl Session, string ProcessName)> entries) => Entries = entries;
        public List<(AudioSessionControl Session, string ProcessName)> Entries { get; }
    }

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
            }
            else
            {
                var isOthers = channel.TargetType == ChannelTargetType.Others;
                var sessions = isOthers ? GetUnmappedSessionsLocked() : GetSessionsForProcessLocked(channel.Target);

                state.Volume = GetVolumeLocked(sessions, channel.Name) * 100f;
                state.IsMuted = IsMutedLocked(sessions);

                // "Process running" has no single process to look for on an "others" channel:
                // there, having any unmapped session at all counts as running.
                state.IsActive = channel.LedMode == ChannelLedMode.Session
                    ? sessions.Any(s => s.State == AudioSessionState.AudioSessionStateActive)
                    : isOthers ? sessions.Count > 0 : ProcessIsRunning(channel.Target);
            }

            state.Volume = AudioStateHelper.SnapVolumeForDisplay(state.Volume);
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

        var entries = new List<(AudioSessionControl, string)>();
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
                    entries.Add((session, name));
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

    private List<AudioSessionControl> GetSessionsForProcessLocked(string processName)
    {
        var normalizedTarget = AudioStateHelper.NormalizeProcessName(processName);
        if (string.IsNullOrWhiteSpace(normalizedTarget))
            return new List<AudioSessionControl>();

        return GetSnapshotLocked().Entries
            .Where(e => string.Equals(e.ProcessName, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Session)
            .ToList();
    }

    private List<AudioSessionControl> GetUnmappedSessionsLocked()
    {
        var mapped = _mappedProcesses;
        return GetSnapshotLocked().Entries
            .Where(e => !mapped.Contains(e.ProcessName))
            .Select(e => e.Session)
            .ToList();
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
