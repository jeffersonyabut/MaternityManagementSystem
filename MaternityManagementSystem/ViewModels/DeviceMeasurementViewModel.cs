using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaternityManagementSystem.Models.Device;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.ViewModels;

public enum DeviceMeasurementState
{
    CheckingConnection, Disconnected, Connecting, WaitingForFinger, Acquiring,
    Preview, Error, Cancelled, Confirmed
}

public partial class DeviceMeasurementViewModel : ObservableObject, IAsyncDisposable
{
    public static readonly TimeSpan HeartRateCollectionDuration = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultStaleTimeout = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan DefaultAcquisitionTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DisplayStatusHeartbeat = TimeSpan.FromSeconds(5);

    private readonly IEsp32SerialService _service;
    private readonly Func<IReadOnlyList<string>> _ports;
    private readonly Action<Action> _dispatch;
    private readonly Func<DateTimeOffset> _now;
    private readonly TimeSpan _staleTimeout;
    private readonly TimeSpan _acquisitionTimeout;
    private readonly DeviceMeasurementSimulationService _simulationService;
    private readonly DispatcherTimer _timer;
    private readonly List<double> _heartRateSamples = new();
    private DateTimeOffset? _attemptStarted;
    private DateTimeOffset? _heartRateCollectionStartedAt;
    private DateTimeOffset? _lastReading;
    private bool _heartRateInvalid;
    private bool _spo2Invalid;
    private bool _objectTemperatureInvalid;
    private bool _ambientTemperatureInvalid;
    private bool _hasStaleReading;
    private ulong? _lastReadingSequence;
    private ulong? _lastReadingUptimeMs;
    private ulong? _lastHrSampleSequence;
    private bool _sessionActive;
    private bool _disposed;
    private bool _hasConnectedDuringDialog;
    private DeviceDisplayStatus? _lastDisplayStatus;
    private DateTimeOffset _lastDisplayStatusSentAt;
    private bool IsCapturedForReview => MeasurementValid && State == DeviceMeasurementState.Preview;

    public DeviceMeasurementViewModel(IEsp32SerialService service,
        Func<IReadOnlyList<string>> ports, Action<Action> dispatch,
        Func<DateTimeOffset>? utcNow = null, TimeSpan? staleTimeout = null,
        TimeSpan? acquisitionTimeout = null, bool startTimer = true,
        DeviceMeasurementSimulationService? simulationService = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
        _now = utcNow ?? (() => DateTimeOffset.UtcNow);
        _staleTimeout = staleTimeout ?? DefaultStaleTimeout;
        _acquisitionTimeout = acquisitionTimeout ?? DefaultAcquisitionTimeout;
        _simulationService = simulationService ?? new DeviceMeasurementSimulationService();
        _service.ConnectionStateChanged += OnConnectionChanged;
        _service.ReadingReceived += OnReading;
        _service.PpgBatchReceived += OnPpg;
        _service.SensorStatusReceived += OnSensorStatus;
        _service.DeviceErrorReceived += OnDeviceError;
        _service.CommunicationError += OnCommunicationError;
        RefreshPorts();
        if (_service.SelectedPortName is { } port) SelectedPortName = port;
        State = DeviceMeasurementState.CheckingConnection;
        ApplyConnection(_service.State);
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += OnTimer;
        if (startTimer) _timer.Start();
    }

    public ObservableCollection<string> AvailablePorts { get; } = new();
    [ObservableProperty] private DeviceMeasurementState state;
    [ObservableProperty] private string? selectedPortName;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private double? heartRate;
    [ObservableProperty] private double? liveHeartRate;
    [ObservableProperty] private double? spo2;
    [ObservableProperty] private double? objectTemperature;
    [ObservableProperty] private double? ambientTemperature;
    [ObservableProperty] private bool selectHeartRate;
    [ObservableProperty] private bool selectSpo2;
    [ObservableProperty] private bool replaceHeartRate;
    [ObservableProperty] private bool replaceSpo2;
    [ObservableProperty] private bool? fingerDetected;
    [ObservableProperty] private bool? sensorOperational;
    [ObservableProperty] private bool? sensorConnected;
    [ObservableProperty] private bool? temperatureSensorOperational;
    [ObservableProperty] private bool? temperatureSensorConnected;
    [ObservableProperty] private bool isFresh;
    [ObservableProperty] private bool measurementValid;
    [ObservableProperty] private int? simulatedSystolicBloodPressure;
    [ObservableProperty] private int? simulatedDiastolicBloodPressure;
    [ObservableProperty] private string patientContext = "Patient context unavailable";
    [ObservableProperty] private string visitContext = "Prenatal visit context unavailable";
    [ObservableProperty] private string portStatusMessage = "Checking for available ports...";
    [ObservableProperty] private bool hasAvailablePorts;
    [ObservableProperty] private int heartRateSecondsRemaining;
    [ObservableProperty] private int heartRateElapsedSeconds;

    public const string SimulationDisclaimer =
        "Blood pressure is simulated demonstration data, not a sensor measurement or clinical result.";

    public string ConnectionIndicator => _service.State switch
    {
        Esp32ConnectionState.Connected => "Device connected",
        Esp32ConnectionState.Connecting => "Connecting...",
        _ => "Device disconnected"
    };
    public string FreshnessIndicator => IsCapturedForReview ? "Measurement ready" :
        _hasStaleReading ? "Reading expired. Please measure again." :
        IsFresh ? "Sensor update received" : "Waiting for sensor update";
    public string FingerIndicator => FingerDetected switch
    {
        true => "Finger detected",
        false => "Please place your finger on the sensor.",
        _ => "Place your finger on the sensor."
    };
    public string SensorIndicator => SensorConnected switch
    {
        false => "Sensor is unavailable. Please check the device.",
        true when SensorOperational == true => "Sensor ready",
        _ => "Checking sensor..."
    };
    public string TemperatureSensorIndicator => TemperatureSensorConnected switch
    {
        false => "Temperature sensor unavailable",
        true when TemperatureSensorOperational == true => "Temperature sensor ready",
        _ => "Checking temperature sensor..."
    };
    public string ValidityIndicator => MeasurementValid
        ? "Measurement ready for review"
        : State == DeviceMeasurementState.Error ? "Measurement could not be completed"
        : IsAcquiring ? "Measuring using ESP32..."
        : "Waiting for sensor readings...";
    public string LiveHeartRateStatus => LiveHeartRate.HasValue
        ? "Live reading (not captured)"
        : "Waiting for a live reading...";
    public int HeartRateSamplesCollected => _heartRateSamples.Count;
    public double HeartRateCollectionProgressPercent =>
        HeartRateElapsedSeconds / HeartRateCollectionDuration.TotalSeconds * 100d;
    public string HeartRateCollectionStatus => _heartRateCollectionStartedAt.HasValue
        ? $"Collecting heart-rate readings · {HeartRateSecondsRemaining} seconds remaining · {_heartRateSamples.Count} valid readings"
        : "Heart-rate collection starts when your finger is detected.";
    public string HeartRateResultDescription =>
        $"30-second average of {_heartRateSamples.Count} unique valid heart-rate results.";
    public string ReadingAssessment => State switch
    {
        DeviceMeasurementState.CheckingConnection => "Checking the device connection...",
        DeviceMeasurementState.Connecting => "Connecting to the ESP32...",
        DeviceMeasurementState.Preview => "Measurement ready for review. This is not a clinical assessment.",
        DeviceMeasurementState.Error => "The measurement stopped. Review the message below and try again.",
        DeviceMeasurementState.Disconnected => "The device is disconnected. Reconnect to continue.",
        DeviceMeasurementState.WaitingForFinger => "Place your finger on the sensor to begin.",
        DeviceMeasurementState.Acquiring when SensorConnected == true && SensorOperational == true
            => "Measuring using ESP32... Keep your finger still.",
        DeviceMeasurementState.Acquiring => "Waiting for the ESP32 sensor readings...",
        _ => "Ready to begin measurement."
    };
    public bool IsConnectionStageVisible => !_hasConnectedDuringDialog;
    public bool IsAcquisitionStageVisible => _hasConnectedDuringDialog &&
        State is not (DeviceMeasurementState.Preview or DeviceMeasurementState.Cancelled or DeviceMeasurementState.Confirmed);
    public bool IsPreviewStageVisible => State == DeviceMeasurementState.Preview;
    public bool IsAcquiring => State == DeviceMeasurementState.Acquiring;
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasSelectedPort => !string.IsNullOrWhiteSpace(SelectedPortName);
    public bool ShowAcquisitionRetry => IsAcquisitionStageVisible && State == DeviceMeasurementState.Error &&
        _service.State == Esp32ConnectionState.Connected;
    public bool ShowLivePreview => State is not (DeviceMeasurementState.Preview or DeviceMeasurementState.Confirmed or DeviceMeasurementState.Cancelled);
    public string EngineeringAssessment => IsCapturedForReview
        ? "Measurement ready for review"
        : _service.State != Esp32ConnectionState.Connected ? "Device disconnected. Please reconnect it."
        : _hasStaleReading ? "Reading expired. Please take a new measurement."
        : _heartRateInvalid || _spo2Invalid
            ? "Unable to get a complete reading. Please try again."
        : MeasurementValid && HeartRate.HasValue && Spo2.HasValue ? "Measurement ready for review"
        : "Waiting for measurement...";
    public string HeartRateStatus => MetricStatus(HeartRate, _heartRateInvalid,
        "Waiting for a complete reading...");
    public string Spo2Status => MetricStatus(Spo2, _spo2Invalid,
        "Waiting for a complete reading...");
    public string ObjectTemperatureStatus => DeviceStatus(ObjectTemperature, _objectTemperatureInvalid, TemperatureSensorConnected);
    public string AmbientTemperatureStatus => DeviceStatus(AmbientTemperature, _ambientTemperatureInvalid, TemperatureSensorConnected);
    public string TransferGuidance => _service.State != Esp32ConnectionState.Connected
        ? "Device disconnected. Please reconnect it."
        : _hasStaleReading ? "Reading expired. Please take a new measurement."
        : FingerDetected != true ? "Please place your finger on the sensor."
        : State != DeviceMeasurementState.Preview ? ReadingAssessment
        : CanConfirm ? "Transfer the available readings to the form, then save the form to record them."
        : "A valid heart-rate and blood-oxygen reading is required to transfer measurements.";
    public bool CanConfirm => State == DeviceMeasurementState.Preview && MeasurementValid &&
        CanTransferHeartRate && CanTransferSpo2;
    public bool IsDisconnected => _service.State == Esp32ConnectionState.Disconnected;
    public bool HasHeartRateReading => HeartRate.HasValue;
    public bool HasSpo2Reading => Spo2.HasValue;
    public bool HasExistingHeartRate { get; set; }
    public bool HasExistingSpo2 { get; set; }
    public bool CanTransferHeartRate => MeasurementValid && HeartRate.HasValue && !_heartRateInvalid;
    public bool CanTransferSpo2 => MeasurementValid && Spo2.HasValue && !_spo2Invalid;
    public int? TransferHeartRate => CanTransferHeartRate ? (int)Math.Round(HeartRate!.Value) : null;
    public decimal? TransferSpo2 => CanTransferSpo2 ? (decimal)Spo2!.Value : null;
    public decimal? TransferTemperatureCelsius => MeasurementValid && IsValidTemperature(ObjectTemperature)
        ? (decimal)ObjectTemperature!.Value
        : null;
    public int? TransferSystolicBloodPressure => MeasurementValid ? SimulatedSystolicBloodPressure : null;
    public int? TransferDiastolicBloodPressure => MeasurementValid ? SimulatedDiastolicBloodPressure : null;

    partial void OnSelectHeartRateChanged(bool value) => NotifyTransferEligibility();
    partial void OnSelectSpo2Changed(bool value) => NotifyTransferEligibility();
    partial void OnReplaceHeartRateChanged(bool value) => NotifyTransferEligibility();
    partial void OnReplaceSpo2Changed(bool value) => NotifyTransferEligibility();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasErrorMessage));
    partial void OnSelectedPortNameChanged(string? value) => OnPropertyChanged(nameof(HasSelectedPort));
    partial void OnStateChanged(DeviceMeasurementState value)
    {
        OnPropertyChanged(nameof(ReadingAssessment));
        OnPropertyChanged(nameof(IsAcquisitionStageVisible));
        OnPropertyChanged(nameof(IsPreviewStageVisible));
        OnPropertyChanged(nameof(IsAcquiring));
        OnPropertyChanged(nameof(ShowAcquisitionRetry));
        OnPropertyChanged(nameof(ShowLivePreview));
        NotifyTransferEligibility();
        SyncDisplayStatus(value);
    }

    public void BeginMeasurement()
    {
        if (_disposed || IsCapturedForReview) return;
        SimulatedMeasurements simulated = _simulationService.Generate();
        SimulatedSystolicBloodPressure = simulated.SystolicBloodPressure;
        SimulatedDiastolicBloodPressure = simulated.DiastolicBloodPressure;
        ClearCandidate();
        _attemptStarted = _now();
        _lastReading = null;
        _hasStaleReading = false;
        _heartRateInvalid = _spo2Invalid = _objectTemperatureInvalid = _ambientTemperatureInvalid = false;
        FingerDetected = null;
        SensorConnected = SensorOperational = TemperatureSensorConnected = TemperatureSensorOperational = null;
        _lastReadingSequence = null;
        _lastReadingUptimeMs = null;
        _lastHrSampleSequence = null;
        _heartRateSamples.Clear();
        _heartRateCollectionStartedAt = null;
        HeartRateSecondsRemaining = (int)HeartRateCollectionDuration.TotalSeconds;
        HeartRateElapsedSeconds = 0;
        OnPropertyChanged(nameof(HeartRateCollectionProgressPercent));
        ReplaceHeartRate = ReplaceSpo2 = false;
        _sessionActive = true;
        ErrorMessage = string.Empty;
        ApplyConnection(_service.State);
        if (_service.State != Esp32ConnectionState.Connected) State = DeviceMeasurementState.Disconnected;
    }

    [RelayCommand]
    private void RefreshPorts()
    {
        try
        {
            string? prior = SelectedPortName;
            AvailablePorts.Clear();
            foreach (string port in _ports()) AvailablePorts.Add(port);
            HasAvailablePorts = AvailablePorts.Count > 0;
            SelectedPortName = prior is not null && AvailablePorts.Contains(prior) ? prior : AvailablePorts.FirstOrDefault();
            PortStatusMessage = HasAvailablePorts
                ? $"{AvailablePorts.Count} serial port(s) found. Select the ESP32 port."
                : "No serial ports found. Connect the ESP32, then refresh the list.";
            ErrorMessage = string.Empty;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Device measurement port discovery failed; exceptionType={ex.GetType().FullName}");
            AvailablePorts.Clear();
            HasAvailablePorts = false;
            SelectedPortName = null;
            PortStatusMessage = "Could not check serial ports. Check the connection and refresh the list.";
            ErrorMessage = "Could not find the device port. Please refresh and try again.";
        }
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedPortName)) return;
        State = DeviceMeasurementState.Connecting;
        ErrorMessage = string.Empty;
        try
        {
            await _service.ConnectAsync(SelectedPortName);
            if (_service.State == Esp32ConnectionState.Connected)
                BeginMeasurement();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Device measurement connection failed; exceptionType={ex.GetType().FullName}");
            FailAcquisition("Could not connect to the device. Check the connection and try again.");
        }
    }

    public void Retry()
    {
        if (_disposed) return;
        if (IsCapturedForReview) ClearCandidate();
        BeginMeasurement();
    }
    public void Cancel() { ClearCandidate(); _sessionActive = false; State = DeviceMeasurementState.Cancelled; }
    public void Confirm() { if (CanConfirm) { State = DeviceMeasurementState.Confirmed; _sessionActive = false; } }

    public async Task ReturnDisplayToIdleAsync()
    {
        DeviceDisplayStatus status = IsMeasurementDeviceOperational
            ? DeviceDisplayStatus.Ready
            : DeviceDisplayStatus.Automatic;
        await SendDisplayStatusAsync(status);
    }

    public void CheckTimeout(DateTimeOffset? now = null)
    {
        if (!_sessionActive || IsCapturedForReview) return;
        var current = now ?? _now();
        if (_lastReading.HasValue && current - _lastReading.Value >= _staleTimeout)
        {
            FailAcquisition("Reading expired. Please take a new measurement.");
            _hasStaleReading = true;
            _lastReading = null;
            NotifyIndicators();
            return;
        }
        if (_heartRateCollectionStartedAt.HasValue &&
            current - _heartRateCollectionStartedAt.Value >= HeartRateCollectionDuration)
        {
            CompleteHeartRateCollection();
            return;
        }
        if (!_heartRateCollectionStartedAt.HasValue && _attemptStarted.HasValue &&
            current - _attemptStarted.Value >= _acquisitionTimeout)
        {
            FailAcquisition("No complete reading was received. Please try again.");
        }
        UpdateHeartRateCountdown();
        NotifyAssessment();
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _sessionActive = false;
        _timer.Stop(); _timer.Tick -= OnTimer;
        _service.ConnectionStateChanged -= OnConnectionChanged;
        _service.ReadingReceived -= OnReading;
        _service.PpgBatchReceived -= OnPpg;
        _service.SensorStatusReceived -= OnSensorStatus;
        _service.DeviceErrorReceived -= OnDeviceError;
        _service.CommunicationError -= OnCommunicationError;
        return ValueTask.CompletedTask;
    }

    private void OnTimer(object? sender, EventArgs e)
    {
        CheckTimeout();
        UpdateHeartRateCountdown();
        SyncDisplayStatus(State);
    }
    private void OnConnectionChanged(Esp32ConnectionState state) => _dispatch(() => ApplyConnection(state));
    private void ApplyConnection(Esp32ConnectionState state)
    {
        OnPropertyChanged(nameof(ConnectionIndicator));
        if (state == Esp32ConnectionState.Disconnected)
            _lastDisplayStatus = null;
        if (state == Esp32ConnectionState.Connected && !_hasConnectedDuringDialog)
        {
            _hasConnectedDuringDialog = true;
            OnPropertyChanged(nameof(IsConnectionStageVisible));
            OnPropertyChanged(nameof(IsAcquisitionStageVisible));
        }
        if (IsCapturedForReview)
        {
            if (state == Esp32ConnectionState.Connected)
                SyncDisplayStatus(State, force: true);
            OnPropertyChanged(nameof(IsDisconnected));
            NotifyIndicators();
            return;
        }
        if (state == Esp32ConnectionState.Disconnected)
        {
            FailAcquisition("Device disconnected. Please reconnect it.");
            State = DeviceMeasurementState.Disconnected;
            SensorConnected = false; TemperatureSensorConnected = false;
            OnPropertyChanged(nameof(SensorIndicator)); OnPropertyChanged(nameof(TemperatureSensorIndicator));
            NotifyIndicators();
            if (_sessionActive) State = DeviceMeasurementState.Disconnected;
        }
        else if (state == Esp32ConnectionState.Connected && _sessionActive)
            State = DeviceMeasurementState.WaitingForFinger;
        else if (state == Esp32ConnectionState.Connecting) State = DeviceMeasurementState.Connecting;
        OnPropertyChanged(nameof(IsDisconnected));
        NotifyAssessment();
    }

    private void OnPpg(PpgBatchMetadata data)
    {
        DateTimeOffset receivedAt = _now();
        _dispatch(() =>
    {
        if (!_sessionActive || !_attemptStarted.HasValue || receivedAt < _attemptStarted.Value) return;
        if (IsCapturedForReview)
        {
            if (data.SequenceGapCount == 0)
            {
                FingerDetected = data.FingerDetected;
                OnPropertyChanged(nameof(FingerIndicator));
                NotifyTransferEligibility();
            }
            return;
        }
        if (data.SequenceGapCount > 0)
        {
            FailAcquisition("Reading interrupted. Please keep your finger still and try again.");
            return;
        }
        bool fingerWasDetected = FingerDetected == true;
        FingerDetected = data.FingerDetected;
        OnPropertyChanged(nameof(FingerIndicator));
        if (!data.FingerDetected)
        {
            LiveHeartRate = null;
            OnPropertyChanged(nameof(LiveHeartRateStatus));
            if (MeasurementValid || fingerWasDetected)
                FailAcquisition("Finger not detected. Please place your finger on the sensor.");
            else
                State = DeviceMeasurementState.WaitingForFinger;
        }
        else if (State == DeviceMeasurementState.WaitingForFinger)
        {
            ErrorMessage = string.Empty;
            State = DeviceMeasurementState.Acquiring;
        }
        TryStartHeartRateCollection(receivedAt);
    });
    }

    private void OnReading(DeviceReadingMessage data)
    {
        DateTimeOffset receivedAt = _now();
        _dispatch(() =>
    {
        if (!_sessionActive || !_attemptStarted.HasValue || receivedAt < _attemptStarted.Value || State == DeviceMeasurementState.Preview) return;
        if (_service.State != Esp32ConnectionState.Connected)
        {
            FailAcquisition("Device disconnected. Please reconnect it.");
            return;
        }
        if (_lastReading.HasValue && receivedAt - _lastReading.Value >= _staleTimeout)
        {
            FailAcquisition("Reading expired. Please take a new measurement.");
            _hasStaleReading = true;
            NotifyIndicators();
            return;
        }
        if (_heartRateCollectionStartedAt.HasValue &&
            receivedAt - _heartRateCollectionStartedAt.Value >= HeartRateCollectionDuration)
        {
            CompleteHeartRateCollection();
            return;
        }
        if ((_lastReadingSequence.HasValue && data.Sequence <= _lastReadingSequence.Value) ||
            (_lastReadingUptimeMs.HasValue && data.UptimeMs <= _lastReadingUptimeMs.Value))
        {
            FailAcquisition("Unable to get a complete reading. Please try again.");
            return;
        }
        _lastReadingSequence = data.Sequence;
        _lastReadingUptimeMs = data.UptimeMs;
        _lastReading = receivedAt; IsFresh = true; _hasStaleReading = false;
        TryStartHeartRateCollection(receivedAt);
        _heartRateInvalid = !data.HeartRateValid || !data.HeartRate.HasValue || !double.IsFinite(data.HeartRate.Value);
        _spo2Invalid = !data.Spo2Valid || !data.Spo2.HasValue || !double.IsFinite(data.Spo2.Value);
        _heartRateInvalid |= data.HeartRate is <= 0;
        _spo2Invalid |= data.Spo2 is <= 0 or > 100;
        if (!_heartRateInvalid && FingerDetected == true && data.HeartRate > 0)
        {
            LiveHeartRate = data.HeartRate;
            OnPropertyChanged(nameof(LiveHeartRateStatus));
        }
        else if (_heartRateInvalid || FingerDetected != true)
        {
            LiveHeartRate = null;
            OnPropertyChanged(nameof(LiveHeartRateStatus));
        }
        bool objectTemperatureValid = data.TemperatureValid && IsValidTemperature(data.ObjectTempC);
        bool ambientTemperatureValid = data.TemperatureValid && IsValidTemperature(data.AmbientTempC);
        _objectTemperatureInvalid = !objectTemperatureValid;
        _ambientTemperatureInvalid = !ambientTemperatureValid;
        if (objectTemperatureValid)
        {
            _objectTemperatureInvalid = false;
            ObjectTemperature = data.ObjectTempC;
        }
        else
        {
            ObjectTemperature = null;
        }
        if (ambientTemperatureValid)
        {
            _ambientTemperatureInvalid = false;
            AmbientTemperature = data.AmbientTempC;
        }
        else
        {
            AmbientTemperature = null;
        }
        if (FingerDetected != true)
        {
            MeasurementValid = false;
            ErrorMessage = string.Empty;
            State = DeviceMeasurementState.WaitingForFinger;
            NotifyIndicators();
            return;
        }
        if (SensorConnected != true || SensorOperational != true)
        {
            MeasurementValid = false;
            if (SensorConnected == false || SensorOperational == false)
            {
                FailAcquisition("The sensor is not ready. Check its connection and try again.");
                return;
            }
            ErrorMessage = string.Empty;
            State = DeviceMeasurementState.Acquiring;
            NotifyIndicators();
            return;
        }
        // Preserve the existing SpO2 rule: retain a valid paired reading. HR is
        // collected independently and only once per firmware HR-result sequence.
        if (!_heartRateInvalid && !_spo2Invalid && !Spo2.HasValue)
        {
            Spo2 = data.Spo2;
            SelectSpo2 = true;
        }
        if (!_heartRateInvalid && data.HrSampleSequence is > 0 &&
            (!_lastHrSampleSequence.HasValue || data.HrSampleSequence.Value > _lastHrSampleSequence.Value))
        {
            _lastHrSampleSequence = data.HrSampleSequence;
            _heartRateSamples.Add(data.HeartRate!.Value);
            OnPropertyChanged(nameof(HeartRateSamplesCollected));
            OnPropertyChanged(nameof(HeartRateCollectionStatus));
            OnPropertyChanged(nameof(HeartRateResultDescription));
        }
        State = DeviceMeasurementState.Acquiring;
        NotifyIndicators(); NotifyAssessment();
    });
    }

    private void OnSensorStatus(DeviceSensorStatusMessage data)
    {
        DateTimeOffset receivedAt = _now();
        _dispatch(() =>
    {
        if (!_sessionActive || !_attemptStarted.HasValue || receivedAt < _attemptStarted.Value) return;
        SensorConnected = data.Max30102.Connected;
        SensorOperational = data.Max30102.Operational;
        TemperatureSensorConnected = data.Mlx90614.Connected;
        TemperatureSensorOperational = data.Mlx90614.Operational;
        if (SensorConnected == false || SensorOperational == false)
        {
            LiveHeartRate = null;
            FailAcquisition("Sensor is unavailable. Please check the device.");
        }
        TryStartHeartRateCollection(receivedAt);
        if (TemperatureSensorConnected == false || TemperatureSensorOperational == false)
        {
            ObjectTemperature = null; AmbientTemperature = null;
            _objectTemperatureInvalid = _ambientTemperatureInvalid = false;
        }
        OnPropertyChanged(nameof(SensorIndicator)); OnPropertyChanged(nameof(TemperatureSensorIndicator));
        NotifyIndicators(); NotifyAssessment();
    });
    }
    private void OnDeviceError(DeviceErrorMessage data)
    {
        DateTimeOffset receivedAt = _now();
        System.Diagnostics.Trace.WriteLine($"Device measurement reported a protocol error; code={data.Code}");
        _dispatch(() =>
        {
            if (data.Code is "MLX90614_INIT_FAILED" or "INVALID_TEMPERATURE")
            {
                if (!_attemptStarted.HasValue || receivedAt < _attemptStarted.Value ||
                    State is DeviceMeasurementState.Cancelled or DeviceMeasurementState.Confirmed)
                {
                    return;
                }

                TemperatureSensorConnected = false;
                TemperatureSensorOperational = false;
                ObjectTemperature = null;
                AmbientTemperature = null;
                _objectTemperatureInvalid = _ambientTemperatureInvalid = true;
                OnPropertyChanged(nameof(TemperatureSensorIndicator));
                NotifyIndicators();
                return;
            }

            if (_sessionActive && _attemptStarted.HasValue &&
                receivedAt >= _attemptStarted.Value && !IsCapturedForReview)
            {
                LiveHeartRate = null;
                FailAcquisition("The device reported a problem. Please check it and try again.");
            }
        });
    }
    private void OnCommunicationError(Esp32CommunicationError data)
    {
        DateTimeOffset receivedAt = _now();
        System.Diagnostics.Trace.WriteLine($"Device measurement communication error; code={data.Code}; exceptionType={data.Exception?.GetType().FullName ?? "none"}");
        _dispatch(() => { if (_sessionActive && _attemptStarted.HasValue && receivedAt >= _attemptStarted.Value && !IsCapturedForReview) { LiveHeartRate = null; FailAcquisition("Connection interrupted. Please reconnect the device and try again."); } });
    }

    private void ClearCandidate(bool clearQualityFlags = true)
    {
        HeartRate = null; LiveHeartRate = null; Spo2 = null; ObjectTemperature = null; AmbientTemperature = null;
        OnPropertyChanged(nameof(LiveHeartRateStatus));
        _lastReadingSequence = null; _lastReadingUptimeMs = null;
        _lastHrSampleSequence = null;
        _heartRateSamples.Clear();
        _heartRateCollectionStartedAt = null;
        HeartRateSecondsRemaining = (int)HeartRateCollectionDuration.TotalSeconds;
        HeartRateElapsedSeconds = 0;
        OnPropertyChanged(nameof(HeartRateCollectionProgressPercent));
        OnPropertyChanged(nameof(HeartRateSamplesCollected));
        OnPropertyChanged(nameof(HeartRateCollectionStatus));
        if (clearQualityFlags)
        {
            _heartRateInvalid = _spo2Invalid = _objectTemperatureInvalid = _ambientTemperatureInvalid = false;
            _hasStaleReading = false;
        }
        MeasurementValid = false; SelectHeartRate = false; SelectSpo2 = false;
        IsFresh = false; OnPropertyChanged(nameof(CanConfirm)); NotifyIndicators();
    }

    private void FailAcquisition(string reason)
    {
        if (IsCapturedForReview) return;
        _sessionActive = false;
        ClearCandidate(clearQualityFlags: false);
        State = DeviceMeasurementState.Error;
        ErrorMessage = reason;
        NotifyTransferEligibility();
    }

    private void TryStartHeartRateCollection(DateTimeOffset startedAt)
    {
        if (!_sessionActive || _heartRateCollectionStartedAt.HasValue ||
            FingerDetected != true || SensorConnected != true || SensorOperational != true)
        {
            return;
        }

        _heartRateCollectionStartedAt = startedAt;
        HeartRateSecondsRemaining = (int)HeartRateCollectionDuration.TotalSeconds;
        HeartRateElapsedSeconds = 0;
        OnPropertyChanged(nameof(HeartRateCollectionStatus));
    }

    private void UpdateHeartRateCountdown()
    {
        if (!_heartRateCollectionStartedAt.HasValue) return;
        TimeSpan elapsed = _now() - _heartRateCollectionStartedAt.Value;
        int remaining = Math.Max(0, (int)Math.Ceiling((HeartRateCollectionDuration - elapsed).TotalSeconds));
        int elapsedSeconds = Math.Clamp((int)elapsed.TotalSeconds,
            0, (int)HeartRateCollectionDuration.TotalSeconds);
        bool elapsedChanged = HeartRateElapsedSeconds != elapsedSeconds;
        HeartRateElapsedSeconds = elapsedSeconds;
        if (HeartRateSecondsRemaining == remaining && !elapsedChanged) return;
        HeartRateSecondsRemaining = remaining;
        OnPropertyChanged(nameof(HeartRateCollectionProgressPercent));
        OnPropertyChanged(nameof(HeartRateCollectionStatus));
    }

    private void CompleteHeartRateCollection()
    {
        if (!_sessionActive) return;
        _sessionActive = false;
        if (_heartRateSamples.Count == 0)
        {
            ClearCandidate(clearQualityFlags: false);
            State = DeviceMeasurementState.Error;
            ErrorMessage = "No valid heart-rate results were received. Please try again.";
            NotifyIndicators();
            return;
        }

        if (!Spo2.HasValue)
        {
            ClearCandidate(clearQualityFlags: false);
            State = DeviceMeasurementState.Error;
            ErrorMessage = "A complete blood oxygen reading was not received. Please try again.";
            NotifyIndicators();
            return;
        }

        HeartRate = Math.Round(_heartRateSamples.Average(), MidpointRounding.AwayFromZero);
        _heartRateInvalid = false;
        MeasurementValid = true;
        SelectHeartRate = SelectSpo2 = true;
        ErrorMessage = string.Empty;
        HeartRateSecondsRemaining = 0;
        HeartRateElapsedSeconds = (int)HeartRateCollectionDuration.TotalSeconds;
        OnPropertyChanged(nameof(HeartRateCollectionProgressPercent));
        State = DeviceMeasurementState.Preview;
        NotifyIndicators();
    }
    private void NotifyIndicators()
    {
        OnPropertyChanged(nameof(FreshnessIndicator)); OnPropertyChanged(nameof(ValidityIndicator));
        OnPropertyChanged(nameof(ReadingAssessment));
        OnPropertyChanged(nameof(FingerIndicator)); OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(HasHeartRateReading)); OnPropertyChanged(nameof(HasSpo2Reading));
        OnPropertyChanged(nameof(IsDisconnected));
        OnPropertyChanged(nameof(HeartRateStatus)); OnPropertyChanged(nameof(Spo2Status));
        OnPropertyChanged(nameof(ObjectTemperatureStatus)); OnPropertyChanged(nameof(AmbientTemperatureStatus));
        NotifyTransferEligibility();
        NotifyAssessment();
        OnPropertyChanged(nameof(TransferGuidance));
    }

    private void NotifyTransferEligibility()
    {
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(TransferHeartRate));
        OnPropertyChanged(nameof(TransferSpo2));
        OnPropertyChanged(nameof(CanTransferHeartRate)); OnPropertyChanged(nameof(CanTransferSpo2));
        OnPropertyChanged(nameof(TransferTemperatureCelsius));
        OnPropertyChanged(nameof(TransferSystolicBloodPressure));
        OnPropertyChanged(nameof(TransferDiastolicBloodPressure));
        OnPropertyChanged(nameof(TransferGuidance));
        OnPropertyChanged(nameof(CanConfirm));
    }

    private void NotifyAssessment() => OnPropertyChanged(nameof(EngineeringAssessment));

    private static bool IsValidTemperature(double? value) =>
        value.HasValue && double.IsFinite(value.Value) &&
        value.Value > -70 && value.Value < 380;

    private bool IsMeasurementDeviceOperational =>
        _service.State == Esp32ConnectionState.Connected &&
        SensorConnected == true && SensorOperational == true;

    private void SyncDisplayStatus(DeviceMeasurementState state, bool force = false)
    {
        DeviceDisplayStatus? desired = state switch
        {
            DeviceMeasurementState.WaitingForFinger => DeviceDisplayStatus.Ready,
            DeviceMeasurementState.Acquiring => DeviceDisplayStatus.Reading,
            DeviceMeasurementState.Preview => DeviceDisplayStatus.Preview,
            DeviceMeasurementState.Error => IsMeasurementDeviceOperational
                ? DeviceDisplayStatus.Ready
                : DeviceDisplayStatus.Automatic,
            DeviceMeasurementState.Disconnected => null,
            _ => null
        };

        if (!desired.HasValue)
            return;

        if (_service.State != Esp32ConnectionState.Connected)
        {
            _lastDisplayStatus = null;
            return;
        }

        DateTimeOffset now = _now();
        if (!force && _lastDisplayStatus == desired &&
            now - _lastDisplayStatusSentAt < DisplayStatusHeartbeat)
        {
            return;
        }

        _lastDisplayStatus = desired;
        _lastDisplayStatusSentAt = now;
        _ = SendDisplayStatusAsync(desired.Value);
    }

    private async Task SendDisplayStatusAsync(DeviceDisplayStatus status)
    {
        try
        {
            await _service.SetDisplayStatusAsync(status).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.WriteLine(
                $"Device display status update failed ({status}); exceptionType={exception.GetType().FullName}");
        }
    }

    private string DeviceStatus(double? value, bool invalid, bool? sensorConnected)
    {
        if (_hasStaleReading) return "Reading expired";
        if (sensorConnected == false) return "Sensor unavailable. Please check the device.";
        if (value.HasValue) return "Device-provided · Available";
        if (invalid) return "Unable to get a reading";
        return "No reading available";
    }

    private string MetricStatus(double? capturedValue, bool invalid, string partialStatus)
    {
        if (capturedValue.HasValue && MeasurementValid) return "Device reading ready";
        if (IsCapturedForReview) return "Device reading ready";
        if (capturedValue.HasValue && IsCapturedForReview)
            return "Device-provided · captured; technically eligible";
        if (_hasStaleReading) return "Stale";
        if (SensorConnected == false || SensorOperational == false) return "Sensor unavailable";
        if (capturedValue.HasValue && MeasurementValid) return "Device-provided · captured; technically eligible";
        if (invalid) return "Invalid or missing in latest message";
        if (IsFresh) return $"Device-provided · {partialStatus}";
        return "Missing";
    }
}
