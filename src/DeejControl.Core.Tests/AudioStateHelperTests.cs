using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class AudioStateHelperTests
{
    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(1.5f, 0f)]
    [InlineData(2f, 0f)]      // boundary: snaps to 0
    [InlineData(2.1f, 2.1f)]  // just above the snap zone: passed through
    [InlineData(50f, 50f)]
    [InlineData(98.9f, 98.9f)]
    [InlineData(99f, 100f)]   // boundary: snaps to 100
    [InlineData(100f, 100f)]
    [InlineData(-10f, 0f)]    // out of range, clamped first
    [InlineData(150f, 100f)]  // out of range, clamped first
    public void SnapVolumeForDisplay_SnapsNearEndpointsAndClamps(float input, float expected)
    {
        Assert.Equal(expected, AudioStateHelper.SnapVolumeForDisplay(input), precision: 3);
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
}
