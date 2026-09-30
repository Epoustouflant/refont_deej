namespace DeejControl.Services;

/// <summary>
/// Pure jitter-filtering / rate-limiting state machine for potentiometer input.
///
/// Decides, for each raw ADC reading (0-1023, in the "physical" frame — before any per-channel
/// <c>Invert</c> is applied), whether to apply it immediately, drop it, or hold it for a
/// delayed flush. It owns no timer and no audio dependency: the caller (DeejOrchestrator) is
/// responsible for scheduling the delayed flush and for turning the returned raw value into a
/// volume percentage (applying Invert) and pushing it to the audio backend. That split is what
/// makes the jitter logic — historically the riskiest, least-tested part of this app — usable
/// from a unit test with no timers, threads, or fake audio service involved.
/// </summary>
public class PotSmoother
{
    public const int MinRaw = 0;
    public const int MaxRaw = 1023;

    /// <summary>Minimum raw delta (out of 1023) required to accept a reading away from the endpoints.</summary>
    public const int JitterThreshold = 5;

    /// <summary>Max rate at which a channel is allowed to apply a new value, and the delay a
    /// caller should use for the flush it schedules after a reading is held back.</summary>
    public const int UpdateRateMs = 50;

    /// <summary>How close to 0 / 1023 counts as "at the rail" (see <see cref="EntersEndpoint"/>).</summary>
    public const int EdgeThreshold = 10;

    private readonly object _lock = new();
    private readonly Dictionary<int, DateTime> _lastUpdateAt = new();
    private readonly Dictionary<int, int> _lastAppliedRaw = new();
    private readonly Dictionary<int, int> _latestRaw = new();

    /// <summary>
    /// Feed a new raw reading for a channel. Returns true if it should be applied right now
    /// (with <paramref name="rawToApply"/> set to the clamped raw value); false if it was held
    /// back and the caller should schedule a flush (<see cref="UpdateRateMs"/> out) instead.
    /// </summary>
    public bool OnReading(int channelId, int rawValue, DateTime now, out int rawToApply)
    {
        rawValue = Math.Clamp(rawValue, MinRaw, MaxRaw);
        rawToApply = rawValue;

        lock (_lock)
        {
            _latestRaw[channelId] = rawValue;

            bool applyNow;
            if (!_lastUpdateAt.TryGetValue(channelId, out var lastUpdate))
            {
                applyNow = true; // first reading for this channel: always apply
            }
            else
            {
                var elapsedMs = (now - lastUpdate).TotalMilliseconds;
                var lastApplied = _lastAppliedRaw.TryGetValue(channelId, out var v) ? v : rawValue;
                var diff = Math.Abs(rawValue - lastApplied);
                applyNow = EntersEndpoint(rawValue, lastApplied)
                        || (elapsedMs >= UpdateRateMs && diff >= JitterThreshold);
            }

            if (applyNow) MarkApplied(channelId, rawValue, now);
            return applyNow;
        }
    }

    /// <summary>
    /// Called when a flush scheduled after a held-back reading fires. Returns the raw value to
    /// apply, or null if it should be skipped — e.g. a newer reading already applied on its own,
    /// or the latest value never crossed the jitter threshold.
    /// </summary>
    public int? Flush(int channelId, DateTime now)
    {
        lock (_lock)
        {
            if (!_latestRaw.TryGetValue(channelId, out var latestRaw))
                return null;

            var lastApplied = _lastAppliedRaw.TryGetValue(channelId, out var v) ? v : latestRaw;
            var diff = Math.Abs(latestRaw - lastApplied);

            if (diff < JitterThreshold && !EntersEndpoint(latestRaw, lastApplied))
                return null;

            MarkApplied(channelId, latestRaw, now);
            return latestRaw;
        }
    }

    /// <summary>Drops all tracked state for a channel (e.g. it was removed or reconfigured).</summary>
    public void Forget(int channelId)
    {
        lock (_lock)
        {
            _lastUpdateAt.Remove(channelId);
            _lastAppliedRaw.Remove(channelId);
            _latestRaw.Remove(channelId);
        }
    }

    private void MarkApplied(int channelId, int raw, DateTime now)
    {
        _lastUpdateAt[channelId] = now;
        _lastAppliedRaw[channelId] = raw;
    }

    private static bool IsNearMin(int rawValue) => rawValue <= MinRaw + EdgeThreshold;
    private static bool IsNearMax(int rawValue) => rawValue >= MaxRaw - EdgeThreshold;

    public static bool IsNearEndpoint(int rawValue) => IsNearMin(rawValue) || IsNearMax(rawValue);

    /// <summary>
    /// True when a reading *arrives* at a rail the last applied value wasn't already on.
    ///
    /// Endpoint readings bypass the jitter/rate filter so a pot pushed against its stop lands on
    /// an exact 0% / 100% instead of sticking a few percent short — but only on the way in.
    /// Once the applied value already sits on that rail the bypass is dropped and normal
    /// filtering resumes: a pot resting against a stop still emits ±2-3 LSB of ADC noise, which
    /// is below <see cref="JitterThreshold"/> yet enough for the firmware to keep sending
    /// frames, so an unconditional bypass re-applied the same 0% forever — hammering the audio
    /// backend and making the OSD blink on and off at the rail.
    /// </summary>
    private static bool EntersEndpoint(int rawValue, int lastApplied)
        => (IsNearMin(rawValue) && !IsNearMin(lastApplied))
        || (IsNearMax(rawValue) && !IsNearMax(lastApplied));

    /// <summary>Maps a physical raw reading (0-1023) to a 0-1 volume, honoring a channel's Invert flag.</summary>
    public static float ToVolumePercent(int physicalRaw, bool invert)
    {
        var raw = invert ? MaxRaw - physicalRaw : physicalRaw;
        return Math.Clamp(raw / (float)MaxRaw, 0f, 1f);
    }
}
