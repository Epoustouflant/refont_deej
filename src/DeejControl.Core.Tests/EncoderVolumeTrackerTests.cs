using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class EncoderVolumeTrackerTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TryGetCached_WithNothingRecorded_ReturnsNull()
    {
        var tracker = new EncoderVolumeTracker();

        Assert.Null(tracker.TryGetCached(1, T0));
    }

    [Fact]
    public void TryGetCached_WithinCacheWindow_ReturnsRecordedVolume()
    {
        var tracker = new EncoderVolumeTracker();
        tracker.Record(1, 0.42f, T0);

        var cached = tracker.TryGetCached(1, T0.AddMilliseconds(EncoderVolumeTracker.CacheMs));

        Assert.Equal(0.42f, cached);
    }

    [Fact]
    public void TryGetCached_AfterCacheWindowExpires_ReturnsNull()
    {
        var tracker = new EncoderVolumeTracker();
        tracker.Record(1, 0.42f, T0);

        var cached = tracker.TryGetCached(1, T0.AddMilliseconds(EncoderVolumeTracker.CacheMs + 1));

        Assert.Null(cached);
    }

    [Fact]
    public void Forget_ClearsCache_ForcingNextReadToComeFromAudioBackend()
    {
        var tracker = new EncoderVolumeTracker();
        tracker.Record(1, 0.5f, T0);

        tracker.Forget(1);

        Assert.Null(tracker.TryGetCached(1, T0));
    }

    [Fact]
    public void Channels_AreCachedIndependently()
    {
        var tracker = new EncoderVolumeTracker();
        tracker.Record(1, 0.2f, T0);

        Assert.Null(tracker.TryGetCached(2, T0));
        Assert.Equal(0.2f, tracker.TryGetCached(1, T0));
    }

    [Theory]
    [InlineData(0.5f, 1, 2, 0.52f)]     // +1 tick, 2% step
    [InlineData(0.5f, -1, 2, 0.48f)]    // -1 tick, 2% step
    [InlineData(0.5f, 3, 10, 0.8f)]     // several ticks accumulated between events
    public void ComputeNewVolume_AppliesDeltaTimesStepPercent(float current, int delta, int step, float expected)
    {
        var actual = EncoderVolumeTracker.ComputeNewVolume(current, delta, step);

        Assert.Equal(expected, actual, precision: 4);
    }

    [Fact]
    public void ComputeNewVolume_ClampsToZeroAtTheBottom()
    {
        var actual = EncoderVolumeTracker.ComputeNewVolume(0.01f, -5, 2);

        Assert.Equal(0f, actual);
    }

    [Fact]
    public void ComputeNewVolume_ClampsToOneAtTheTop()
    {
        var actual = EncoderVolumeTracker.ComputeNewVolume(0.99f, 5, 2);

        Assert.Equal(1f, actual);
    }
}
