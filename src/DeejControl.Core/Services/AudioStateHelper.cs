using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// Shared rules used by every audio backend so Windows and Linux compute the
/// same display volume and LED color from the same raw inputs.
/// </summary>
public static class AudioStateHelper
{
    /// <summary>
    /// Snap near-endpoint volumes so the UI shows a clean 0% / 100%.
    /// Input and output are in percent (0-100).
    /// </summary>
    public static float SnapVolumeForDisplay(float volumePercent)
    {
        var clamped = Math.Clamp(volumePercent, 0f, 100f);
        if (clamped <= 2f) return 0f;
        if (clamped >= 99f) return 100f;
        return clamped;
    }

    /// <summary>
    /// LED color rule: Off when the target is inactive, Red when muted, Green otherwise.
    /// </summary>
    public static LedState ComputeLedState(bool isActive, bool isMuted)
    {
        if (!isActive) return LedState.Off;
        return isMuted ? LedState.Red : LedState.Green;
    }

    /// <summary>
    /// Normalize a configured process target the same way on every platform:
    /// trim, drop a trailing ".exe" (Windows-style targets stay portable).
    /// </summary>
    public static string NormalizeProcessName(string processName)
    {
        var normalized = (processName ?? string.Empty).Trim();
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            normalized = normalized[..^4];
        return normalized;
    }

    /// <summary>
    /// Normalized targets of every "process" channel — i.e. the apps an "others" channel
    /// must leave alone. Master/others channels don't claim any app.
    /// </summary>
    public static IReadOnlySet<string> MappedProcessNames(IEnumerable<Channel> channels)
        => channels
            .Where(c => c.TargetType == ChannelTargetType.Process)
            .Select(c => NormalizeProcessName(c.Target))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Target label shown by the UI/OSD (empty for master, which the views label themselves).</summary>
    public static string DisplayTarget(Channel channel)
        => channel.TargetType == ChannelTargetType.Others ? ChannelTargetType.OthersDisplayName : channel.Target;
}
