namespace DeejControl.Services;

/// <summary>
/// Picks the right audio backend at runtime. On the Windows build the NAudio
/// implementation is compiled in and selected; everywhere else we use PulseAudio/PipeWire.
/// </summary>
public static class AudioServiceFactory
{
    public static IAudioService Create()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
            return new WindowsAudioService();
#endif
        return new PulseAudioService();
    }

    public static string BackendName()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
            return "Windows Core Audio (NAudio)";
#endif
        return "PulseAudio / PipeWire (pactl)";
    }
}
