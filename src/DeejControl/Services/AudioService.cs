using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using DeejControl.Models;
using System.Diagnostics;

namespace DeejControl.Services;

public class AudioService : IDisposable
{
    private MMDeviceEnumerator? _deviceEnumerator;
    private MMDevice? _defaultDevice;
    private readonly Dictionary<string, List<AudioSessionControl>> _sessionCache = new();
    private readonly object _lockObject = new();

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

    public float GetMasterVolume()
    {
        lock (_lockObject)
        {
            try
            {
                using var masterDevice = GetMasterEndpoint();
                return masterDevice?.AudioEndpointVolume?.MasterVolumeLevelScalar ?? 0f;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting master volume: {ex.Message}");
                return 0f;
            }
        }
    }

    public void SetMasterVolume(float volume)
    {
        lock (_lockObject)
        {
            try
            {
                using var masterDevice = GetMasterEndpoint();
                if (masterDevice?.AudioEndpointVolume != null)
                {
                    masterDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting master volume: {ex.Message}");
            }
        }
    }

    public bool GetMasterMute()
    {
        lock (_lockObject)
        {
            try
            {
                using var masterDevice = GetMasterEndpoint();
                return masterDevice?.AudioEndpointVolume?.Mute ?? false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting master mute: {ex.Message}");
                return false;
            }
        }
    }

    public void SetMasterMute(bool mute)
    {
        lock (_lockObject)
        {
            try
            {
                using var masterDevice = GetMasterEndpoint();
                if (masterDevice?.AudioEndpointVolume != null)
                {
                    masterDevice.AudioEndpointVolume.Mute = mute;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting master mute: {ex.Message}");
            }
        }
    }

    public void ToggleMasterMute()
    {
        SetMasterMute(!GetMasterMute());
    }

    public List<AudioSessionControl> GetSessionsForProcess(string processName)
    {
        lock (_lockObject)
        {
            try
            {
                var sessions = new List<AudioSessionControl>();
                var normalizedTarget = NormalizeProcessName(processName);
                if (string.IsNullOrWhiteSpace(normalizedTarget))
                    return sessions;

                // Refresh endpoint/session manager to avoid stale session views
                // when apps are closed/reopened while DeejControl keeps running.
                EnsureDefaultDevice(forceRefresh: true);
                if (_defaultDevice?.AudioSessionManager?.Sessions == null)
                    return sessions;

                for (int i = 0; i < _defaultDevice.AudioSessionManager.Sessions.Count; i++)
                {
                    var session = _defaultDevice.AudioSessionManager.Sessions[i];
                    if (session == null)
                        continue;

                    var processId = session.GetProcessID;
                    if (processId == 0)
                        continue;

                    try
                    {
                        var process = Process.GetProcessById((int)processId);
                        if (string.Equals(
                            process.ProcessName,
                            normalizedTarget,
                            StringComparison.OrdinalIgnoreCase))
                        {
                            sessions.Add(session);
                        }
                    }
                    catch
                    {
                        // Process might not exist anymore.
                    }
                }

                return sessions;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting sessions for process '{processName}': {ex.Message}");
                return new List<AudioSessionControl>();
            }
        }
    }

    public float GetProcessVolume(string processName)
    {
        var sessions = GetSessionsForProcess(processName);
        if (!sessions.Any()) return 0f;

        // Browsers can expose multiple sessions with different per-session volumes.
        // Use the highest session volume to avoid reporting 0 from an unrelated sub-session.
        var volumes = sessions
            .Where(s => s?.SimpleAudioVolume != null)
            .Select(s => s!.SimpleAudioVolume.Volume)
            .ToList();

        if (volumes.Count == 0) return 0f;
        return volumes.Max();
    }

    public void SetProcessVolume(string processName, float volume)
    {
        var sessions = GetSessionsForProcess(processName);
        var clampedVolume = Math.Clamp(volume, 0f, 1f);

        foreach (var session in sessions)
        {
            try
            {
                if (session?.SimpleAudioVolume != null)
                {
                    session.SimpleAudioVolume.Volume = clampedVolume;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting volume for session: {ex.Message}");
            }
        }
    }

    public bool GetProcessMute(string processName)
    {
        var sessions = GetSessionsForProcess(processName);
        if (!sessions.Any()) return false;

        var muteStates = sessions
            .Where(s => s?.SimpleAudioVolume != null)
            .Select(s => s!.SimpleAudioVolume.Mute)
            .ToList();

        if (muteStates.Count == 0) return false;
        return muteStates.All(m => m);
    }

    public void SetProcessMute(string processName, bool mute)
    {
        var sessions = GetSessionsForProcess(processName);

        foreach (var session in sessions)
        {
            try
            {
                if (session?.SimpleAudioVolume != null)
                {
                    session.SimpleAudioVolume.Mute = mute;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting mute for session: {ex.Message}");
            }
        }
    }

    public void ToggleProcessMute(string processName)
    {
        SetProcessMute(processName, !GetProcessMute(processName));
    }

    public bool HasActiveSessions(string processName)
    {
        var sessions = GetSessionsForProcess(processName);
        return sessions.Any(s => s?.State == AudioSessionState.AudioSessionStateActive);
    }

    public bool ProcessIsRunning(string processName)
    {
        try
        {
            var normalizedTarget = NormalizeProcessName(processName);
            if (string.IsNullOrWhiteSpace(normalizedTarget))
                return false;

            return Process.GetProcessesByName(normalizedTarget).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeProcessName(string processName)
    {
        var normalized = processName.Trim();
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return normalized;
    }

    private MMDevice? GetMasterEndpoint()
    {
        _deviceEnumerator ??= new MMDeviceEnumerator();

        try
        {
            return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        }
        catch
        {
            // Try next role.
        }

        try
        {
            return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch
        {
            // Try next role.
        }

        try
        {
            return _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications);
        }
        catch
        {
            return null;
        }
    }

    private void EnsureDefaultDevice(bool forceRefresh = false)
    {
        _deviceEnumerator ??= new MMDeviceEnumerator();

        if (forceRefresh && _defaultDevice != null)
        {
            _defaultDevice.Dispose();
            _defaultDevice = null;
        }

        _defaultDevice ??= _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    public ChannelState GetChannelState(Channel channel)
    {
        var state = new ChannelState
        {
            ChannelId = channel.Id,
            Name = channel.Name,
            Target = channel.Target
        };

        if (channel.TargetType == "master")
        {
            state.Volume = GetMasterVolume() * 100f;
            state.IsMuted = GetMasterMute();
            state.IsActive = true;
            state.LedState = state.IsMuted ? LedState.Red : LedState.Green;
        }
        else
        {
            state.Volume = GetProcessVolume(channel.Target) * 100f;
            state.IsMuted = GetProcessMute(channel.Target);
            
            if (channel.LedMode == "session")
            {
                state.IsActive = HasActiveSessions(channel.Target);
            }
            else
            {
                state.IsActive = ProcessIsRunning(channel.Target);
            }

            if (!state.IsActive)
            {
                state.LedState = LedState.Off;
            }
            else
            {
                state.LedState = state.IsMuted ? LedState.Red : LedState.Green;
            }
        }

        state.Volume = SnapVolumeForDisplay(state.Volume);
        return state;
    }

    private static float SnapVolumeForDisplay(float volumePercent)
    {
        var clamped = Math.Clamp(volumePercent, 0f, 100f);
        if (clamped <= 2f) return 0f;
        if (clamped >= 99f) return 100f;
        return clamped;
    }

    public void Dispose()
    {
        lock (_lockObject)
        {
            _sessionCache.Clear();
            _defaultDevice?.Dispose();
            _deviceEnumerator?.Dispose();
        }
    }
}
