using System.IO.Pipes;

namespace DeejControl.Services;

/// <summary>
/// Keeps a single running instance per user. A second launch (e.g. from the app menu while the
/// autostarted instance sits in the tray) just asks the first one to show its window, then
/// exits — two instances would otherwise fight over the serial port.
/// Named pipes are cross-platform in .NET (a Unix domain socket under the hood on Linux).
/// </summary>
public static class SingleInstance
{
    private static readonly string PipeName = $"DeejControl-{Environment.UserName}";

    /// <summary>True if another instance is running; it is asked to show its window unless
    /// <paramref name="showWindow"/> is false (a login autostart finding the app already
    /// running, e.g. started by an older scheduled task, must not pop the window open).</summary>
    public static bool TryActivateExisting(bool showWindow = true)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            // Timeout 0 = a single attempt: this runs on every startup, so no instance running
            // (the normal case) must not cost a retry loop.
            client.Connect(0);
            client.WriteByte(showWindow ? (byte)1 : (byte)0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Listens in the background for activation requests from later launches.</summary>
    public static void Listen(Action onActivate)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                    if (server.ReadByte() == 1)
                        onActivate();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[SingleInstance] listener error: {ex.Message}");
                    await Task.Delay(1000).ConfigureAwait(false);
                }
            }
        });
    }
}
