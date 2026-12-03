using MaternityManagementSystem.Models.Device;

namespace MaternityManagementSystem.Services;

public enum DeviceDisplayStatus
{
    Ready,
    Reading,
    Preview,
    Automatic
}

public interface IEsp32SerialService : IAsyncDisposable
{
    Esp32ConnectionState State { get; }
    string? SelectedPortName { get; }

    event Action<Esp32ConnectionState>? ConnectionStateChanged;
    event Action<DeviceInfoMessage>? DeviceInfoReceived;
    event Action<DeviceReadyMessage>? ReadyReceived;
    event Action<DeviceReadingMessage>? ReadingReceived;
    event Action<PpgBatchMetadata>? PpgBatchReceived;
    event Action<DeviceSensorStatusMessage>? SensorStatusReceived;
    event Action<DeviceErrorMessage>? DeviceErrorReceived;
    event Action<UnknownDeviceMessage>? UnknownMessageReceived;
    event Action<Esp32CommunicationError>? CommunicationError;

    Task ConnectAsync(string portName, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task SetDisplayStatusAsync(
        DeviceDisplayStatus status,
        CancellationToken cancellationToken = default);
}
