using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class AudioStateHelperTests
{
    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(1f, 1f)]        // low volumes are shown as-is, never snapped to 0
    [InlineData(2f, 2f)]        // one encoder tick at step 2 (the reported bug: was shown 0%)
    [InlineData(2.0000002f, 2f)] // float noise from scalar*100
    [InlineData(1.4f, 1f)]
    [InlineData(1.5f, 2f)]      // midpoint rounds away from zero
    [InlineData(50f, 50f)]
    [InlineData(99f, 99f)]
    [InlineData(99.6f, 100f)]
    [InlineData(-10f, 0f)]      // out of range, clamped first
    [InlineData(150f, 100f)]    // out of range, clamped first
    public void RoundVolumeForDisplay_RoundsToWholePercentAndClamps(float input, float expected)
    {
        Assert.Equal(expected, AudioStateHelper.RoundVolumeForDisplay(input), precision: 3);
    }

    [Theory]
    [InlineData(false, false, LedState.Off)]
    [InlineData(false, true, LedState.Off)]   // inactive wins even if "muted" is somehow also true
    [InlineData(true, true, LedState.Red)]
    [InlineData(true, false, LedState.Green)]
    public void ComputeLedState_FollowsActiveThenMutedRule(bool isActive, bool isMuted, LedState expected)
    {
        Assert.Equal(expected, AudioStateHelper.ComputeLedState(isActive, isMuted));
    }

    [Theory]
    [InlineData("chrome.exe", "chrome")]
    [InlineData("chrome.EXE", "chrome")]   // case-insensitive extension strip
    [InlineData("chrome", "chrome")]
    [InlineData("  discord.exe  ", "discord")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void NormalizeProcessName_TrimsAndDropsExeExtension(string? input, string expected)
    {
        Assert.Equal(expected, AudioStateHelper.NormalizeProcessName(input!));
    }

    [Fact]
    public void MappedProcessNames_KeepsOnlyNormalizedProcessTargets()
    {
        var channels = new List<Channel>
        {
            new() { Id = 1, TargetType = ChannelTargetType.Master, Target = "" },
            new() { Id = 2, TargetType = ChannelTargetType.Process, Target = "brave" },
            new() { Id = 3, TargetType = ChannelTargetType.Process, Target = " Discord.exe " },
            new() { Id = 4, TargetType = ChannelTargetType.Others, Target = "ignored" },
        };

        var mapped = AudioStateHelper.MappedProcessNames(channels);

        Assert.Equal(2, mapped.Count);
        Assert.Contains("brave", mapped);
        Assert.Contains("discord", mapped); // case-insensitive, .exe stripped
        Assert.DoesNotContain("ignored", mapped);
    }

    [Fact]
    public void DisplayTarget_UsesFriendlyLabelForOthers()
    {
        Assert.Equal(ChannelTargetType.OthersDisplayName,
            AudioStateHelper.DisplayTarget(new Channel { TargetType = ChannelTargetType.Others }));
        Assert.Equal("brave",
            AudioStateHelper.DisplayTarget(new Channel { TargetType = ChannelTargetType.Process, Target = "brave" }));
    }
}
