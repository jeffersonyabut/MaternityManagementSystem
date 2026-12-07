using System.IO;
using System.Text.Json;
using MaternityManagementSystem.Models.Device;

namespace MaternityManagementSystem.Services;

/// <summary>Parses one firmware message and validates it without retaining raw PPG arrays.</summary>
public sealed class Esp32ProtocolParser
{
    private const int MaximumPpgSamples = 256;

    public Esp32ParseResult Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return Failure("EMPTY_MESSAGE", "The serial line was empty.");
        }

        string? messageType = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Failure("INVALID_MESSAGE", "A protocol message must be a JSON object.");
            }

            messageType = RequiredString(root, "type");
            Esp32DeviceMessage message = messageType switch
            {
                "device_info" => ParseDeviceInfo(root),
                "ready" => ParseReady(root),
                "reading" => ParseReading(root),
                "ppg_batch" => ParsePpgBatch(root),
                "sensor_status" => ParseSensorStatus(root),
                "error" => ParseError(root),
                _ => new UnknownDeviceMessage(messageType)
            };

            return new Esp32ParseResult(message, null);
        }
        catch (JsonException exception)
        {
            return Failure("MALFORMED_JSON", exception.Message, messageType);
        }
        catch (InvalidDataException exception)
        {
            return Failure("INVALID_MESSAGE", exception.Message, messageType);
        }
        catch (OverflowException exception)
        {
            return Failure("INVALID_MESSAGE", exception.Message, messageType);
        }
    }

    private static DeviceInfoMessage ParseDeviceInfo(JsonElement root)
    {
        JsonElement capabilitiesElement = RequiredArray(root, "capabilities");
        var capabilities = new List<string>();
        foreach (JsonElement item in capabilitiesElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(item.GetString()))
            {
                throw Invalid("capabilities must contain non-empty strings.");
            }

            capabilities.Add(item.GetString()!);
        }

        var common = ReadCommon(root);
        return new DeviceInfoMessage(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            RequiredString(root, "firmwareVersion"),
            RequiredString(root, "board"),
            RequiredString(root, "protocolVersion"),
            capabilities);
    }

    private static DeviceReadyMessage ParseReady(JsonElement root)
    {
        var common = ReadCommon(root);
        return new DeviceReadyMessage(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            RequiredBoolean(root, "max30102"),
            RequiredBoolean(root, "mlx90614"),
            RequiredBoolean(root, "oled"));
    }

    private static DeviceReadingMessage ParseReading(JsonElement root)
    {
        var common = ReadCommon(root);
        bool heartRateValid = RequiredBoolean(root, "heartRateValid");
        bool spo2Valid = RequiredBoolean(root, "spo2Valid");
        bool temperatureReportedValid = OptionalTrueBoolean(root, "temperatureValid");
        double? heartRate = OptionalNumber(root, "heartRate");
        ulong? hrSampleSequence = OptionalPositiveUInt64(root, "hr_sample_seq");
        double? spo2 = OptionalNumber(root, "spo2");
        double? objectTempC = OptionalTemperatureNumber(root, "objectTempC");
        double? ambientTempC = OptionalTemperatureNumber(root, "ambientTempC");

        if (heartRateValid && (!heartRate.HasValue || heartRate.Value <= 0))
        {
            throw Invalid("heartRateValid requires a positive finite heartRate.");
        }

        if (spo2Valid && (!spo2.HasValue || spo2.Value <= 0 || spo2.Value > 100))
        {
            throw Invalid("spo2Valid requires a finite spo2 value in (0, 100].");
        }

        bool temperatureValid = temperatureReportedValid &&
            objectTempC.HasValue && ambientTempC.HasValue;

        return new DeviceReadingMessage(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            heartRateValid ? heartRate : null,
            heartRateValid,
            hrSampleSequence,
            spo2Valid ? spo2 : null,
            spo2Valid,
            temperatureValid ? objectTempC : null,
            temperatureValid ? ambientTempC : null,
            temperatureValid);
    }

    private static PpgBatchMetadata ParsePpgBatch(JsonElement root)
    {
        var common = ReadCommon(root);
        ulong batchSequence = RequiredUInt64(root, "batchSequence");
        ulong firstSampleSequence = RequiredUInt64(root, "firstSampleSequence");
        ulong firstSampleUptimeMs = RequiredUInt64(root, "firstSampleUptimeMs");
        uint samplePeriodUs = RequiredUInt32(root, "samplePeriodUs");
        int sampleCount = RequiredInt32(root, "sampleCount");
        bool fingerDetected = RequiredBoolean(root, "fingerDetected");

        if (batchSequence == 0 || firstSampleSequence == 0 || samplePeriodUs == 0 ||
            sampleCount <= 0 || sampleCount > MaximumPpgSamples)
        {
            throw Invalid("PPG batch sequence, period, or sampleCount is outside the accepted format.");
        }

        int redCount = ValidateUInt32Array(root, "red", sampleCount);
        int irCount = ValidateUInt32Array(root, "ir", sampleCount);
        int sequenceCount = ValidateUInt64Array(
            root,
            "sampleSequences",
            sampleCount,
            firstSampleSequence,
            out ulong lastSampleSequence,
            out int sequenceGapCount);

        if (redCount != irCount || redCount != sequenceCount || redCount != sampleCount)
        {
            throw Invalid("PPG sampleCount must match red, ir, and sampleSequences array lengths.");
        }

        return new PpgBatchMetadata(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            batchSequence,
            firstSampleSequence,
            lastSampleSequence,
            firstSampleUptimeMs,
            samplePeriodUs,
            sampleCount,
            sequenceGapCount,
            fingerDetected);
    }

    private static DeviceSensorStatusMessage ParseSensorStatus(JsonElement root)
    {
        var common = ReadCommon(root);
        return new DeviceSensorStatusMessage(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            ParseSensor(root, "max30102"),
            ParseSensor(root, "mlx90614"),
            ParseSensor(root, "oled"));
    }

    private static DeviceErrorMessage ParseError(JsonElement root)
    {
        var common = ReadCommon(root);
        return new DeviceErrorMessage(
            common.DeviceId,
            common.Sequence,
            common.UptimeMs,
            RequiredString(root, "code"),
            RequiredString(root, "description"),
            RequiredBoolean(root, "recoverable"));
    }

    private static DeviceSensorStatus ParseSensor(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement sensor) ||
            sensor.ValueKind != JsonValueKind.Object)
        {
            throw Invalid($"'{name}' must be a sensor-status object.");
        }

        return new DeviceSensorStatus(
            RequiredBoolean(sensor, "connected"),
            RequiredBoolean(sensor, "operational"),
            OptionalBoolean(sensor, "initializationCallReturned") ??
                OptionalBoolean(sensor, "initialized"),
            OptionalBoolean(sensor, "updateAttempted"));
    }

    private static bool? OptionalBoolean(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement property))
        {
            return null;
        }

        if (property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw Invalid($"'{name}' must be a boolean when provided.");
        }

        return property.GetBoolean();
    }

    private static int ValidateUInt32Array(
        JsonElement root,
        string name,
        int expectedCount)
    {
        JsonElement array = RequiredArray(root, name);
        int count = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (!item.TryGetUInt32(out _))
            {
                throw Invalid($"'{name}' must contain unsigned 32-bit integer samples.");
            }

            if (++count > expectedCount)
            {
                throw Invalid($"'{name}' contains more elements than sampleCount.");
            }
        }

        return count;
    }

    private static int ValidateUInt64Array(
        JsonElement root,
        string name,
        int expectedCount,
        ulong expectedFirst,
        out ulong lastSequence,
        out int gapCount)
    {
        JsonElement array = RequiredArray(root, name);
        int count = 0;
        gapCount = 0;
        ulong previous = 0;
        lastSequence = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (!item.TryGetUInt64(out ulong current) || current == 0 ||
                (count > 0 && current <= previous))
            {
                throw Invalid($"'{name}' must contain strictly increasing positive sequences.");
            }

            if (count == 0 && current != expectedFirst)
            {
                throw Invalid("firstSampleSequence must match the first sampleSequences value.");
            }

            if (count > 0 && current - previous > 1 && gapCount < int.MaxValue)
            {
                gapCount += (int)Math.Min(
                    current - previous - 1,
                    (ulong)(int.MaxValue - gapCount));
            }

            previous = current;
            lastSequence = current;
            if (++count > expectedCount)
            {
                throw Invalid($"'{name}' contains more elements than sampleCount.");
            }
        }

        return count;
    }

    private static (string DeviceId, ulong Sequence, ulong UptimeMs) ReadCommon(
        JsonElement root)
    {
        string deviceId = RequiredString(root, "deviceId");
        if (deviceId.Length > 128)
        {
            throw Invalid("deviceId exceeds the protocol length limit.");
        }

        return (
            deviceId,
            RequiredUInt64(root, "sequence"),
            RequiredUInt64(root, "uptimeMs"));
    }

    private static string RequiredString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()))
        {
            throw Invalid($"'{name}' must be a non-empty string.");
        }

        return property.GetString()!;
    }

    private static bool RequiredBoolean(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            (property.ValueKind != JsonValueKind.True &&
             property.ValueKind != JsonValueKind.False))
        {
            throw Invalid($"'{name}' must be a JSON boolean.");
        }

        return property.GetBoolean();
    }

    private static ulong RequiredUInt64(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            !property.TryGetUInt64(out ulong value))
        {
            throw Invalid($"'{name}' must be an unsigned integer.");
        }

        return value;
    }

    private static ulong? OptionalPositiveUInt64(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetUInt64(out ulong value) || value == 0)
        {
            return null;
        }

        return value;
    }

    private static uint RequiredUInt32(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            !property.TryGetUInt32(out uint value))
        {
            throw Invalid($"'{name}' must be an unsigned 32-bit integer.");
        }

        return value;
    }

    private static int RequiredInt32(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            !property.TryGetInt32(out int value))
        {
            throw Invalid($"'{name}' must be an integer.");
        }

        return value;
    }

    private static double? OptionalNumber(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property))
        {
            throw Invalid($"'{name}' is required (use JSON null when unavailable).");
        }

        if (property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.Number ||
            !property.TryGetDouble(out double value) || !double.IsFinite(value))
        {
            throw Invalid($"'{name}' must be a finite number or null.");
        }

        return value;
    }

    private static bool OptionalTrueBoolean(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement property) &&
        property.ValueKind == JsonValueKind.True;

    private static double? OptionalTemperatureNumber(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetDouble(out double value) || !double.IsFinite(value) ||
            value <= -70 || value >= 380)
        {
            return null;
        }

        return value;
    }

    private static JsonElement RequiredArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Array)
        {
            throw Invalid($"'{name}' must be a JSON array.");
        }

        return property;
    }

    private static InvalidDataException Invalid(string description) =>
        new(description);

    private static Esp32ParseResult Failure(
        string code,
        string description,
        string? messageType = null) =>
        new(null, new Esp32ProtocolError(code, description, messageType));
}
