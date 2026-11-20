using System.IO.Ports;
using System.Text;
using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// Owns the serial link to the Arduino. Runs a single background loop that opens the port,
/// pumps incoming lines, and — if the link drops (device unplugged, cable hiccup, port busy) —
/// keeps retrying on its own every <see cref="ReconnectDelayMs"/> until <see cref="StopAsync"/>
/// is called. Callers only ever see connect/disconnect through <see cref="ConnectionChanged"/>;
/// they don't need to poll or manually retry.
/// </summary>
public class SerialService : IDisposable
{
    public const int ReconnectDelayMs = 3000;
    // Upper bound on the wait for the firmware to prove it's alive (first valid frame) before
    // the link is declared ready anyway — e.g. a board that didn't reset and has nothing to send.
    private const int PostOpenSettleMs = 2000;
    private const int ResetPulseMs = 50;
    private const int PollIdleDelayMs = 15;

    private SerialPort? _serialPort;
    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private volatile bool _autoReconnect;
    // True once the firmware is running (first valid frame, or PostOpenSettleMs elapsed). Until
    // then the board may still be in its bootloader, so nothing is written to it.
    private volatile bool _linkReady;
    private DateTime _openedAt;
    private string _portName = "";
    private int _baudRate;
    private readonly StringBuilder _receiveBuffer = new();
    private readonly object _writeLock = new();

    public event Action<PotentiometerEvent>? PotentiometerChanged;
    public event Action<EncoderEvent>? EncoderChanged;
    public event Action<ClickEvent>? ButtonClicked;
    public event Action<bool>? ConnectionChanged;
    public event Action<string>? RawLineReceived;
    public event Action<string>? RawLineSent;
    public event Action<string>? RawDataReceived;

    /// <summary>Human-readable connection status, for the app's status bar (distinct from the
    /// raw serial traffic reported through <see cref="RawLineSent"/>/<see cref="RawLineReceived"/>).</summary>
    public event Action<string>? StatusChanged;

    public bool IsConnected => _linkReady && _serialPort?.IsOpen == true;

    /// <summary>
    /// (Re)starts the connection loop for the given port/baud. Returns once the loop has been
    /// launched — it does not wait for the port to actually open, since opening may need to
    /// retry indefinitely (e.g. the device isn't plugged in yet). Connect/disconnect are
    /// reported through <see cref="ConnectionChanged"/> as they happen.
    /// </summary>
    public async Task StartAsync(string portName, int baudRate)
    {
        // Tear down any previous loop first so we never have two loops racing on _serialPort.
        await StopAsync().ConfigureAwait(false);

        _portName = portName;
        _baudRate = baudRate;
        _autoReconnect = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _runTask = Task.Run(() => RunLoopAsync(portName, baudRate, ct), CancellationToken.None);
    }

    /// <summary>Stops the connection loop and closes the port. Does not attempt to reconnect
    /// again until <see cref="StartAsync"/> is called.</summary>
    public async Task StopAsync()
    {
        _autoReconnect = false;
        _cts?.Cancel();

        if (_runTask != null)
        {
            try { await _runTask.ConfigureAwait(false); }
            catch { /* the run loop reports failures via events; never let Stop throw */ }
            _runTask = null;
        }

        _cts?.Dispose();
        _cts = null;
    }

    private async Task RunLoopAsync(string portName, int baudRate, CancellationToken ct)
    {
        try
        {
            while (_autoReconnect && !ct.IsCancellationRequested)
            {
                if (!await TryOpenAsync(portName, baudRate, ct).ConfigureAwait(false))
                {
                    if (!await DelayOrStop(ReconnectDelayMs, ct).ConfigureAwait(false)) break;
                    continue;
                }

                // Pump until the link breaks or we're asked to stop; either way we fall back
                // to the top of the loop, which will try to reopen the port.
                await PumpAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            ClosePort(reportDisconnect: true);
        }
    }

    /// <summary>Delays, returning false if cancellation fired during the wait (caller should stop).</summary>
    private static async Task<bool> DelayOrStop(int ms, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { return false; }
    }

    private async Task<bool> TryOpenAsync(string portName, int baudRate, CancellationToken ct)
    {
        try
        {
            var port = new SerialPort(portName, baudRate)
            {
                NewLine = "\n",
                ReadTimeout = 100,
                Handshake = Handshake.None,
                DtrEnable = false, // DTR/RTS reboot the Arduino on open — never enable these.
                RtsEnable = false
            };

            var openConfigLog =
                $"SYS OPEN cfg port={portName} baud={baudRate} handshake={port.Handshake} dtr={port.DtrEnable} rts={port.RtsEnable}";
            RawLineSent?.Invoke(openConfigLog);

            port.Open();
            _serialPort = port;
            _linkReady = false;
            RawLineSent?.Invoke("SYS OPEN success");

            // Linux raises DTR in open() and DtrEnable=false drops it again right after: with a
            // CH340 that glitch resets the board only *some* of the time. Pulse DTR on purpose so
            // it's deterministic — the firmware only reports pots when they move, so the reset's
            // boot-time burst is the only way to learn every slider's position at connect time.
            // (Windows doesn't touch DTR on open, so there's no glitch to tame there.)
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    port.DtrEnable = true;
                    if (!await DelayOrStop(ResetPulseMs, ct).ConfigureAwait(false))
                        return false;
                    port.DtrEnable = false;
                    port.DiscardInBuffer();
                    RawLineSent?.Invoke("SYS RESET pulse (DTR)");
                }
                catch (IOException ex)
                {
                    // No modem lines on this port (pty, some USB-CDC stacks): skip the reset
                    // rather than failing the whole connection.
                    RawLineSent?.Invoke($"SYS RESET pulse unsupported: {ex.Message}");
                }
            }

            // No fixed settle delay: reading starts right away (bootloader noise just fails to
            // parse) and the link is declared ready on the first valid frame — see MarkLinkReady.
            _openedAt = DateTime.UtcNow;
            StatusChanged?.Invoke($"{portName} ouvert, en attente de la carte…");
            return true;
        }
        catch (Exception ex)
        {
            RawLineSent?.Invoke($"SYS OPEN error: {ex.Message}");
            StatusChanged?.Invoke($"En attente de {portName} ({ex.Message}) — nouvel essai…");
            _serialPort?.Dispose();
            _serialPort = null;
            return false;
        }
    }

    private async Task PumpAsync(CancellationToken ct)
    {
        while (_autoReconnect && !ct.IsCancellationRequested)
        {
            var port = _serialPort;
            if (port == null || !port.IsOpen)
                return; // fell out from under us; let the outer loop reopen it

            if (!_linkReady && (DateTime.UtcNow - _openedAt).TotalMilliseconds >= PostOpenSettleMs)
                MarkLinkReady();

            try
            {
                var chunk = port.ReadExisting();
                if (!string.IsNullOrEmpty(chunk))
                {
                    RawDataReceived?.Invoke(chunk);
                    AppendAndProcess(chunk);
                    continue; // check for more immediately, don't wait
                }
            }
            catch (TimeoutException)
            {
                // Normal — ReadExisting doesn't block, but keep the same tolerant handling.
            }
            catch (Exception ex)
            {
                RawLineSent?.Invoke($"SYS READ error: {ex.Message}");
                StatusChanged?.Invoke("Connexion perdue — nouvel essai…");
                ClosePort(reportDisconnect: true);
                return;
            }

            if (!await DelayOrStop(PollIdleDelayMs, ct).ConfigureAwait(false))
                return;
        }
    }

    private void MarkLinkReady()
    {
        if (_linkReady) return;
        _linkReady = true;
        ConnectionChanged?.Invoke(true);
        StatusChanged?.Invoke($"Connecté sur {_portName}");
    }

    private void ClosePort(bool reportDisconnect)
    {
        var port = _serialPort;
        _serialPort = null;
        _linkReady = false;
        if (port == null) return;

        var wasOpen = port.IsOpen;
        try { if (wasOpen) port.Close(); } catch { /* already gone */ }
        port.Dispose();

        if (wasOpen)
        {
            RawLineSent?.Invoke("SYS CLOSE success");
            if (reportDisconnect)
            {
                ConnectionChanged?.Invoke(false);
                StatusChanged?.Invoke("Déconnecté");
            }
        }
    }

    public void SendLine(string line)
    {
        if (!IsConnected) return;
        try
        {
            lock (_writeLock) _serialPort?.WriteLine(line);
            RawLineSent?.Invoke(line);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error sending line: {ex.Message}");
        }
    }

    public void SendLedState(int channelId, LedState state)
    {
        if (!IsConnected) return;

        try
        {
            var message = $"L;{channelId};{(int)state}";
            lock (_writeLock) _serialPort?.WriteLine(message);
            RawLineSent?.Invoke(message);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error sending LED state: {ex.Message}");
        }
    }

    private void AppendAndProcess(string chunk)
    {
        _receiveBuffer.Append(chunk);

        while (true)
        {
            var newlineIndex = -1;
            for (var i = 0; i < _receiveBuffer.Length; i++)
            {
                if (_receiveBuffer[i] == '\n')
                {
                    newlineIndex = i;
                    break;
                }
            }

            if (newlineIndex < 0)
                break;

            var line = _receiveBuffer.ToString(0, newlineIndex).Trim('\r', '\n', ' ', '\t');
            _receiveBuffer.Remove(0, newlineIndex + 1);

            if (!string.IsNullOrEmpty(line))
            {
                RawLineReceived?.Invoke(line);
                ProcessReceivedMessage(line);
            }
        }
    }

    private void ProcessReceivedMessage(string message)
    {
        try
        {
            var parts = message.Split(';');
            if (parts.Length < 2) return;

            var type = parts[0];
            if (!int.TryParse(parts[1], out var channelId)) return;

            // A well-formed frame means the firmware is up: declare the link ready *before*
            // dispatching it, so subscribers see "connected" ahead of the boot-time pot burst.
            switch (type.ToUpper())
            {
                case "P": // Potentiometer
                    if (parts.Length >= 3 && int.TryParse(parts[2], out var potValue))
                    {
                        MarkLinkReady();
                        PotentiometerChanged?.Invoke(new PotentiometerEvent(channelId, potValue));
                    }
                    break;

                case "E": // Encoder
                    if (parts.Length >= 3 && int.TryParse(parts[2], out var delta))
                    {
                        MarkLinkReady();
                        EncoderChanged?.Invoke(new EncoderEvent(channelId, delta));
                    }
                    break;

                case "C": // Click
                    MarkLinkReady();
                    ButtonClicked?.Invoke(new ClickEvent(channelId));
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error processing message '{message}': {ex.Message}");
        }
    }

    public void Dispose()
    {
        // No captured UI SynchronizationContext survives past here because every await in the
        // run loop uses ConfigureAwait(false), so blocking on StopAsync from the UI thread
        // (as App.ExitApp / DeejOrchestrator.Dispose do) can't deadlock waiting on itself.
        StopAsync().ConfigureAwait(false).GetAwaiter().GetResult();
        _cts?.Dispose();
    }
}
