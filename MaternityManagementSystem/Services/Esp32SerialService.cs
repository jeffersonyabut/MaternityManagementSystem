using System.IO;
using System.IO.Ports;
using System.Text;
using MaternityManagementSystem.Models.Device;

namespace MaternityManagementSystem.Services;

public enum Esp32ConnectionState
{
    Disconnected,
    Connecting,
    Connected
}

public sealed record Esp32CommunicationError(
    string Code,
    string Description,
    Exception? Exception = null);

internal interface IEsp32SerialPort : IDisposable
{
    string PortName { get; }
    int ReadTimeout { get; set; }
    void Open();
    int Read(byte[] buffer, int offset, int count);
    ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);
    void Close();
}

/// <summary>
/// Optional USB Serial transport for the Goldi ESP32. It does not interact with
/// patient records, services, persistence, or WPF-bound properties.
/// </summary>
public sealed class Esp32SerialService : IEsp32SerialService
{
    public const int BaudRate = 115200;
    public const int DataBits = 8;
    public const int ReadTimeoutMilliseconds = 250;

    private static readonly object ActivePortsLock = new();
    private static readonly HashSet<string> ActivePorts =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Esp32ProtocolParser _parser = new();
    private readonly NdjsonLineFramer _framer = new();
    private readonly string _traceId = Guid.NewGuid().ToString("N")[..8];
    private readonly Func<string, IEsp32SerialPort> _serialPortFactory;
    private IEsp32SerialPort? _port;
    private CancellationTokenSource? _readCancellation;
    private Task? _readerTask;
    private string? _claimedPortName;
    private int _state = (int)Esp32ConnectionState.Disconnected;
    private int _disposed;
    private string? _lastDeviceId;
    private ulong _lastSequence;
    private ulong _lastUptimeMs;

    public Esp32SerialService()
        : this(CreateSerialPort)
    {
    }

    internal Esp32SerialService(Func<string, IEsp32SerialPort> serialPortFactory)
    {
        _serialPortFactory = serialPortFactory ?? throw new ArgumentNullException(nameof(serialPortFactory));
    }

    public Esp32ConnectionState State =>
        (Esp32ConnectionState)Volatile.Read(ref _state);

    public string? SelectedPortName => _port?.PortName;

    public event Action<Esp32ConnectionState>? ConnectionStateChanged;
    public event Action<DeviceInfoMessage>? DeviceInfoReceived;
    public event Action<DeviceReadyMessage>? ReadyReceived;
    public event Action<DeviceReadingMessage>? ReadingReceived;
    public event Action<PpgBatchMetadata>? PpgBatchReceived;
    public event Action<DeviceSensorStatusMessage>? SensorStatusReceived;
    public event Action<DeviceErrorMessage>? DeviceErrorReceived;
    public event Action<UnknownDeviceMessage>? UnknownMessageReceived;
    public event Action<Esp32CommunicationError>? CommunicationError;

    public static IReadOnlyList<string> GetAvailablePorts() =>
        SerialPort.GetPortNames()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public async Task ConnectAsync(
        string portName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        string normalizedPortName = portName.Trim();
        TraceLifecycle("connect requested", normalizedPortName);
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _disposed) != 0,
            this);

        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        IEsp32SerialPort? port = null;
        bool claimed = false;
        try
        {
            ObjectDisposedException.ThrowIf(
                Volatile.Read(ref _disposed) != 0,
                this);
            if (_port is not null || State != Esp32ConnectionState.Disconnected)
            {
                throw new InvalidOperationException(
                    "The ESP32 serial service is already connecting or connected.");
            }

            lock (ActivePortsLock)
            {
                if (!ActivePorts.Add(normalizedPortName))
                {
                    throw new InvalidOperationException(
                        $"Serial port '{normalizedPortName}' is already open through an ESP32 serial service.");
                }

                claimed = true;
                _claimedPortName = normalizedPortName;
            }

            ResetStreamState();
            SetState(Esp32ConnectionState.Connecting);
            port = _serialPortFactory(normalizedPortName);
            port.ReadTimeout = ReadTimeoutMilliseconds;

            // SerialPort.Open is synchronous. Keep it off the caller/UI thread.
            await Task.Run(port.Open).ConfigureAwait(false);
            TraceLifecycle("port opened", normalizedPortName);
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(
                Volatile.Read(ref _disposed) != 0,
                this);

            _port = port;
            _readCancellation = new CancellationTokenSource();
            _readerTask = StartReader(port, _readCancellation.Token);
            SetState(Esp32ConnectionState.Connected);
            TraceLifecycle("connected state notification sent", normalizedPortName);
        }
        catch (Exception exception)
        {
            TraceLifecycle(
                "connect failed",
                normalizedPortName,
                exception,
                $"cancellationRequested={cancellationToken.IsCancellationRequested}");

            if (port is not null)
            {
                TraceLifecycle("disposing port after connect failure", normalizedPortName);
                try { port.Dispose(); }
                catch { }
            }

            if (claimed)
            {
                ReleasePort(normalizedPortName);
                _claimedPortName = null;
            }

            SetState(Esp32ConnectionState.Disconnected);
            Publish(CommunicationError, new Esp32CommunicationError(
                "SERIAL_CONNECT_FAILED",
                "Could not open the selected ESP32 serial port.",
                exception));
            throw;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task DisconnectAsync(
        CancellationToken cancellationToken = default)
    {
        TraceLifecycle("disconnect requested", SelectedPortName);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        IEsp32SerialPort? port;
        CancellationTokenSource? readCancellation;
        Task? readerTask;
        string? claimedPortName;
        try
        {
            port = _port;
            _port = null;
            readCancellation = _readCancellation;
            _readCancellation = null;
            readerTask = _readerTask;
            _readerTask = null;
            claimedPortName = _claimedPortName;
            _claimedPortName = null;

            TraceLifecycle(
                "read cancellation requested",
                port?.PortName,
                detail: $"readerPresent={readerTask is not null}");
            readCancellation?.Cancel();
            if (port is not null)
            {
                TraceLifecycle("port close requested", port.PortName);
                try { port.Close(); }
                catch (Exception exception)
                {
                    TraceLifecycle("port close failed", port.PortName, exception);
                    Publish(CommunicationError, new Esp32CommunicationError(
                        "SERIAL_CLOSE_FAILED",
                        "An error occurred while closing the serial connection.",
                        exception));
                }
            }

            SetState(Esp32ConnectionState.Disconnected);
        }
        finally
        {
            _lifecycle.Release();
        }

        try
        {
            if (readerTask is not null)
            {
                await readerTask.ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            Publish(CommunicationError, new Esp32CommunicationError(
                "SERIAL_READER_STOP_FAILED",
                "The serial reader did not stop cleanly.",
                exception));
        }
        finally
        {
            if (port is not null)
            {
                TraceLifecycle("disposing port after disconnect", port.PortName);
            }
            readCancellation?.Dispose();
            port?.Dispose();
            TraceLifecycle("disconnect cleanup complete", claimedPortName);
            if (claimedPortName is not null)
            {
                ReleasePort(claimedPortName);
            }
        }
    }

    public async Task SetDisplayStatusAsync(
        DeviceDisplayStatus status,
        CancellationToken cancellationToken = default)
    {
        string statusName = status switch
        {
            DeviceDisplayStatus.Ready => "ready",
            DeviceDisplayStatus.Reading => "reading",
            DeviceDisplayStatus.Preview => "preview",
            DeviceDisplayStatus.Automatic => "auto",
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
        byte[] command = Encoding.ASCII.GetBytes(
            $"{{\"type\":\"display_status\",\"status\":\"{statusName}\"}}\n");

        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                _port is null || State != Esp32ConnectionState.Connected)
            {
                return;
            }

            using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
            writeTimeout.CancelAfter(TimeSpan.FromMilliseconds(500));
            await _port.WriteAsync(command, writeTimeout.Token).ConfigureAwait(false);
            TraceLifecycle("OLED display status command sent", _port.PortName,
                detail: $"status={statusName}");
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            TraceLifecycle("duplicate service dispose ignored", SelectedPortName);
            return;
        }

        TraceLifecycle("service dispose requested", SelectedPortName);
        await DisconnectAsync().ConfigureAwait(false);
        _lifecycle.Dispose();
        TraceLifecycle("service disposed", SelectedPortName);
    }

    private Task StartReader(
        IEsp32SerialPort port,
        CancellationToken cancellationToken)
    {
        // LongRunning schedules this one blocking reader on a dedicated thread,
        // rather than occupying a thread-pool worker while waiting for serial data.
        return Task.Factory.StartNew(
            () => ReadLoop(port, cancellationToken),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private void ReadLoop(
        IEsp32SerialPort port,
        CancellationToken cancellationToken)
    {
        Exception? terminalException = null;
        byte[] readBuffer = new byte[1024];
        bool firstRead = true;
        long readOperation = 0;
        long totalBytesRead = 0;
        TraceLifecycle("read loop started", port.PortName);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (firstRead)
                {
                    TraceLifecycle("first read awaiting data", port.PortName);
                }
                readOperation++;
                int bytesRead;
                try
                {
                    bytesRead = port.Read(readBuffer, 0, readBuffer.Length);
                }
                catch (TimeoutException)
                {
                    // A finite SerialPort read timeout is the normal idle state.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        TraceLifecycle(
                            "read idle timeout observed cancellation",
                            port.PortName,
                            detail: $"cancellationRequested=true; readOperation={readOperation}; " +
                                $"totalBytesRead={totalBytesRead}");
                        break;
                    }

                    continue;
                }
                totalBytesRead += bytesRead;
                if (firstRead)
                {
                    TraceLifecycle(
                        "first read completed",
                        port.PortName,
                        detail: $"bytesRead={bytesRead}");
                    firstRead = false;
                }
                if (bytesRead == 0)
                {
                    throw new EndOfStreamException("The serial device closed the stream.");
                }

                NdjsonFramingResult framing = _framer.Append(
                    readBuffer.AsSpan(0, bytesRead));
                TraceLifecycle(
                    "serial chunk framed",
                    port.PortName,
                    detail: $"readOperation={readOperation}; bytesRead={bytesRead}; " +
                        $"totalBytesRead={totalBytesRead}; completeLines={framing.Lines.Count}; " +
                        $"framingErrors={framing.Errors.Count}");
                foreach (string error in framing.Errors)
                {
                    Publish(CommunicationError, new Esp32CommunicationError(
                        "SERIAL_FRAMING_ERROR",
                        error));
                }

                foreach (string line in framing.Lines)
                {
                    HandleLine(line);
                }
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            TraceLifecycle("read cancelled", port.PortName, exception, "cancellationRequested=true");
        }
        catch (IOException exception) when (cancellationToken.IsCancellationRequested)
        {
            TraceLifecycle("read aborted during cancellation", port.PortName, exception, "cancellationRequested=true");
        }
        catch (IOException exception)
        {
            terminalException = exception;
        }
        catch (ObjectDisposedException exception) when (cancellationToken.IsCancellationRequested)
        {
            TraceLifecycle("read disposed during cancellation", port.PortName, exception, "cancellationRequested=true");
        }
        catch (InvalidOperationException exception)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                TraceLifecycle("read aborted during cancellation", port.PortName, exception, "cancellationRequested=true");
            }
            else
            {
                terminalException = exception;
            }
        }
        catch (Exception exception)
        {
            terminalException = exception;
        }
        finally
        {
            _framer.Reset();
            if (terminalException is not null)
            {
                TraceLifecycle(
                    "read loop failed",
                    port.PortName,
                    terminalException,
                    $"cancellationRequested={cancellationToken.IsCancellationRequested}; " +
                    $"readOperation={readOperation}; totalBytesRead={totalBytesRead}");
                Publish(CommunicationError, new Esp32CommunicationError(
                    "SERIAL_DISCONNECTED",
                    "The serial device disconnected or the read failed.",
                    terminalException));
            }

            HandleReaderEndedAsync(port).GetAwaiter().GetResult();
        }
    }

    private void HandleLine(string line)
    {
        Esp32ParseResult result = _parser.Parse(line);
        if (result.Error is not null)
        {
            TraceLifecycle(
                "NDJSON line rejected",
                _port?.PortName ?? _claimedPortName,
                detail: $"lineBytes={Encoding.UTF8.GetByteCount(line)}; " +
                    $"parseCode={result.Error.Code}; messageType={result.Error.MessageType ?? "<unknown>"}");
            Publish(CommunicationError, new Esp32CommunicationError(
                result.Error.Code,
                result.Error.Description));
            return;
        }

        if (result.Message is UnknownDeviceMessage unknown)
        {
            TraceLifecycle(
                "unknown NDJSON message parsed",
                _port?.PortName ?? _claimedPortName,
                detail: $"lineBytes={Encoding.UTF8.GetByteCount(line)}; messageType={unknown.MessageType}");
            Publish(UnknownMessageReceived, unknown);
            return;
        }

        if (result.Message is null)
        {
            Publish(CommunicationError, new Esp32CommunicationError(
                "INVALID_MESSAGE",
                "The protocol parser returned no message and no error."));
            return;
        }

        if (!AcceptSequence(result.Message))
        {
            TraceLifecycle(
                "NDJSON message sequence rejected",
                _port?.PortName ?? _claimedPortName,
                detail: $"messageType={result.Message.GetType().Name}; sequence={result.Message.Sequence}");
            return;
        }

        TraceLifecycle(
            "NDJSON message parsed",
            _port?.PortName ?? _claimedPortName,
            detail: $"messageType={result.Message.GetType().Name}; sequence={result.Message.Sequence}");

        switch (result.Message)
        {
            case DeviceInfoMessage message:
                Publish(DeviceInfoReceived, message);
                break;
            case DeviceReadyMessage message:
                Publish(ReadyReceived, message);
                break;
            case DeviceReadingMessage message:
                Publish(ReadingReceived, message);
                break;
            case PpgBatchMetadata message:
                Publish(PpgBatchReceived, message);
                break;
            case DeviceSensorStatusMessage message:
                Publish(SensorStatusReceived, message);
                break;
            case DeviceErrorMessage message:
                Publish(DeviceErrorReceived, message);
                break;
        }
    }

    private bool AcceptSequence(Esp32DeviceMessage message)
    {
        bool newDevice = !string.Equals(
            message.DeviceId,
            _lastDeviceId,
            StringComparison.Ordinal);
        bool rebooted = !newDevice && message.UptimeMs < _lastUptimeMs;
        if (newDevice || rebooted)
        {
            _lastDeviceId = message.DeviceId;
            _lastSequence = 0;
            _lastUptimeMs = 0;
        }

        if (message.Sequence == 0 || message.Sequence <= _lastSequence)
        {
            Publish(CommunicationError, new Esp32CommunicationError(
                "DUPLICATE_OR_OLD_SEQUENCE",
                "A device message had a repeated or decreasing sequence number."));
            return false;
        }

        if (_lastSequence > 0 && message.Sequence > _lastSequence + 1)
        {
            Publish(CommunicationError, new Esp32CommunicationError(
                "DEVICE_SEQUENCE_GAP",
                "One or more device messages may have been missed."));
        }

        _lastDeviceId = message.DeviceId;
        _lastSequence = message.Sequence;
        _lastUptimeMs = message.UptimeMs;
        return true;
    }

    private async Task HandleReaderEndedAsync(IEsp32SerialPort port)
    {
        TraceLifecycle(
            "reader cleanup requested",
            port.PortName,
            detail: $"state={State}");
        bool ownsConnection = false;
        CancellationTokenSource? readCancellation = null;
        string? claimedPortName = null;

        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_port, port))
            {
                ownsConnection = true;
                _port = null;
                readCancellation = _readCancellation;
                _readCancellation = null;
                _readerTask = null;
                claimedPortName = _claimedPortName;
                _claimedPortName = null;
                SetState(Esp32ConnectionState.Disconnected);
            }
        }
        finally
        {
            _lifecycle.Release();
        }

        if (!ownsConnection)
        {
            TraceLifecycle(
                "reader cleanup skipped; connection no longer owned",
                port.PortName);
            return;
        }

        TraceLifecycle("disposing port after reader ended", port.PortName);
        try { port.Dispose(); }
        catch { }
        readCancellation?.Dispose();
        TraceLifecycle("reader cleanup complete", claimedPortName);
        if (claimedPortName is not null)
        {
            ReleasePort(claimedPortName);
        }
    }

    private void ResetStreamState()
    {
        _framer.Reset();
        _lastDeviceId = null;
        _lastSequence = 0;
        _lastUptimeMs = 0;
    }

    private void SetState(Esp32ConnectionState state)
    {
        if (Interlocked.Exchange(ref _state, (int)state) != (int)state)
        {
            TraceLifecycle(
                "connection state changed",
                _port?.PortName ?? _claimedPortName,
                detail: $"newState={state}");
            Publish(ConnectionStateChanged, state);
        }
    }

    private void TraceLifecycle(
        string eventName,
        string? portName = null,
        Exception? exception = null,
        string? detail = null)
    {
        string message =
            $"[{DateTimeOffset.UtcNow:O}] [ESP32 {_traceId}] {eventName}; " +
            $"port={portName ?? "<none>"}; state={State}; " +
            $"thread={Environment.CurrentManagedThreadId}; detail={detail ?? "<none>"}";
        if (exception is not null)
        {
            message +=
                $"{Environment.NewLine}exceptionType={exception.GetType().FullName}; " +
                $"hResult=0x{unchecked((uint)exception.HResult):X8}; " +
                $"message={exception.Message}{Environment.NewLine}{exception}";
        }

        System.Diagnostics.Trace.WriteLine(message);
    }

    private static void ReleasePort(string portName)
    {
        lock (ActivePortsLock)
        {
            ActivePorts.Remove(portName);
        }
    }

    private static IEsp32SerialPort CreateSerialPort(string portName) =>
        new SerialPortAdapter(new SerialPort(
            portName,
            BaudRate,
            Parity.None,
            DataBits,
            StopBits.One)
        {
            Handshake = Handshake.None,
            NewLine = "\n",
            Encoding = new UTF8Encoding(false, true),
            ReadBufferSize = 4096
        });

    private sealed class SerialPortAdapter(SerialPort port) : IEsp32SerialPort
    {
        public string PortName => port.PortName;
        public int ReadTimeout { get => port.ReadTimeout; set => port.ReadTimeout = value; }
        public void Open() => port.Open();
        public int Read(byte[] buffer, int offset, int count) => port.Read(buffer, offset, count);
        public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) =>
            port.BaseStream.WriteAsync(buffer, cancellationToken);
        public void Close() => port.Close();
        public void Dispose() => port.Dispose();
    }

    private void Publish<T>(Action<T>? handlers, T value)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (Action<T> handler in handlers.GetInvocationList())
        {
            try { handler(value); }
            catch (Exception exception)
            {
                TraceLifecycle(
                    "serial event subscriber threw",
                    _port?.PortName ?? _claimedPortName,
                    exception,
                    $"eventType={typeof(T).Name}; handler={handler.Method.DeclaringType?.Name}.{handler.Method.Name}");
            }
        }
    }
}
