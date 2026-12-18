using System.Collections.Concurrent;
using MaternityManagementSystem.Models.Device;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class HardwareDiagnosticsViewModelTests
{
    private static readonly DateTimeOffset InitialTime =
        new(2026, 12, 3, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reading_InvalidHrAndValidSpo2_DisplaysEachMetricIndependently()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true);
        fixture.Service.EmitReading(
            heartRate: 78,
            heartRateValid: false,
            spo2: 97,
            spo2Valid: true);

        Assert.Equal("--", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("97", fixture.ViewModel.Spo2Display);
    }

    [Fact]
    public void Reading_InvalidSpo2DoesNotClearValidHeartRate()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true);
        fixture.Service.EmitReading(
            heartRate: 82,
            heartRateValid: true,
            spo2: 0,
            spo2Valid: false);

        Assert.Equal("82", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("--", fixture.ViewModel.Spo2Display);
    }

    [Fact]
    public void FingerRemoval_ClearsBothPulseOximeterMeasurements()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true);
        fixture.Service.EmitReading(78, true, 98, true);
        Assert.Equal("78", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("98", fixture.ViewModel.Spo2Display);

        fixture.Service.EmitPpg(FingerDetected: false);

        Assert.Equal("--", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("--", fixture.ViewModel.Spo2Display);
        Assert.Equal("No finger detected", fixture.ViewModel.FingerStatusText);
    }

    [Fact]
    public void Disconnect_ClearsMeasurementsAndMarksSensorsDisconnected()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true);
        fixture.Service.EmitReading(78, true, 98, true, 36.5, 28.2, true);

        fixture.Service.SetState(Esp32ConnectionState.Disconnected);

        Assert.Equal("--", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("--", fixture.ViewModel.Spo2Display);
        Assert.Equal("--", fixture.ViewModel.ObjectTemperatureDisplay);
        Assert.Equal("Disconnected", fixture.ViewModel.Max30102Status);
        Assert.Equal("Disconnected", fixture.ViewModel.Mlx90614Status);
        Assert.Equal("Disconnected", fixture.ViewModel.OledStatus);
        Assert.NotNull(fixture.ViewModel.LastMessageReceivedAt);
        Assert.Equal("reading", fixture.ViewModel.LastMessageType);
    }

    [Fact]
    public void StaleReading_ClearsMeasurementsAndChangesReadingState()
    {
        DateTimeOffset now = InitialTime;
        var fixture = new Fixture(() => now);
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true);
        fixture.Service.EmitReading(78, true, 98, true, 36.5, 28.2, true);
        Assert.Equal("78", fixture.ViewModel.HeartRateDisplay);

        now += HardwareDiagnosticsViewModel.DefaultReadingStaleTimeout +
               TimeSpan.FromMilliseconds(1);
        fixture.ViewModel.CheckForStaleReading();

        Assert.Equal("--", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("--", fixture.ViewModel.Spo2Display);
        Assert.Equal("--", fixture.ViewModel.ObjectTemperatureDisplay);
        Assert.Equal("Reading is stale", fixture.ViewModel.ReadingStatusText);
    }

    [Fact]
    public void SensorStatus_MapsConnectedOperationalAndUnknownStates()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitSensorStatus(
            new DeviceSensorStatus(true, true),
            new DeviceSensorStatus(true, false),
            new DeviceSensorStatus(false, false));

        Assert.Equal("Connected and operational", fixture.ViewModel.Max30102Status);
        Assert.Equal("Connected, not operational", fixture.ViewModel.Mlx90614Status);
        Assert.Equal("Disconnected", fixture.ViewModel.OledStatus);

        fixture.Service.EmitSensorStatus(
            new DeviceSensorStatus(true, true),
            new DeviceSensorStatus(true, true),
            new DeviceSensorStatus(true, false, true, true));
        Assert.Equal(
            "ACK; begin returned; update attempted; pixels unverified",
            fixture.ViewModel.OledStatus);

        fixture.Service.EmitReading(82, true, 97, true, 36.2, 28.1, true);
        fixture.Service.EmitSensorStatus(
            new DeviceSensorStatus(false, false),
            new DeviceSensorStatus(false, false),
            new DeviceSensorStatus(false, false));
        Assert.Equal("--", fixture.ViewModel.HeartRateDisplay);
        Assert.Equal("--", fixture.ViewModel.ObjectTemperatureDisplay);

        fixture.Service.SetState(Esp32ConnectionState.Disconnected);
        fixture.Service.SetState(Esp32ConnectionState.Connecting);
        Assert.Equal("Unknown", fixture.ViewModel.Max30102Status);
    }

    [Fact]
    public void PpgBatch_UpdatesMetadataWithoutRawSampleHistory()
    {
        var fixture = new Fixture();
        fixture.Connect();
        fixture.Service.EmitPpg(FingerDetected: true, batchSequence: 12, sampleCount: 25);

        Assert.Equal((ulong)12, fixture.ViewModel.LatestPpgBatchSequence);
        Assert.Equal(25, fixture.ViewModel.LatestPpgSampleCount);
        Assert.Equal(0, fixture.ViewModel.LatestPpgSequenceGapCount);
        Assert.Equal("Finger detected", fixture.ViewModel.FingerStatusText);
        Assert.DoesNotContain(
            typeof(PpgBatchMetadata).GetProperties(),
            property => property.Name is "Red" or "Ir" or "SampleSequences");
    }

    [Fact]
    public async Task ConnectionStateChanges_AreAppliedThroughProvidedUiDispatcher()
    {
        var queuedActions = new ConcurrentQueue<Action>();
        var service = new FakeEsp32SerialService();
        await using var viewModel = CreateViewModel(
            service,
            action => queuedActions.Enqueue(action));

        await Task.Run(() => service.SetState(Esp32ConnectionState.Connected));

        Assert.Equal(Esp32ConnectionState.Disconnected, viewModel.ConnectionState);
        while (queuedActions.TryDequeue(out Action? action))
        {
            action();
        }

        Assert.Equal(Esp32ConnectionState.Connected, viewModel.ConnectionState);
        Assert.Equal("Connected · COM5", viewModel.ConnectionStatusText);
    }

    [Fact]
    public async Task ReadFailure_PreservesSafeCodeWithoutExposingExceptionDetails()
    {
        var service = new FakeEsp32SerialService();
        await using var viewModel = CreateViewModel(service);
        var originalException = new IOException("serial stream read failed");
        service.EmitCommunicationError(new Esp32CommunicationError(
            "SERIAL_DISCONNECTED",
            "The serial device disconnected or the read failed.",
            originalException));

        Assert.Contains("SERIAL_DISCONNECTED", viewModel.LatestCommunicationError);
        Assert.DoesNotContain("System.IO.IOException", viewModel.LatestCommunicationError);
        Assert.DoesNotContain("serial stream read failed", viewModel.LatestCommunicationError);
    }

    [Fact]
    public async Task DisposeAsync_UnsubscribesWithoutDisposingSharedSerialService()
    {
        var service = new FakeEsp32SerialService();
        var viewModel = CreateViewModel(service);

        await viewModel.DisposeAsync();
        service.EmitReading(90, true, 99, true);

        Assert.False(service.IsDisposed);
        Assert.Null(viewModel.HeartRate);
    }

    [Fact]
    public async Task MultipleConsumers_DisposingOneLeavesOtherSubscribed()
    {
        var service = new FakeEsp32SerialService();
        var first = CreateViewModel(service);
        var second = CreateViewModel(service);

        await first.DisposeAsync();
        service.EmitReading(90, true, 99, true);

        Assert.False(service.IsDisposed);
        Assert.Null(first.HeartRate);
        Assert.Equal("90", second.HeartRateDisplay);

        await second.DisposeAsync();
    }

    [Fact]
    public async Task ReopeningDiagnostics_RemovesPreviousEventSubscriptions()
    {
        var service = new FakeEsp32SerialService();

        for (int i = 0; i < 3; i++)
        {
            var viewModel = CreateViewModel(service);
            Assert.Equal(1, service.ReadingSubscriberCount);

            await viewModel.DisposeAsync();

            Assert.Equal(0, service.ReadingSubscriberCount);
            Assert.False(service.IsDisposed);
        }
    }

    private static HardwareDiagnosticsViewModel CreateViewModel(
        FakeEsp32SerialService service,
        Action<Action>? dispatch = null,
        Func<DateTimeOffset>? utcNow = null) =>
        new(
            service,
            () => ["COM5"],
            dispatch ?? (action => action()),
            utcNow ?? (() => InitialTime),
            startStaleTimer: false);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly Func<DateTimeOffset> _utcNow;

        public FakeEsp32SerialService Service { get; } = new();
        public HardwareDiagnosticsViewModel ViewModel { get; }

        public Fixture(Func<DateTimeOffset>? utcNow = null)
        {
            _utcNow = utcNow ?? (() => InitialTime);
            ViewModel = CreateViewModel(Service, utcNow: _utcNow);
        }

        public void Connect()
        {
            Service.SelectedPortName = "COM5";
            Service.SetState(Esp32ConnectionState.Connecting);
            Service.SetState(Esp32ConnectionState.Connected);
        }

        public ValueTask DisposeAsync() => ViewModel.DisposeAsync();
    }

    private sealed class FakeEsp32SerialService : IEsp32SerialService
    {
        private Action<DeviceReadingMessage>? _readingReceived;

        public Esp32ConnectionState State { get; private set; }
        public string? SelectedPortName { get; set; }
        public bool IsDisposed { get; private set; }
        public int ReadingSubscriberCount =>
            _readingReceived?.GetInvocationList().Length ?? 0;

        public event Action<Esp32ConnectionState>? ConnectionStateChanged;
        public event Action<DeviceInfoMessage>? DeviceInfoReceived
        {
            add { }
            remove { }
        }

        public event Action<DeviceReadyMessage>? ReadyReceived
        {
            add { }
            remove { }
        }

        public event Action<DeviceReadingMessage>? ReadingReceived
        {
            add => _readingReceived += value;
            remove => _readingReceived -= value;
        }
        public event Action<PpgBatchMetadata>? PpgBatchReceived;
        public event Action<DeviceSensorStatusMessage>? SensorStatusReceived;
        public event Action<DeviceErrorMessage>? DeviceErrorReceived
        {
            add { }
            remove { }
        }

        public event Action<UnknownDeviceMessage>? UnknownMessageReceived
        {
            add { }
            remove { }
        }

        public event Action<Esp32CommunicationError>? CommunicationError;

        public Task ConnectAsync(string portName, CancellationToken cancellationToken = default)
        {
            SelectedPortName = portName;
            SetState(Esp32ConnectionState.Connecting);
            SetState(Esp32ConnectionState.Connected);
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            SetState(Esp32ConnectionState.Disconnected);
            return Task.CompletedTask;
        }

        public Task SetDisplayStatusAsync(DeviceDisplayStatus status,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }

        public void SetState(Esp32ConnectionState state)
        {
            State = state;
            if (state == Esp32ConnectionState.Disconnected)
            {
                SelectedPortName = null;
            }

            ConnectionStateChanged?.Invoke(state);
        }

        public void EmitCommunicationError(Esp32CommunicationError error) =>
            CommunicationError?.Invoke(error);

        public void EmitReading(
            double? heartRate,
            bool heartRateValid,
            double? spo2,
            bool spo2Valid,
            double? objectTempC = null,
            double? ambientTempC = null,
            bool temperatureValid = false) =>
            _readingReceived?.Invoke(new DeviceReadingMessage(
                "GOLDI-ESP32-001", 10, 500,
                heartRate, heartRateValid, null, spo2, spo2Valid,
                objectTempC, ambientTempC, temperatureValid));

        public void EmitPpg(
            bool FingerDetected,
            ulong batchSequence = 1,
            int sampleCount = 25) =>
            PpgBatchReceived?.Invoke(new PpgBatchMetadata(
                "GOLDI-ESP32-001", 11, 510, batchSequence,
                100, 100 + (ulong)sampleCount - 1,
                500, 40000, sampleCount, 0, FingerDetected));

        public void EmitSensorStatus(
            DeviceSensorStatus max30102,
            DeviceSensorStatus mlx90614,
            DeviceSensorStatus oled) =>
            SensorStatusReceived?.Invoke(new DeviceSensorStatusMessage(
                "GOLDI-ESP32-001", 12, 520,
                max30102, mlx90614, oled));
    }
}
