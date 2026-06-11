namespace DeejControl.Models;

public class LogEntry
{
    public string Timestamp { get; init; } = "";
    public string Direction { get; init; } = "sys"; // "rx" | "tx" | "sys"
    public string Data { get; init; } = "";
}
