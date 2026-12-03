using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Device;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class DeviceMeasurementViewModelTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FirstEligibleReading_CapturesSameMessageHrAndSpo2_AndDoesNotReplaceIt()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();
        service.EmitPpg(true);
        service.EmitSensor(true);
        service.EmitReading(78, true, 98, true, 36.4, 25.1);

        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(78d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
        Assert.Equal(78d, vm.LiveHeartRate);
        Assert.Equal(36.4, vm.ObjectTemperature);
        Assert.Equal(25.1, vm.AmbientTemperature);
        Assert.True(vm.MeasurementValid);
        Assert.Contains("Measurement ready for review", vm.ReadingAssessment);
        Assert.Contains("not a clinical assessment", vm.ReadingAssessment);

        service.EmitReading(110, true, 90, true);
        Assert.Equal(78d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
    }

    [Fact]
    public async Task DisplayStatusTracksMeasurementStatesAndReturnsReadyOnClose()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();
        service.EmitPpg(true);
        service.EmitSensor(true);
        service.EmitReading(78, true, 98, true);

        await vm.ReturnDisplayToIdleAsync();

        Assert.Equal(new[]
        {
            DeviceDisplayStatus.Ready,
            DeviceDisplayStatus.Reading,
            DeviceDisplayStatus.Preview,
            DeviceDisplayStatus.Ready
        }, service.DisplayStatuses);
    }

    [Fact]
    public void DisplayStatusClearsToAutomaticWhenSensorIsNotOperational()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();
        service.EmitSensor(false);

        Assert.Equal(DeviceDisplayStatus.Automatic, service.DisplayStatuses[^1]);
    }

    [Theory]
    [InlineData(null, false, 98d, true)]
    [InlineData(78d, true, null, false)]
    [InlineData(78d, true, 0d, true)]
    public void PartialOrInvalidReading_IsNotCaptured_AndLaterPairMustComeFromOneMessage(
        double? hr, bool hrValid, double? spo2, bool spo2Valid)
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);

        service.EmitReading(hr, hrValid, spo2, spo2Valid);

        Assert.NotEqual(DeviceMeasurementState.Preview, vm.State);
        Assert.Null(vm.HeartRate);
        Assert.Null(vm.Spo2);
        Assert.False(vm.CanConfirm);
        Assert.Equal(DeviceMeasurementState.Acquiring, vm.State);
        Assert.Empty(vm.ErrorMessage);
        Assert.Contains("Measuring using ESP32", vm.ReadingAssessment);

        service.EmitReading(82, true, 96, true);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(82d, vm.HeartRate);
        Assert.Equal(96d, vm.Spo2);
    }

    [Fact]
    public void InvalidFlagsAndOutOfRangeValuesDoNotCapture()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);

        service.EmitReading(0, true, 98, true);
        Assert.Null(vm.HeartRate);
        Assert.False(vm.MeasurementValid);
        Assert.Empty(vm.ErrorMessage);
        Assert.Contains("Measuring using ESP32", vm.ReadingAssessment);

        vm.Retry(); StartAttemptAfterRetry(service, vm);
        service.EmitReading(75, true, 101, true);
        Assert.Null(vm.Spo2);
        Assert.False(vm.MeasurementValid);
        Assert.Empty(vm.ErrorMessage);
        Assert.Contains("Measuring using ESP32", vm.ReadingAssessment);
    }

    [Fact]
    public void ReadingDeliveredBeforeAttemptIsIgnored()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        service.EmitPpg(true);
        service.EmitSensor(true);
        service.EmitReading(77, true, 97, true);
        Assert.Null(vm.HeartRate);

        vm.BeginMeasurement();
        Assert.Null(vm.HeartRate);
        StartAttemptAfterRetry(service, vm);
        service.EmitReading(80, true, 98, true);
        Assert.Equal(80d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
    }

    [Fact]
    public void NoFingerKeepsDialogWaitingUntilFingerIsDetected()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();
        service.EmitPpg(false);
        Assert.Equal(DeviceMeasurementState.WaitingForFinger, vm.State);

        service.EmitPpg(true);
        service.EmitSensor(true);
        service.EmitReading(79, true, 98, true);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(79d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
    }

    [Fact]
    public async Task GuidedStages_RequireServiceConnection_AdvanceOnCapture_AndRetryStaysConnected()
    {
        var service = new FakeService { State = Esp32ConnectionState.Disconnected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();

        Assert.True(vm.IsConnectionStageVisible);
        Assert.False(vm.IsAcquisitionStageVisible);
        Assert.False(vm.IsPreviewStageVisible);

        vm.SelectedPortName = "COM-test";
        Assert.True(vm.IsConnectionStageVisible);
        Assert.False(vm.IsAcquisitionStageVisible);
        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(Esp32ConnectionState.Connected, service.State);
        Assert.False(vm.IsConnectionStageVisible);
        Assert.True(vm.IsAcquisitionStageVisible);
        Assert.False(vm.IsPreviewStageVisible);
        Assert.Equal(DeviceMeasurementState.WaitingForFinger, vm.State);
        Assert.Contains("Place your finger", vm.ReadingAssessment);

        service.EmitPpg(true);
        service.EmitSensor(true);
        Assert.Equal(DeviceMeasurementState.Acquiring, vm.State);
        Assert.Contains("Measuring using ESP32", vm.ReadingAssessment);
        service.EmitReading(80, true, 98, true);
        Assert.False(vm.IsAcquisitionStageVisible);
        Assert.True(vm.IsPreviewStageVisible);
        Assert.False(vm.IsConnectionStageVisible);
        Assert.Equal(80d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);

        vm.Retry();
        Assert.True(vm.IsAcquisitionStageVisible);
        Assert.False(vm.IsPreviewStageVisible);
        Assert.False(vm.IsConnectionStageVisible);
        Assert.Contains("Place your finger", vm.ReadingAssessment);
        Assert.Empty(vm.ErrorMessage);
        Assert.Null(vm.HeartRate);
        Assert.Equal(Esp32ConnectionState.Connected, service.State);
    }

    [Fact]
    public void RepeatedSequenceOrUptimeAndStaleReadingAreRejected()
    {
        DateTimeOffset now = Start;
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => now);
        StartAttempt(service, vm);
        service.EmitReading(74, true, 98, false);
        service.EmitReading(75, true, 98, false, sequence: 4, uptime: 1);
        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("Unable to get a complete reading", vm.ErrorMessage);
        Assert.Null(vm.HeartRate);

        vm.Retry(); StartAttemptAfterRetry(service, vm);
        service.EmitReading(74, true, 98, false);
        now += TimeSpan.FromSeconds(6);
        vm.CheckTimeout();
        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("Reading expired", vm.ErrorMessage);
    }

    [Fact]
    public void AcquisitionTimeoutBeforeFirstEligibleReadingExplainsWhatIsMissing()
    {
        DateTimeOffset now = Start;
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => now, timeout: TimeSpan.FromSeconds(30));
        vm.BeginMeasurement();
        now += TimeSpan.FromSeconds(30);
        vm.CheckTimeout();

        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("No complete reading was received", vm.ErrorMessage);
        Assert.Null(vm.HeartRate);
        Assert.Null(vm.Spo2);
    }

    [Fact]
    public void DeviceFailureShowsStaffMessageWithoutSerialDiagnostics()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);

        service.EmitDeviceError("PPG_SEQUENCE_GAP", "raw diagnostic sequence detail");

        Assert.Equal("The device reported a problem. Please check it and try again.", vm.ErrorMessage);
        Assert.DoesNotContain("PPG_SEQUENCE_GAP", vm.ErrorMessage);
        Assert.DoesNotContain("raw diagnostic", vm.ErrorMessage);

        vm.Retry();

        Assert.Empty(vm.ErrorMessage);
        Assert.Equal(DeviceMeasurementState.WaitingForFinger, vm.State);
    }

    [Fact]
    public void FingerRemovalPpgGapSensorFailureAndDisconnectBeforeCaptureStopAcquisition()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);
        service.EmitPpg(false);
        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("Please place your finger on the sensor", vm.ErrorMessage);

        vm.Retry(); StartAttemptAfterRetry(service, vm);
        service.EmitReading(76, true, 98, true);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        service.EmitPpg(false);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(76d, vm.HeartRate);

        vm.Retry(); StartAttemptAfterRetry(service, vm);
        service.EmitPpg(true, gaps: 1);
        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("keep your finger still", vm.ErrorMessage);

        vm.Retry(); service.EmitSensor(false);
        Assert.Equal(DeviceMeasurementState.Error, vm.State);
        Assert.Contains("Sensor is unavailable", vm.ErrorMessage);

        service.SetState(Esp32ConnectionState.Connected);
        vm.Retry(); StartAttemptAfterRetry(service, vm);
        service.SetState(Esp32ConnectionState.Disconnected);
        Assert.Equal(DeviceMeasurementState.Disconnected, vm.State);
        Assert.False(vm.IsConnectionStageVisible);
        Assert.True(vm.IsAcquisitionStageVisible);
        Assert.True(vm.IsDisconnected);
        Assert.Null(vm.HeartRate);
        Assert.Equal("Device disconnected. Please reconnect it.", vm.EngineeringAssessment);
    }

    [Fact]
    public void CapturedMeasurementStaysInPreviewUntilExplicitDecision()
    {
        DateTimeOffset now = Start;
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => now);
        StartAttempt(service, vm);
        service.EmitReading(76, true, 98, true);

        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.True(vm.IsPreviewStageVisible);
        Assert.True(vm.CanConfirm);

        service.EmitPpg(false);
        service.EmitReading(101, true, 91, true);
        service.EmitSensor(false);

        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.True(vm.IsPreviewStageVisible);
        Assert.Equal(76d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
        Assert.Equal("Device reading ready", vm.HeartRateStatus);
        Assert.Equal("Device reading ready", vm.Spo2Status);
        Assert.Equal("Measurement ready for review", vm.EngineeringAssessment);
        Assert.True(vm.CanConfirm);

        now += TimeSpan.FromHours(1);
        vm.CheckTimeout();
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(76d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);

        service.SetState(Esp32ConnectionState.Disconnected);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.True(vm.IsPreviewStageVisible);
        Assert.Equal(76d, vm.HeartRate);
        Assert.Equal(98d, vm.Spo2);
        Assert.Equal("Measurement ready for review", vm.EngineeringAssessment);
        Assert.True(vm.CanConfirm);
        vm.Confirm();
        Assert.Equal(DeviceMeasurementState.Confirmed, vm.State);
        Assert.Equal(76, vm.TransferHeartRate);
        Assert.Equal(98m, vm.TransferSpo2);
    }

    [Fact]
    public void RetryAfterCapturedMeasurementClearsItAndAllowsFreshCapture()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);
        service.EmitReading(76, true, 98, true);

        vm.Retry();

        Assert.True(vm.IsAcquisitionStageVisible);
        Assert.False(vm.IsPreviewStageVisible);
        Assert.Null(vm.HeartRate);
        Assert.Null(vm.Spo2);
        Assert.False(vm.MeasurementValid);
        Assert.Equal(DeviceMeasurementState.WaitingForFinger, vm.State);

        StartAttemptAfterRetry(service, vm);
        service.EmitReading(81, true, 97, true);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);
        Assert.Equal(81d, vm.HeartRate);
        Assert.Equal(97d, vm.Spo2);
    }

    [Fact]
    public void RetryClearsCandidateAndRequiresNewReadingAfterRetry()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);
        service.EmitReading(76, true, 98, true);
        Assert.Equal(DeviceMeasurementState.Preview, vm.State);

        vm.Retry();
        Assert.Null(vm.HeartRate);
        Assert.Null(vm.Spo2);
        Assert.False(vm.MeasurementValid);
        Assert.Equal(DeviceMeasurementState.WaitingForFinger, vm.State);

        service.EmitReading(90, true, 90, true);
        Assert.Null(vm.HeartRate);
        StartAttemptAfterRetry(service, vm);
        service.EmitReading(81, true, 97, true);
        Assert.Equal(81d, vm.HeartRate);
        Assert.Equal(97d, vm.Spo2);
    }

    [Fact]
    public void CancelDiscardsCandidateAndStopsAcceptingMessages()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);
        service.EmitReading(75, true, 98, true);
        vm.Cancel();
        service.EmitReading(80, true, 97, true);
        Assert.Equal(DeviceMeasurementState.Cancelled, vm.State);
        Assert.Null(vm.HeartRate);
        Assert.Null(vm.Spo2);
        Assert.False(vm.MeasurementValid);
        Assert.False(vm.CanConfirm);
    }

    [Fact]
    public void ExistingValuesRequireExplicitReplacementForEachField()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start, existingHr: true, existingSpo2: true);
        StartAttempt(service, vm);
        service.EmitReading(80, true, 97, true);
        Assert.False(vm.CanConfirm);
        Assert.Null(vm.TransferHeartRate);
        Assert.Null(vm.TransferSpo2);

        vm.ReplaceHeartRate = true;
        Assert.False(vm.CanConfirm);
        vm.ReplaceSpo2 = true;
        Assert.True(vm.CanConfirm);
        vm.Confirm();
        Assert.Equal(80, vm.TransferHeartRate);
        Assert.Equal(97m, vm.TransferSpo2);
    }

    [Fact]
    public void TransferUsesCapturedValuesOnly_PreservesManualFields_AndDoesNotSaveAutomatically()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        StartAttempt(service, vm);
        service.EmitReading(76, true, 98, true);
        vm.Confirm();

        var vitalService = (VitalSignService)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(VitalSignService));
        var form = new VitalSignRegistrationViewModel(vitalService, new PrenatalVisit { Id = 41 });
        int savedEvents = 0;
        form.VitalSignSaved += () => savedEvents++;
        form.HeartRateInput = "70";
        form.OxygenSaturationInput = "95";
        form.SystolicBloodPressureInput = "120";
        form.DiastolicBloodPressureInput = "80";
        form.TemperatureCelsiusInput = "36.5";
        form.TransferDeviceReadings(vm.TransferHeartRate, vm.TransferSpo2,
            replaceHeartRate: true, replaceOxygenSaturation: true);

        Assert.Equal("76", form.HeartRateInput);
        Assert.Equal("98", form.OxygenSaturationInput);
        Assert.Equal("120", form.SystolicBloodPressureInput);
        Assert.Equal("80", form.DiastolicBloodPressureInput);
        Assert.Equal("36.5", form.TemperatureCelsiusInput);
        Assert.Equal(0, savedEvents);
    }

    [Fact]
    public async Task DisposeUnsubscribesWithoutDisposingSharedService()
    {
        var service = new FakeService { State = Esp32ConnectionState.Connected };
        var vm = Create(service, () => Start);
        vm.BeginMeasurement();
        await vm.DisposeAsync();
        Assert.Equal(0, service.SubscriberCount);
        Assert.False(service.IsDisposed);
        service.EmitReading(80, true, 98, true);
        Assert.Null(vm.HeartRate);
    }

    private static void StartAttempt(FakeService service, DeviceMeasurementViewModel vm)
    {
        vm.BeginMeasurement();
        StartAttemptAfterRetry(service, vm);
    }

    private static void StartAttemptAfterRetry(FakeService service, DeviceMeasurementViewModel vm)
    {
        service.EmitPpg(true);
        service.EmitSensor(true);
    }

    private static DeviceMeasurementViewModel Create(FakeService service, Func<DateTimeOffset> now,
        bool existingHr = false, bool existingSpo2 = false, TimeSpan? timeout = null)
    {
        return new DeviceMeasurementViewModel(service, () => Array.Empty<string>(), action => action(), now,
            acquisitionTimeout: timeout, startTimer: false)
        {
            HasExistingHeartRate = existingHr,
            HasExistingSpo2 = existingSpo2
        };
    }

    private sealed class FakeService : IEsp32SerialService
    {
        private ulong _sequence;
        private ulong _batchSequence;
        public Esp32ConnectionState State { get; set; }
        public string? SelectedPortName => null;
        public bool IsDisposed { get; private set; }
        public List<DeviceDisplayStatus> DisplayStatuses { get; } = new();
        public int SubscriberCount => (ConnectionStateChanged?.GetInvocationList().Length ?? 0) +
            (ReadingReceived?.GetInvocationList().Length ?? 0) + (PpgBatchReceived?.GetInvocationList().Length ?? 0) +
            (SensorStatusReceived?.GetInvocationList().Length ?? 0) + (DeviceErrorReceived?.GetInvocationList().Length ?? 0) +
            (CommunicationError?.GetInvocationList().Length ?? 0);
        public event Action<Esp32ConnectionState>? ConnectionStateChanged;
#pragma warning disable CS0067
        public event Action<DeviceInfoMessage>? DeviceInfoReceived;
        public event Action<DeviceReadyMessage>? ReadyReceived;
#pragma warning restore CS0067
        public event Action<DeviceReadingMessage>? ReadingReceived;
        public event Action<PpgBatchMetadata>? PpgBatchReceived;
        public event Action<DeviceSensorStatusMessage>? SensorStatusReceived;
        public event Action<DeviceErrorMessage>? DeviceErrorReceived;
#pragma warning disable CS0067
        public event Action<UnknownDeviceMessage>? UnknownMessageReceived;
#pragma warning restore CS0067
        public event Action<Esp32CommunicationError>? CommunicationError;

        public Task ConnectAsync(string portName, CancellationToken cancellationToken = default)
        { SetState(Esp32ConnectionState.Connected); return Task.CompletedTask; }
        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        { SetState(Esp32ConnectionState.Disconnected); return Task.CompletedTask; }
        public Task SetDisplayStatusAsync(DeviceDisplayStatus status,
            CancellationToken cancellationToken = default)
        { DisplayStatuses.Add(status); return Task.CompletedTask; }
        public ValueTask DisposeAsync() { IsDisposed = true; return ValueTask.CompletedTask; }
        public void SetState(Esp32ConnectionState state) { State = state; ConnectionStateChanged?.Invoke(state); }
        public void EmitPpg(bool finger, int gaps = 0) => PpgBatchReceived?.Invoke(new("test", ++_sequence,
            _sequence, ++_batchSequence, 1, 1, 1, 40000, 25, gaps, finger));
        public void EmitReading(double? hr, bool hrValid, double? spo2, bool spo2Valid,
            double? obj = null, double? amb = null, ulong? sequence = null, ulong? uptime = null)
        {
            ulong msgSequence = sequence ?? ++_sequence;
            _sequence = Math.Max(_sequence, msgSequence);
            ReadingReceived?.Invoke(new("test", msgSequence,
                uptime ?? msgSequence, hr, hrValid, spo2, spo2Valid, obj, amb, obj.HasValue && amb.HasValue));
        }
        public void EmitSensor(bool operational)
        {
            ulong sequence = ++_sequence;
            SensorStatusReceived?.Invoke(new("test", sequence, sequence,
                new(true, operational), new(true, true), new(true, true)));
        }
        public void EmitDeviceError(string code, string description)
        {
            ulong sequence = ++_sequence;
            DeviceErrorReceived?.Invoke(new("test", sequence, sequence, code, description, true));
        }
    }
}
