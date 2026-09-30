using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class PotSmootherTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FirstReadingForAChannel_AlwaysAppliesImmediately()
    {
        var smoother = new PotSmoother();

        var applied = smoother.OnReading(channelId: 1, rawValue: 512, T0, out var raw);

        Assert.True(applied);
        Assert.Equal(512, raw);
    }

    [Fact]
    public void SmallJitterWithinRateWindow_IsHeldBackNotApplied()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 500, T0, out _);

        // A tiny wiggle, well under the endpoint zone, arriving right after the first reading.
        var applied = smoother.OnReading(1, 502, T0.AddMilliseconds(5), out _);

        Assert.False(applied);
    }

    [Fact]
    public void LargeChange_IsStillRateLimited_EvenThoughDiffIsAboveThreshold()
    {
        // The 50ms rate cap applies regardless of how big the jump is — only proximity to an
        // endpoint bypasses it. This protects against a single fast sweep spamming the audio
        // backend at more than ~20 applies/sec per channel.
        var smoother = new PotSmoother();
        smoother.OnReading(1, 200, T0, out _);

        var applied = smoother.OnReading(1, 800, T0.AddMilliseconds(10), out _);

        Assert.False(applied);
    }

    [Fact]
    public void ChangeAboveThreshold_AfterRateWindowElapsed_AppliesImmediately()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 200, T0, out _);

        var applied = smoother.OnReading(1, 260, T0.AddMilliseconds(60), out var raw);

        Assert.True(applied);
        Assert.Equal(260, raw);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(1023)]
    [InlineData(1015)]
    public void ReadingArrivingAtEitherRail_AppliesImmediately_IgnoringRateLimit(int rawValue)
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 512, T0, out _);

        var applied = smoother.OnReading(1, rawValue, T0.AddMilliseconds(1), out var raw);

        Assert.True(applied);
        Assert.Equal(rawValue, raw);
    }

    [Fact]
    public void NoiseAtARailAlreadyApplied_IsFilteredInsteadOfReappliedForever()
    {
        // Regression (OSD blinking at 0%): the endpoint bypass used to be unconditional, so the
        // few LSB of ADC noise a pot emits while resting against its stop re-applied 0% on every
        // frame the firmware sent — hammering the audio backend and re-showing the OSD in bursts.
        var smoother = new PotSmoother();
        smoother.OnReading(1, 400, T0, out _);                                 // mid-travel
        Assert.True(smoother.OnReading(1, 3, T0.AddMilliseconds(60), out _));  // arrives at the rail

        // Now resting on that rail, jittering by a couple of LSB, well past the rate window.
        Assert.False(smoother.OnReading(1, 0, T0.AddMilliseconds(120), out _));
        Assert.False(smoother.OnReading(1, 2, T0.AddMilliseconds(180), out _));
        Assert.False(smoother.OnReading(1, 1, T0.AddMilliseconds(240), out _));
    }

    [Fact]
    public void Flush_WhileRestingOnARailAlreadyApplied_ReturnsNull()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 400, T0, out _);
        smoother.OnReading(1, 3, T0.AddMilliseconds(60), out _); // applied: arrives at the rail
        smoother.OnReading(1, 0, T0.AddMilliseconds(70), out _); // held back: noise on that rail

        Assert.Null(smoother.Flush(1, T0.AddMilliseconds(120)));
    }

    [Fact]
    public void ReadingArrivingAtTheOppositeRail_AppliesImmediately()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 400, T0, out _);
        smoother.OnReading(1, 2, T0.AddMilliseconds(60), out _); // bottom rail

        // A full sweep to the other stop must land on 100% straight away, rate window or not.
        Assert.True(smoother.OnReading(1, 1021, T0.AddMilliseconds(65), out var raw));
        Assert.Equal(1021, raw);
    }

    [Fact]
    public void ReadingOutOfRange_IsClampedTo0To1023()
    {
        var smoother = new PotSmoother();

        smoother.OnReading(1, 2000, T0, out var rawHigh);
        smoother.OnReading(2, -50, T0, out var rawLow);

        Assert.Equal(1023, rawHigh);
        Assert.Equal(0, rawLow);
    }

    [Fact]
    public void Flush_AfterHeldBackReading_AppliesLatestValue_IfStillAboveJitterThreshold()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 500, T0, out _);
        smoother.OnReading(1, 508, T0.AddMilliseconds(5), out _); // held back (rate limited)

        var flushed = smoother.Flush(1, T0.AddMilliseconds(55));

        Assert.Equal(508, flushed);
    }

    [Fact]
    public void Flush_WhenLatestNeverCrossedJitterThreshold_ReturnsNull()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 500, T0, out _);
        smoother.OnReading(1, 502, T0.AddMilliseconds(5), out _); // 2 < JitterThreshold(5)

        var flushed = smoother.Flush(1, T0.AddMilliseconds(55));

        Assert.Null(flushed);
    }

    [Fact]
    public void Flush_ForUnknownChannel_ReturnsNull()
    {
        var smoother = new PotSmoother();

        Assert.Null(smoother.Flush(99, T0));
    }

    [Fact]
    public void Forget_ResetsChannelState_SoNextReadingAppliesImmediatelyAgain()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 500, T0, out _);
        smoother.OnReading(1, 502, T0.AddMilliseconds(5), out _); // held back

        smoother.Forget(1);

        var applied = smoother.OnReading(1, 503, T0.AddMilliseconds(6), out _);
        Assert.True(applied);
        Assert.Null(smoother.Flush(1, T0.AddMilliseconds(100))); // nothing pending after Forget+apply
    }

    [Fact]
    public void Channels_AreTrackedIndependently()
    {
        var smoother = new PotSmoother();
        smoother.OnReading(1, 500, T0, out _);

        // A fresh channel's first reading applies immediately even though channel 1 is "warm".
        var applied = smoother.OnReading(2, 10, T0.AddMilliseconds(1), out _);

        Assert.True(applied);
    }

    [Theory]
    [InlineData(0, false, 0f)]
    [InlineData(1023, false, 1f)]
    [InlineData(0, true, 1f)]
    [InlineData(1023, true, 0f)]
    [InlineData(512, false, 512 / 1023f)]
    public void ToVolumePercent_MapsRawToPercent_HonoringInvert(int raw, bool invert, float expected)
    {
        var actual = PotSmoother.ToVolumePercent(raw, invert);

        Assert.Equal(expected, actual, precision: 4);
    }
}
