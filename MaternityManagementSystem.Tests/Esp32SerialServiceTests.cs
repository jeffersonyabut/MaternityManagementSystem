using System.Collections.Concurrent;
using System.Text;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class Esp32SerialServiceTests
{
    [Fact]
    public async Task IdleTimeouts_KeepConnectionOpenWithoutCommunicationErrors()
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        var errors = new ConcurrentQueue<Esp32CommunicationError>();
        service.CommunicationError += errors.Enqueue;

        await service.ConnectAsync("COM-test");
        await Task.Delay(700);

        Assert.Equal(Esp32ConnectionState.Connected, service.State);
        Assert.True(port.ReadCount >= 2);
        Assert.Empty(errors);
        Assert.Equal(Esp32SerialService.ReadTimeoutMilliseconds, port.ReadTimeout);
    }

    [Fact]
    public async Task Reader_FragmentedMessage_UsesExistingFramingAndParsingPipeline()
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        var received = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DeviceInfoReceived += message => received.TrySetResult(message.DeviceId);

        await service.ConnectAsync("COM-test");
        string json = DeviceInfo(1);
        byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
        port.Enqueue(bytes[..20]);
        port.Enqueue(bytes[20..]);

        Assert.Equal("GOLDI-ESP32-001", await received.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await service.DisconnectAsync();
    }

    [Fact]
    public async Task Reader_MultipleMessagesInOneRead_EmitsEachParsedMessage()
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        var received = new ConcurrentQueue<ulong>();
        var twoMessages = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DeviceInfoReceived += message =>
        {
            received.Enqueue(message.Sequence);
            if (received.Count == 2) twoMessages.TrySetResult();
        };

        await service.ConnectAsync("COM-test");
        port.Enqueue(Encoding.UTF8.GetBytes(DeviceInfo(1) + "\n" + DeviceInfo(2) + "\n"));

        await twoMessages.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(new ulong[] { 1, 2 }, received);
        await service.DisconnectAsync();
    }

    [Fact]
    public async Task Reader_UnexpectedIoFailure_ReportsOriginalException()
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        var errorReceived = new TaskCompletionSource<Esp32CommunicationError>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.CommunicationError += error =>
        {
            if (error.Code == "SERIAL_DISCONNECTED") errorReceived.TrySetResult(error);
        };
        service.ConnectionStateChanged += state =>
        {
            if (state == Esp32ConnectionState.Disconnected) disconnected.TrySetResult();
        };
        var failure = new IOException("test transport failure");

        await service.ConnectAsync("COM-test");
        port.Fail(failure);

        Esp32CommunicationError error = await errorReceived.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(failure, error.Exception);
        Assert.Equal("SERIAL_DISCONNECTED", error.Code);
        Assert.Equal(Esp32ConnectionState.Disconnected, service.State);
    }

    [Fact]
    public async Task Disconnect_ClosesBlockedReaderWithoutCommunicationFailure()
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        var errors = new ConcurrentQueue<Esp32CommunicationError>();
        service.CommunicationError += errors.Enqueue;

        await service.ConnectAsync("COM-test");
        await port.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await service.DisconnectAsync();

        Assert.Equal(Esp32ConnectionState.Disconnected, service.State);
        Assert.Empty(errors);
        Assert.True(port.IsDisposed);
    }

    [Fact]
    public async Task Reconnect_AfterDisconnect_StartsReaderOnNewPort()
    {
        var first = new FakeSerialPort("COM-test");
        var second = new FakeSerialPort("COM-test");
        int factoryCall = 0;
        await using var service = new Esp32SerialService(_ =>
            Interlocked.Increment(ref factoryCall) == 1 ? first : second);
        var received = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.DeviceInfoReceived += message => received.TrySetResult(message.DeviceId);

        await service.ConnectAsync("COM-test");
        await service.DisconnectAsync();
        await service.ConnectAsync("COM-test");
        second.Enqueue(Encoding.UTF8.GetBytes(DeviceInfo(1) + "\n"));

        Assert.Equal("GOLDI-ESP32-001", await received.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await service.DisconnectAsync();
    }

    [Theory]
    [InlineData(DeviceDisplayStatus.Ready, "ready")]
    [InlineData(DeviceDisplayStatus.Reading, "reading")]
    [InlineData(DeviceDisplayStatus.Preview, "preview")]
    [InlineData(DeviceDisplayStatus.Automatic, "auto")]
    public async Task SetDisplayStatus_SendsSmallNewlineDelimitedCommand(
        DeviceDisplayStatus status, string value)
    {
        var port = new FakeSerialPort("COM-test");
        await using var service = new Esp32SerialService(_ => port);
        await service.ConnectAsync("COM-test");

        await service.SetDisplayStatusAsync(status);

        Assert.Equal(
            $"{{\"type\":\"display_status\",\"status\":\"{value}\"}}\n",
            Assert.Single(port.Writes));
        await service.DisconnectAsync();
    }

    private static string DeviceInfo(ulong sequence) =>
        "{\"type\":\"device_info\",\"deviceId\":\"GOLDI-ESP32-001\",\"sequence\":" + sequence +
        ",\"uptimeMs\":10,\"firmwareVersion\":\"0.1.0\",\"board\":\"ESP32 DevKit V1\"," +
        "\"protocolVersion\":\"1.0\",\"capabilities\":[\"rawPpg\"]}";

    private sealed class FakeSerialPort(string portName) : IEsp32SerialPort
    {
        private readonly BlockingCollection<ReadResult> _reads = new();
        private int _readCount;
        private int _closed;
        private int _disposed;
        private readonly ConcurrentQueue<string> _writes = new();

        public string PortName { get; } = portName;
        public int ReadTimeout { get; set; }
        public int ReadCount => Volatile.Read(ref _readCount);
        public IReadOnlyCollection<string> Writes => _writes.ToArray();
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;
        public TaskCompletionSource FirstReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open() { }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _writes.Enqueue(Encoding.ASCII.GetString(buffer.Span));
            return ValueTask.CompletedTask;
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref _readCount);
            FirstReadStarted.TrySetResult();
            if (!_reads.TryTake(out ReadResult? result, ReadTimeout))
            {
                throw new TimeoutException();
            }

            if (result is null) throw new IOException("Port closed.");
            if (result.Error is not null) throw result.Error;
            if (Volatile.Read(ref _closed) != 0) throw new IOException("Port closed.");
            int length = Math.Min(result.Bytes!.Length, count);
            Array.Copy(result.Bytes, 0, buffer, offset, length);
            return length;
        }

        public void Enqueue(byte[] bytes) => _reads.Add(new ReadResult(bytes, null));
        public void Fail(Exception exception) => _reads.Add(new ReadResult(null, exception));
        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0 && !IsDisposed)
            {
                _reads.Add(new ReadResult(null, new IOException("Port closed.")));
            }
        }
        public void Dispose()
        {
            Interlocked.Exchange(ref _disposed, 1);
            Close();
            _reads.Dispose();
        }

        private sealed record ReadResult(byte[]? Bytes, Exception? Error);
    }
}
