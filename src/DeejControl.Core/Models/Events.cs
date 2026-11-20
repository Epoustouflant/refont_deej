namespace DeejControl.Models;

public class SerialMessage
{
    public string Type { get; set; } = "";
    public int ChannelId { get; set; }
    public int Value { get; set; }
}

public class PotentiometerEvent : SerialMessage
{
    public PotentiometerEvent(int channelId, int value)
    {
        Type = "P";
        ChannelId = channelId;
        Value = value;
    }
}

public class EncoderEvent : SerialMessage
{
    public int Delta => Value;

    public EncoderEvent(int channelId, int delta)
    {
        Type = "E";
        ChannelId = channelId;
        Value = delta;
    }
}

public class ClickEvent : SerialMessage
{
    public ClickEvent(int channelId)
    {
        Type = "C";
        ChannelId = channelId;
        Value = 0;
    }
}

public class ChannelState
{
    public int ChannelId { get; set; }
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Input { get; set; } = "pot"; // "pot" | "encoder"
    public float Volume { get; set; }
    public bool IsMuted { get; set; }
    public bool IsActive { get; set; }
    /// <summary>True when there is something to set the volume on: always for master, else at
    /// least one audio session/stream of the target exists (playing or not). Unlike
    /// <see cref="IsActive"/>, it doesn't depend on the channel's LED mode.</summary>
    public bool HasSession { get; set; }
    public LedState LedState { get; set; }
}
