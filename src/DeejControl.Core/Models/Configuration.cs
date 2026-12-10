namespace DeejControl.Models;

public class DeejConfig
{
    // Serial port: "COM4" on Windows, "/dev/ttyACM0" or "/dev/ttyUSB0" on Linux.
    public string ComPort { get; set; } = "";
    public int BaudRate { get; set; } = 9600;
    public OsdConfig Osd { get; set; } = new();
    public List<Channel> Channels { get; set; } = new();
    /// <summary>Launch the app in the tray when the user logs in (Windows logon task, Linux XDG
    /// autostart; see AutostartService). On by default, also for a config.json written before
    /// this setting existed.</summary>
    public bool StartWithSystem { get; set; } = true;

    /// <summary>Deep copy so a caller can hand out a config without the risk of it being
    /// mutated behind <see cref="Services.ConfigService"/>'s back (see ConfigService.UpdateConfig).</summary>
    public DeejConfig Clone() => new()
    {
        ComPort = ComPort,
        BaudRate = BaudRate,
        Osd = Osd.Clone(),
        Channels = Channels.Select(c => c.Clone()).ToList(),
        StartWithSystem = StartWithSystem,
    };
}

public class OsdConfig
{
    public bool Enabled { get; set; } = true;
    public int TimeoutMs { get; set; } = 1000;

    public OsdConfig Clone() => new() { Enabled = Enabled, TimeoutMs = TimeoutMs };
}

public class Channel
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string TargetType { get; set; } = "process"; // "process", "master" or "others"
    public string Target { get; set; } = ""; // process name, empty for master/others
    public string Input { get; set; } = "encoder"; // "encoder" or "pot"
    public bool Invert { get; set; } = false; // invert input direction (useful for potentiometers)
    public int Step { get; set; } = 2; // for encoders
    public string LedMode { get; set; } = "session"; // "session" or "process"

    public Channel Clone() => new()
    {
        Id = Id,
        Name = Name,
        TargetType = TargetType,
        Target = Target,
        Input = Input,
        Invert = Invert,
        Step = Step,
        LedMode = LedMode,
    };
}

public enum LedState
{
    Off = 0,
    Green = 1,
    Red = 2
}

/// <summary>Allowed values for <see cref="Channel.Input"/>, centralized so validation and
/// the UI agree on what's legal instead of every call site re-typing string literals.</summary>
public static class ChannelInput
{
    public const string Pot = "pot";
    public const string Encoder = "encoder";

    public static readonly IReadOnlyList<string> All = new[] { Pot, Encoder };
    public static bool IsValid(string? value) => All.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Allowed values for <see cref="Channel.TargetType"/>.</summary>
public static class ChannelTargetType
{
    public const string Master = "master";
    public const string Process = "process";
    /// <summary>Every app that no <see cref="Process"/> channel targets (deej's "deej.unmapped").</summary>
    public const string Others = "others";

    /// <summary>What the UI/OSD shows as the target of an <see cref="Others"/> channel.</summary>
    public const string OthersDisplayName = "Autres applis";

    public static readonly IReadOnlyList<string> All = new[] { Master, Process, Others };
    public static bool IsValid(string? value) => All.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Allowed values for <see cref="Channel.LedMode"/>.</summary>
public static class ChannelLedMode
{
    public const string Session = "session";
    public const string Process = "process";

    public static readonly IReadOnlyList<string> All = new[] { Session, Process };
    public static bool IsValid(string? value) => All.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
}
