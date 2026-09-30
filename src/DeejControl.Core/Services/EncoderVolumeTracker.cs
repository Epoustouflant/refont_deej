namespace DeejControl.Services;

/// <summary>
/// Pure per-channel volume cache for rotary encoders. An encoder only ever sends a relative
/// delta, so applying a tick means "read the current volume, then add step% * delta" — but
/// reading it straight back from the audio backend right after a change is unreliable on some
/// backends within the same tick (the OS hasn't necessarily settled yet), so recent applies are
/// cached for a short window and used as the base for the next tick instead of a fresh read.
///
/// This class only holds that cache and does the arithmetic; it never touches the audio
/// backend, which is what makes it unit-testable without a fake <c>IAudioService</c>.
/// Callers (only <see cref="DeejOrchestrator"/> today) drive it from the single-threaded serial
/// read loop, so it does not lock internally — same assumption the original inline code made.
/// </summary>
public class EncoderVolumeTracker
{
    /// <summary>How long a just-applied volume is trusted as the base for the next tick
    /// instead of re-reading the audio backend.</summary>
    public const int CacheMs = 250;

    private readonly Dictionary<int, (float Volume, DateTime At)> _cache = new();

    /// <summary>Returns the cached volume for a channel if it's still within <see cref="CacheMs"/>, else null.</summary>
    public float? TryGetCached(int channelId, DateTime now)
    {
        if (_cache.TryGetValue(channelId, out var entry) && (now - entry.At).TotalMilliseconds <= CacheMs)
            return entry.Volume;
        return null;
    }

    /// <summary>Records the volume just applied for a channel, to serve as the base for the next tick.</summary>
    public void Record(int channelId, float appliedVolume, DateTime now)
        => _cache[channelId] = (appliedVolume, now);

    /// <summary>Drops cached state for a channel (e.g. it was removed or reconfigured).</summary>
    public void Forget(int channelId) => _cache.Remove(channelId);

    /// <summary>Applies one encoder tick to a base volume: <c>base + delta * stepPercent / 100</c>, clamped to 0-1.</summary>
    public static float ComputeNewVolume(float currentVolume, int delta, int stepPercent)
        => Math.Clamp(currentVolume + delta * stepPercent / 100f, 0f, 1f);
}
