using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// Platform-agnostic audio control contract. Implemented by a Windows backend
/// (NAudio / Core Audio) and a Linux backend (PulseAudio / PipeWire via pactl).
/// The orchestrator only ever talks to this interface.
/// </summary>
public interface IAudioService : IDisposable
{
    void Initialize();

    float GetMasterVolume();
    void SetMasterVolume(float volume);
    bool GetMasterMute();
    void SetMasterMute(bool mute);
    void ToggleMasterMute();

    float GetProcessVolume(string processName);
    void SetProcessVolume(string processName, float volume);
    bool GetProcessMute(string processName);
    void SetProcessMute(string processName, bool mute);
    void ToggleProcessMute(string processName);

    /// <summary>
    /// Processes claimed by "process" channels (normalized, see
    /// <see cref="AudioStateHelper.MappedProcessNames"/>). Everything else is what the
    /// "others" methods below act on. Pushed by the orchestrator on every config change.
    /// </summary>
    void SetMappedProcesses(IReadOnlySet<string> processNames);

    float GetOthersVolume();
    void SetOthersVolume(float volume);
    void ToggleOthersMute();

    /// <summary>Names of processes that currently own an audio session/stream.</summary>
    List<string> GetRunningAudioProcesses();

    /// <summary>Full state of a channel (volume %, mute, active, LED color).</summary>
    ChannelState GetChannelState(Channel channel);
}
