namespace MaternityManagementSystem.Models.Device;

public abstract record Esp32DeviceMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs);

public sealed record DeviceInfoMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    string FirmwareVersion,
    string Board,
    string ProtocolVersion,
    IReadOnlyList<string> Capabilities)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record DeviceReadyMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    bool Max30102,
    bool Mlx90614,
    bool Oled)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record DeviceReadingMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    double? HeartRate,
    bool HeartRateValid,
    ulong? HrSampleSequence,
    double? Spo2,
    bool Spo2Valid,
    double? ObjectTempC,
    double? AmbientTempC,
    bool TemperatureValid)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record PpgBatchMetadata(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    ulong BatchSequence,
    ulong FirstSampleSequence,
    ulong LastSampleSequence,
    ulong FirstSampleUptimeMs,
    uint SamplePeriodUs,
    int SampleCount,
    int SequenceGapCount,
    bool FingerDetected)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record DeviceSensorStatus(
    bool Connected,
    bool Operational,
    bool? InitializationCallReturned = null,
    bool? UpdateAttempted = null);

public sealed record DeviceSensorStatusMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    DeviceSensorStatus Max30102,
    DeviceSensorStatus Mlx90614,
    DeviceSensorStatus Oled)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record DeviceErrorMessage(
    string DeviceId,
    ulong Sequence,
    ulong UptimeMs,
    string Code,
    string Description,
    bool Recoverable)
    : Esp32DeviceMessage(DeviceId, Sequence, UptimeMs);

public sealed record UnknownDeviceMessage(string MessageType)
    : Esp32DeviceMessage(string.Empty, 0, 0);

public sealed record Esp32ProtocolError(
    string Code,
    string Description,
    string? MessageType = null);

public sealed record Esp32ParseResult(
    Esp32DeviceMessage? Message,
    Esp32ProtocolError? Error)
{
    public bool Succeeded => Message is not null && Error is null;
}
