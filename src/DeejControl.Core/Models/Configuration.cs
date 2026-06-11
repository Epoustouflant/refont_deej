namespace DeejControl.Models;

public class DeejConfig
{
    // Serial port: "COM4" on Windows, "/dev/ttyACM0" or "/dev/ttyUSB0" on Linux.
    public string ComPort { get; set; } = "";
    public int BaudRate { get; set; } = 9600;
    public OsdConfig Osd { get; set; } = new();
    public List<Channel> Channels { get; set; } = new();
}

public class OsdConfig
{
    public bool Enabled { get; set; } = true;
    public int TimeoutMs { get; set; } = 1000;
}

public class Channel
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string TargetType { get; set; } = "process"; // "process" or "master"
    public string Target { get; set; } = ""; // process name or empty for master
    public string Input { get; set; } = "encoder"; // "encoder" or "pot"
    public bool Invert { get; set; } = false; // invert input direction (useful for potentiometers)
    public int Step { get; set; } = 2; // for encoders
    public string LedMode { get; set; } = "session"; // "session" or "process"
}

public enum LedState
{
    Off = 0,
    Green = 1,
    Red = 2
}

public enum InputType
{
    Potentiometer,
    Encoder
}

public enum TargetType
{
    Process,
    Master
}
