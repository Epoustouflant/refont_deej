using System.IO.Ports;
using System.Text;
using DeejControl.Models;

namespace DeejControl.Services;

public class SerialService : IDisposable
{
    private SerialPort? _serialPort;
    private bool _isRunning;
    private CancellationTokenSource? _cancellationTokenSource;
    private readonly StringBuilder _receiveBuffer = new();
    private Task? _readingTask;

    public event Action<PotentiometerEvent>? PotentiometerChanged;
    public event Action<EncoderEvent>? EncoderChanged;
    public event Action<ClickEvent>? ButtonClicked;
    public event Action<bool>? ConnectionChanged;
    public event Action<string>? RawLineReceived;
    public event Action<string>? RawLineSent;
    public event Action<string>? RawDataReceived;

    public bool IsConnected => _serialPort?.IsOpen == true;

    public async Task StartAsync(string portName, int baudRate)
    {
        try
        {
            if (_isRunning)
                await StopAsync();

            _serialPort = new SerialPort(portName, baudRate)
            {
                NewLine = "\n",
                ReadTimeout = 100,
                Handshake = Handshake.None,
                DtrEnable = false,
                RtsEnable = false
            };

            var openConfigLog =
                $"SYS OPEN cfg port={portName} baud={baudRate} handshake={_serialPort.Handshake} dtr={_serialPort.DtrEnable} rts={_serialPort.RtsEnable}";
            RawLineSent?.Invoke(openConfigLog);
            Console.WriteLine($"[SerialService] {openConfigLog}");

            _serialPort.Open();
            RawLineSent?.Invoke("SYS OPEN success");
            Console.WriteLine("[SerialService] SYS OPEN success");

            // Keep delay so the board can settle if it still auto-resets on open.
            await Task.Delay(2000);

            _isRunning = true;
            _cancellationTokenSource = new CancellationTokenSource();
            _readingTask = Task.Run(() => ReadSerialDataAsync(_cancellationTokenSource.Token));

            ConnectionChanged?.Invoke(true);
        }
        catch (Exception ex)
        {
            RawLineSent?.Invoke($"SYS OPEN error: {ex.Message}");
            Console.WriteLine($"Error starting serial communication: {ex.Message}");
            ConnectionChanged?.Invoke(false);
            throw;
        }
    }

    public async Task StopAsync()
    {
        _isRunning = false;
        RawLineSent?.Invoke("SYS CLOSE requested");

        _cancellationTokenSource?.Cancel();
        if (_readingTask != null)
        {
            try { await _readingTask; }
            catch { /* ignore cancellation */ }
            _readingTask = null;
        }

        if (_serialPort?.IsOpen == true)
        {
            _serialPort.Close();
            RawLineSent?.Invoke("SYS CLOSE success");
        }

        _serialPort?.Dispose();
        _serialPort = null;

        ConnectionChanged?.Invoke(false);
    }

    public void SendLine(string line)
    {
        if (!IsConnected) return;
        try
        {
            _serialPort?.WriteLine(line);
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
            _serialPort?.WriteLine(message);
            RawLineSent?.Invoke(message);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error sending LED state: {ex.Message}");
        }
    }

    private async Task ReadSerialDataAsync(CancellationToken cancellationToken)
    {
        while (_isRunning && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (_serialPort?.IsOpen == true)
                {
                    var chunk = _serialPort.ReadExisting();
                    if (!string.IsNullOrEmpty(chunk))
                    {
                        RawDataReceived?.Invoke(chunk);
                        AppendAndProcess(chunk);
                    }
                    else
                    {
                        await Task.Delay(5, cancellationToken);
                    }
                }
            }
            catch (TimeoutException)
            {
                // Normal timeout, continue reading
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error reading serial data: {ex.Message}");
                await Task.Delay(100, cancellationToken);
            }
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

            switch (type.ToUpper())
            {
                case "P": // Potentiometer
                    if (parts.Length >= 3 && int.TryParse(parts[2], out var potValue))
                    {
                        PotentiometerChanged?.Invoke(new PotentiometerEvent(channelId, potValue));
                    }
                    break;

                case "E": // Encoder
                    if (parts.Length >= 3 && int.TryParse(parts[2], out var delta))
                    {
                        EncoderChanged?.Invoke(new EncoderEvent(channelId, delta));
                    }
                    break;

                case "C": // Click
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
        StopAsync().Wait();
        _cancellationTokenSource?.Dispose();
    }
}
