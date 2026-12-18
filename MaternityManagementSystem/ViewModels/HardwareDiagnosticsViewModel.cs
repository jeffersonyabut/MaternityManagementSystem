using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MaternityManagementSystem.Models.Device;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.ViewModels;

public partial class HardwareDiagnosticsViewModel : ObservableObject, IAsyncDisposable
{
    public static readonly TimeSpan DefaultReadingStaleTimeout =
        TimeSpan.FromSeconds(6);

    private readonly IEsp32SerialService _serialService;
    private readonly Func<IReadOnlyList<string>> _portProvider;
    private readonly Action<Action> _dispatchToUi;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeSpan _readingStaleTimeout;
    private readonly DispatcherTimer? _staleTimer;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly string _traceId = Guid.NewGuid().ToString("N")[..8];
    private int _disposed;

    public HardwareDiagnosticsViewModel(
        IEsp32SerialService serialService,
        Func<IReadOnlyList<string>> portProvider,
        Action<Action> dispatchToUi,
        Func<DateTimeOffset>? utcNow = null,
        TimeSpan? readingStaleTimeout = null,
        bool startStaleTimer = true)
    {
        ArgumentNullException.ThrowIfNull(serialService);
        ArgumentNullException.ThrowIfNull(portProvider);
        ArgumentNullException.ThrowIfNull(dispatchToUi);

        _serialService = serialService;
        _portProvider = portProvider;
        _dispatchToUi = dispatchToUi;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _readingStaleTimeout = readingStaleTimeout ?? DefaultReadingStaleTimeout;
        if (_readingStaleTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(readingStaleTimeout));
        }

        SubscribeToSerialEvents();
        RefreshPorts();
        if (_serialService.SelectedPortName is { } selectedPortName)
        {
            SelectedPortName = selectedPortName;
        }
        ApplyConnectionState(_serialService.State);

        if (startStaleTimer)
        {
            _staleTimer = new DispatcherTimer(
                DispatcherPriority.Background,
                Dispatcher.CurrentDispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _staleTimer.Tick += StaleTimer_Tick;
            _staleTimer.Start();
        }
    }

    public ObservableCollection<string> AvailablePorts { get; } = new();

    [ObservableProperty]
    private string? selectedPortName;

    [ObservableProperty]
    private Esp32ConnectionState connectionState = Esp32ConnectionState.Disconnected;

    [ObservableProperty]
    private string connectionErrorMessage = string.Empty;

    [ObservableProperty]
    private string deviceId = "Not reported";

    [ObservableProperty]
    private string firmwareVersion = "Not reported";

    [ObservableProperty]
    private string boardInformation = "Not reported";

    [ObservableProperty]
    private string protocolVersion = "Not reported";

    [ObservableProperty]
    private string deviceReadiness = "Unknown";

    [ObservableProperty]
    private double? heartRate;

    [ObservableProperty]
    private bool heartRateValid;

    [ObservableProperty]
    private double? spo2;

    [ObservableProperty]
    private bool spo2Valid;

    [ObservableProperty]
    private double? objectTempC;

    [ObservableProperty]
    private double? ambientTempC;

    [ObservableProperty]
    private bool temperatureValid;

    [ObservableProperty]
    private bool? fingerDetected;

    [ObservableProperty]
    private bool isReadingStale;

    [ObservableProperty]
    private DateTimeOffset? lastReadingReceivedAt;

    [ObservableProperty]
    private DateTimeOffset? lastMessageReceivedAt;

    [ObservableProperty]
    private string lastMessageType = "None";

    [ObservableProperty]
    private ulong? latestDeviceSequence;

    [ObservableProperty]
    private ulong? latestPpgBatchSequence;

    [ObservableProperty]
    private int? latestPpgSampleCount;

    [ObservableProperty]
    private int? latestPpgSequenceGapCount;

    [ObservableProperty]
    private string latestCommunicationError = string.Empty;

    [ObservableProperty]
    private string max30102Status = "Unknown";

    [ObservableProperty]
    private string mlx90614Status = "Unknown";

    [ObservableProperty]
    private string oledStatus = "Unknown";

    public int BaudRate => Esp32SerialService.BaudRate;

    public bool CanConnect =>
        ConnectionState == Esp32ConnectionState.Disconnected &&
        !string.IsNullOrWhiteSpace(SelectedPortName);

    public bool CanDisconnect =>
        ConnectionState != Esp32ConnectionState.Disconnected;

    public string ConnectionStatusText => ConnectionState switch
    {
        Esp32ConnectionState.Connecting => $"Connecting to {SelectedPortName ?? "device"}",
        Esp32ConnectionState.Connected => $"Connected · {SelectedPortName}",
        _ => "Disconnected"
    };

    public string HeartRateDisplay =>
        IsReadingStale || !HeartRateValid || !HeartRate.HasValue || FingerDetected == false
            ? "--"
            : HeartRate.Value.ToString("0", System.Globalization.CultureInfo.CurrentCulture);

    public string Spo2Display =>
        IsReadingStale || !Spo2Valid || !Spo2.HasValue || FingerDetected == false
            ? "--"
            : Spo2.Value.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);

    public string ObjectTemperatureDisplay =>
        IsReadingStale || !TemperatureValid || !ObjectTempC.HasValue
            ? "--"
            : ObjectTempC.Value.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);

    public string AmbientTemperatureDisplay =>
        IsReadingStale || !TemperatureValid || !AmbientTempC.HasValue
            ? "--"
            : AmbientTempC.Value.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);

    public string FingerStatusText => FingerDetected switch
    {
        true => "Finger detected",
        false => "No finger detected",
        _ => "Not reported"
    };

    public string ReadingStatusText => ConnectionState != Esp32ConnectionState.Connected
        ? ConnectionStatusText
        : IsReadingStale
            ? "Reading is stale"
            : LastReadingReceivedAt.HasValue
                ? "Live device reading"
                : "Waiting for a reading";

    public string LastMessageReceivedDisplay => LastMessageReceivedAt.HasValue
        ? LastMessageReceivedAt.Value.ToLocalTime().ToString(
            "yyyy-MM-dd HH:mm:ss",
            System.Globalization.CultureInfo.CurrentCulture)
        : "Not received";

    public string LatestDeviceSequenceDisplay =>
        LatestDeviceSequence?.ToString(
            System.Globalization.CultureInfo.CurrentCulture) ?? "--";

    public string LatestPpgBatchDisplay => LatestPpgBatchSequence.HasValue
        ? $"{LatestPpgBatchSequence.Value} · {LatestPpgSampleCount ?? 0} samples · {LatestPpgSequenceGapCount ?? 0} gaps"
        : "--";

    [RelayCommand]
    private void RefreshPorts()
    {
        try
        {
            string? previousSelection = SelectedPortName;
            IReadOnlyList<string> ports = _portProvider();
            AvailablePorts.Clear();
            foreach (string port in ports)
            {
                AvailablePorts.Add(port);
            }

            SelectedPortName = previousSelection is not null &&
                AvailablePorts.Contains(previousSelection)
                    ? previousSelection
                    : AvailablePorts.FirstOrDefault();
            ConnectionErrorMessage = string.Empty;
        }
        catch (Exception exception)
        {
            AvailablePorts.Clear();
            SelectedPortName = null;
            TraceLifecycle("serial port discovery failed", exception: exception);
            ConnectionErrorMessage = "Could not discover serial ports. Check the device connection and try again.";
        }
    }

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        if (!CanConnect || SelectedPortName is null || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ConnectionErrorMessage = string.Empty;
        TraceLifecycle("connect command started", SelectedPortName);
        ResetDeviceSession("Unknown");
        ConnectionState = Esp32ConnectionState.Connecting;
        DeviceReadiness = "Unknown";
        try
        {
            await _serialService.ConnectAsync(
                SelectedPortName,
                _lifetimeCancellation.Token);
            TraceLifecycle("connect command completed", SelectedPortName);
        }
        catch (Exception exception)
        {
            TraceLifecycle(
                "connect command failed",
                SelectedPortName,
                exception,
                $"lifetimeCancellationRequested={_lifetimeCancellation.IsCancellationRequested}");
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            ApplyConnectionState(Esp32ConnectionState.Disconnected);
            ConnectionErrorMessage = DescribeConnectionFailure(exception);
            LatestCommunicationError = "Connection failed. Check the selected port and try again.";
            OnPropertyChanged(nameof(ConnectionStatusText));
        }
    }

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync()
    {
        if (!CanDisconnect)
        {
            return;
        }

        try
        {
            TraceLifecycle("disconnect command started", _serialService.SelectedPortName);
            await _serialService.DisconnectAsync();
            TraceLifecycle("disconnect command completed", _serialService.SelectedPortName);
        }
        catch (Exception exception)
        {
            TraceLifecycle("disconnect command failed", _serialService.SelectedPortName, exception);
            LatestCommunicationError = "Disconnect failed. Check the device connection before continuing.";
        }
        finally
        {
            ApplyConnectionState(Esp32ConnectionState.Disconnected);
        }
    }

    public void CheckForStaleReading(DateTimeOffset? now = null)
    {
        if (IsReadingStale || !LastReadingReceivedAt.HasValue ||
            ConnectionState != Esp32ConnectionState.Connected)
        {
            return;
        }

        if ((now ?? _utcNow()) - LastReadingReceivedAt.Value < _readingStaleTimeout)
        {
            return;
        }

        ClearMeasurements(clearFinger: true);
        IsReadingStale = true;
        NotifyMeasurementPresentationChanged();
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            TraceLifecycle("duplicate ViewModel disposal ignored", _serialService.SelectedPortName);
            return ValueTask.CompletedTask;
        }

        TraceLifecycle("ViewModel disposal started", _serialService.SelectedPortName);
        _lifetimeCancellation.Cancel();
        TraceLifecycle("ViewModel lifetime cancellation requested", _serialService.SelectedPortName);
        if (_staleTimer is not null)
        {
            _staleTimer.Stop();
            _staleTimer.Tick -= StaleTimer_Tick;
        }

        UnsubscribeFromSerialEvents();
        TraceLifecycle("serial event handlers unsubscribed", _serialService.SelectedPortName);
        _lifetimeCancellation.Dispose();
        return ValueTask.CompletedTask;
    }

    private void SubscribeToSerialEvents()
    {
        _serialService.ConnectionStateChanged += SerialService_ConnectionStateChanged;
        _serialService.DeviceInfoReceived += SerialService_DeviceInfoReceived;
        _serialService.ReadyReceived += SerialService_ReadyReceived;
        _serialService.ReadingReceived += SerialService_ReadingReceived;
        _serialService.PpgBatchReceived += SerialService_PpgBatchReceived;
        _serialService.SensorStatusReceived += SerialService_SensorStatusReceived;
        _serialService.DeviceErrorReceived += SerialService_DeviceErrorReceived;
        _serialService.UnknownMessageReceived += SerialService_UnknownMessageReceived;
        _serialService.CommunicationError += SerialService_CommunicationError;
    }

    private void UnsubscribeFromSerialEvents()
    {
        _serialService.ConnectionStateChanged -= SerialService_ConnectionStateChanged;
        _serialService.DeviceInfoReceived -= SerialService_DeviceInfoReceived;
        _serialService.ReadyReceived -= SerialService_ReadyReceived;
        _serialService.ReadingReceived -= SerialService_ReadingReceived;
        _serialService.PpgBatchReceived -= SerialService_PpgBatchReceived;
        _serialService.SensorStatusReceived -= SerialService_SensorStatusReceived;
        _serialService.DeviceErrorReceived -= SerialService_DeviceErrorReceived;
        _serialService.UnknownMessageReceived -= SerialService_UnknownMessageReceived;
        _serialService.CommunicationError -= SerialService_CommunicationError;
    }

    private void SerialService_ConnectionStateChanged(Esp32ConnectionState state) =>
        Dispatch(() => ApplyConnectionState(state));

    private void SerialService_DeviceInfoReceived(DeviceInfoMessage message) =>
        Dispatch(() =>
        {
            RecordMessage("device_info", message);
            DeviceId = message.DeviceId;
            FirmwareVersion = message.FirmwareVersion;
            BoardInformation = message.Board;
            ProtocolVersion = message.ProtocolVersion;
        });

    private void SerialService_ReadyReceived(DeviceReadyMessage message) =>
        Dispatch(() =>
        {
            RecordMessage("ready", message);
            DeviceReadiness = message.Max30102 && message.Mlx90614 && message.Oled
                ? "Sensors reported ready; OLED output unverified"
                : "One or more sensors not ready";
        });

    private void SerialService_ReadingReceived(DeviceReadingMessage message) =>
        Dispatch(() =>
        {
            RecordMessage("reading", message);
            LastReadingReceivedAt = _utcNow();
            IsReadingStale = false;

            HeartRateValid = message.HeartRateValid && message.HeartRate.HasValue &&
                FingerDetected != false;
            HeartRate = HeartRateValid ? message.HeartRate : null;
            Spo2Valid = message.Spo2Valid && message.Spo2.HasValue &&
                FingerDetected != false;
            Spo2 = Spo2Valid ? message.Spo2 : null;
            TemperatureValid = message.TemperatureValid &&
                message.ObjectTempC.HasValue && message.AmbientTempC.HasValue;
            ObjectTempC = TemperatureValid ? message.ObjectTempC : null;
            AmbientTempC = TemperatureValid ? message.AmbientTempC : null;
            NotifyMeasurementPresentationChanged();
        });

    private void SerialService_PpgBatchReceived(PpgBatchMetadata message) =>
        Dispatch(() =>
        {
            RecordMessage("ppg_batch", message);
            LatestPpgBatchSequence = message.BatchSequence;
            LatestPpgSampleCount = message.SampleCount;
            LatestPpgSequenceGapCount = message.SequenceGapCount;
            FingerDetected = message.FingerDetected;
            if (!message.FingerDetected)
            {
                HeartRate = null;
                HeartRateValid = false;
                Spo2 = null;
                Spo2Valid = false;
                NotifyMeasurementPresentationChanged();
            }
        });

    private void SerialService_SensorStatusReceived(DeviceSensorStatusMessage message) =>
        Dispatch(() =>
        {
            RecordMessage("sensor_status", message);
            Max30102Status = MapSensorStatus(message.Max30102);
            Mlx90614Status = MapSensorStatus(message.Mlx90614);
            OledStatus = MapOledStatus(message.Oled);

            if (!message.Max30102.Connected || !message.Max30102.Operational)
            {
                ClearPulseMeasurements(clearFinger: true);
            }

            if (!message.Mlx90614.Connected || !message.Mlx90614.Operational)
            {
                ObjectTempC = null;
                AmbientTempC = null;
                TemperatureValid = false;
            }

            NotifyMeasurementPresentationChanged();
        });

    private void SerialService_DeviceErrorReceived(DeviceErrorMessage message) =>
        Dispatch(() =>
        {
            RecordMessage("error", message);
            LatestCommunicationError = "The device reported a communication problem. Check the device and try again.";
        });

    private void SerialService_UnknownMessageReceived(UnknownDeviceMessage message) =>
        Dispatch(() =>
        {
            LastMessageReceivedAt = _utcNow();
            LastMessageType = message.MessageType;
            LatestCommunicationError = "The device sent an unsupported message. Check its firmware configuration.";
        });

    private void SerialService_CommunicationError(Esp32CommunicationError error) =>
        Dispatch(() => LatestCommunicationError = FormatCommunicationError(error));

    internal static string FormatCommunicationError(Esp32CommunicationError error)
    {
        string safeCode = new(error.Code
            .Where(character => char.IsAsciiLetterOrDigit(character) ||
                character is '_' or '-')
            .Take(40)
            .ToArray());
        return string.IsNullOrEmpty(safeCode)
            ? "Device communication failed. Check the connection and try again."
            : $"{safeCode}: Device communication failed. Check the connection and try again.";
    }

    private void TraceLifecycle(
        string eventName,
        string? portName = null,
        Exception? exception = null,
        string? detail = null)
    {
        string message =
            $"[{DateTimeOffset.UtcNow:O}] [ESP32-VM {_traceId}] {eventName}; " +
            $"port={portName ?? "<none>"}; connectionState={ConnectionState}; " +
            $"thread={Environment.CurrentManagedThreadId}; detail={detail ?? "<none>"}";
        if (exception is not null)
        {
            message += $"; exceptionType={exception.GetType().FullName}";
        }

        System.Diagnostics.Trace.WriteLine(message);
    }

    private void RecordMessage(string messageType, Esp32DeviceMessage message)
    {
        LastMessageReceivedAt = _utcNow();
        LastMessageType = messageType;
        LatestDeviceSequence = message.Sequence;
    }

    private void ApplyConnectionState(Esp32ConnectionState state)
    {
        if (ConnectionState == state)
        {
            return;
        }

        ConnectionState = state;
        if (state == Esp32ConnectionState.Connecting)
        {
            ResetDeviceSession("Unknown");
        }
        else if (state == Esp32ConnectionState.Disconnected)
        {
            DeviceReadiness = "Disconnected";
            Max30102Status = "Disconnected";
            Mlx90614Status = "Disconnected";
            OledStatus = "Disconnected";
            IsReadingStale = false;
            ClearMeasurements(clearFinger: true);
            NotifyMeasurementPresentationChanged();
        }

    }

    private void ResetDeviceSession(string sensorState)
    {
        DeviceId = "Not reported";
        FirmwareVersion = "Not reported";
        BoardInformation = "Not reported";
        ProtocolVersion = "Not reported";
        DeviceReadiness = ConnectionState == Esp32ConnectionState.Disconnected
            ? "Disconnected"
            : "Unknown";
        Max30102Status = sensorState;
        Mlx90614Status = sensorState;
        OledStatus = sensorState;
        LastReadingReceivedAt = null;
        LastMessageReceivedAt = null;
        LastMessageType = "None";
        LatestDeviceSequence = null;
        LatestPpgBatchSequence = null;
        LatestPpgSampleCount = null;
        LatestPpgSequenceGapCount = null;
        IsReadingStale = false;
        ClearMeasurements(clearFinger: true);
        NotifyMeasurementPresentationChanged();
    }

    private void ClearMeasurements(bool clearFinger)
    {
        ClearPulseMeasurements(clearFinger);
        ObjectTempC = null;
        AmbientTempC = null;
        TemperatureValid = false;
    }

    private void ClearPulseMeasurements(bool clearFinger)
    {
        HeartRate = null;
        HeartRateValid = false;
        Spo2 = null;
        Spo2Valid = false;
        if (clearFinger)
        {
            FingerDetected = null;
        }
    }

    private void NotifyMeasurementPresentationChanged()
    {
        OnPropertyChanged(nameof(HeartRateDisplay));
        OnPropertyChanged(nameof(Spo2Display));
        OnPropertyChanged(nameof(ObjectTemperatureDisplay));
        OnPropertyChanged(nameof(AmbientTemperatureDisplay));
        OnPropertyChanged(nameof(FingerStatusText));
        OnPropertyChanged(nameof(ReadingStatusText));
    }

    private static string MapSensorStatus(DeviceSensorStatus status)
    {
        if (!status.Connected)
        {
            return "Disconnected";
        }

        return status.Operational
            ? "Connected and operational"
            : "Connected, not operational";
    }

    private static string MapOledStatus(DeviceSensorStatus status)
    {
        bool hasInitializationDetails = status.InitializationCallReturned.HasValue ||
                                        status.UpdateAttempted.HasValue;
        if (!status.Connected)
        {
            return hasInitializationDetails
                ? "No I²C acknowledgment"
                : "Disconnected";
        }

        if (hasInitializationDetails)
        {
            string initialization = status.InitializationCallReturned == true
                ? "begin returned"
                : "begin not confirmed";
            string update = status.UpdateAttempted == true
                ? "update attempted"
                : "update not attempted";
            return $"ACK; {initialization}; {update}; pixels unverified";
        }

        return MapSensorStatus(status);
    }

    internal static string DescribeConnectionFailure(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "Access to the selected COM port was denied. Close other serial monitors and try again.",
        IOException => "The selected COM port could not be opened or has been disconnected.",
        ArgumentException => "Select an available COM port and try again.",
        _ => "Connection failed. Check the selected port and try again."
    };

    private void Dispatch(Action action)
    {
        _dispatchToUi(() =>
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                action();
            }
        });
    }

    private void StaleTimer_Tick(object? sender, EventArgs e) =>
        CheckForStaleReading();

    partial void OnSelectedPortNameChanged(string? value)
    {
        OnPropertyChanged(nameof(CanConnect));
        ConnectCommand.NotifyCanExecuteChanged();
    }

    partial void OnConnectionStateChanged(Esp32ConnectionState value)
    {
        OnPropertyChanged(nameof(ConnectionStatusText));
        OnPropertyChanged(nameof(ReadingStatusText));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanDisconnect));
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
    }

    partial void OnHeartRateChanged(double? value) =>
        OnPropertyChanged(nameof(HeartRateDisplay));

    partial void OnHeartRateValidChanged(bool value) =>
        OnPropertyChanged(nameof(HeartRateDisplay));

    partial void OnSpo2Changed(double? value) =>
        OnPropertyChanged(nameof(Spo2Display));

    partial void OnSpo2ValidChanged(bool value) =>
        OnPropertyChanged(nameof(Spo2Display));

    partial void OnObjectTempCChanged(double? value) =>
        OnPropertyChanged(nameof(ObjectTemperatureDisplay));

    partial void OnAmbientTempCChanged(double? value) =>
        OnPropertyChanged(nameof(AmbientTemperatureDisplay));

    partial void OnTemperatureValidChanged(bool value)
    {
        OnPropertyChanged(nameof(ObjectTemperatureDisplay));
        OnPropertyChanged(nameof(AmbientTemperatureDisplay));
    }

    partial void OnFingerDetectedChanged(bool? value)
    {
        OnPropertyChanged(nameof(FingerStatusText));
        OnPropertyChanged(nameof(HeartRateDisplay));
        OnPropertyChanged(nameof(Spo2Display));
    }

    partial void OnIsReadingStaleChanged(bool value)
    {
        OnPropertyChanged(nameof(HeartRateDisplay));
        OnPropertyChanged(nameof(Spo2Display));
        OnPropertyChanged(nameof(ObjectTemperatureDisplay));
        OnPropertyChanged(nameof(AmbientTemperatureDisplay));
        OnPropertyChanged(nameof(ReadingStatusText));
    }

    partial void OnLastMessageReceivedAtChanged(DateTimeOffset? value) =>
        OnPropertyChanged(nameof(LastMessageReceivedDisplay));

    partial void OnLatestDeviceSequenceChanged(ulong? value) =>
        OnPropertyChanged(nameof(LatestDeviceSequenceDisplay));

    partial void OnLatestPpgBatchSequenceChanged(ulong? value) =>
        OnPropertyChanged(nameof(LatestPpgBatchDisplay));

    partial void OnLatestPpgSampleCountChanged(int? value) =>
        OnPropertyChanged(nameof(LatestPpgBatchDisplay));

    partial void OnLatestPpgSequenceGapCountChanged(int? value) =>
        OnPropertyChanged(nameof(LatestPpgBatchDisplay));
}
