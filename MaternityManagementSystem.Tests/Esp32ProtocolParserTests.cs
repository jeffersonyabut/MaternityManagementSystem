using System.Text;
using MaternityManagementSystem.Models.Device;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class Esp32ProtocolParserTests
{
    private readonly Esp32ProtocolParser _parser = new();

    [Fact]
    public void Parse_ValidReading_PreservesMeasurementsAndValidity()
    {
        var result = _parser.Parse(ReadingJson());

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.True(reading.HeartRateValid);
        Assert.Equal(78, reading.HeartRate);
        Assert.Equal((ulong)17, reading.HrSampleSequence);
        Assert.True(reading.Spo2Valid);
        Assert.Equal(98, reading.Spo2);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("null", null)]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    [InlineData("\"17\"", null)]
    [InlineData("18", 18UL)]
    public void Parse_HeartRateSequenceIsOptionalAndInvalidValuesAreIgnored(string? sequence, ulong? expected)
    {
        string json = ReadingJson(hrSampleSequence: sequence);

        var result = _parser.Parse(json);

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.Equal(expected, reading.HrSampleSequence);
        Assert.Equal((ulong)4, reading.Sequence);
    }

    [Fact]
    public void Parse_InvalidNullHeartRateAndSpo2_PreservesNulls()
    {
        var result = _parser.Parse(ReadingJson(
            heartRate: "null",
            heartRateValid: "false",
            spo2: "null",
            spo2Valid: "false"));

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.False(reading.HeartRateValid);
        Assert.Null(reading.HeartRate);
        Assert.False(reading.Spo2Valid);
        Assert.Null(reading.Spo2);
    }

    [Fact]
    public void Parse_IndependentMetricValidity_DoesNotInvalidateOtherMetric()
    {
        var result = _parser.Parse(ReadingJson(
            heartRate: "null",
            heartRateValid: "false"));

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.False(reading.HeartRateValid);
        Assert.Null(reading.HeartRate);
        Assert.True(reading.Spo2Valid);
        Assert.Equal(98, reading.Spo2);
    }

    [Fact]
    public void Parse_TemperatureFields_PreservesObjectAmbientAndValidity()
    {
        var result = _parser.Parse(ReadingJson(
            objectTempC: "36.5",
            ambientTempC: "28.2"));

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.True(reading.TemperatureValid);
        Assert.Equal(36.5, reading.ObjectTempC);
        Assert.Equal(28.2, reading.AmbientTempC);
    }

    [Theory]
    [InlineData("null", "28.2", "true")]
    [InlineData(null, "28.2", "true")]
    [InlineData("\"warm\"", "28.2", "true")]
    [InlineData("1e999", "28.2", "true")]
    [InlineData("500", "28.2", "true")]
    [InlineData("36.5", "null", "true")]
    [InlineData("36.5", null, "true")]
    [InlineData("36.5", "28.2", null)]
    [InlineData("36.5", "28.2", "\"yes\"")]
    public void Parse_InvalidOrMissingTemperatureDoesNotRejectValidPulseOximeterReadings(
        string? objectTempC, string? ambientTempC, string? temperatureValid)
    {
        var result = _parser.Parse(ReadingJson(
            objectTempC: objectTempC,
            ambientTempC: ambientTempC,
            temperatureValid: temperatureValid));

        var reading = Assert.IsType<DeviceReadingMessage>(result.Message);
        Assert.True(reading.HeartRateValid);
        Assert.Equal(78, reading.HeartRate);
        Assert.True(reading.Spo2Valid);
        Assert.Equal(98, reading.Spo2);
        Assert.False(reading.TemperatureValid);
        Assert.Null(reading.ObjectTempC);
        Assert.Null(reading.AmbientTempC);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Parse_DeviceInfo_PreservesIdentityAndCapabilities()
    {
        var result = _parser.Parse(
            "{\"type\":\"device_info\",\"deviceId\":\"GOLDI-ESP32-001\",\"sequence\":1," +
            "\"uptimeMs\":10,\"firmwareVersion\":\"0.1.0\",\"board\":\"ESP32 DevKit V1\"," +
            "\"protocolVersion\":\"1.0\",\"capabilities\":[\"rawPpg\",\"spo2\"]}");

        var info = Assert.IsType<DeviceInfoMessage>(result.Message);
        Assert.Equal("GOLDI-ESP32-001", info.DeviceId);
        Assert.Equal((ulong)1, info.Sequence);
        Assert.Equal("0.1.0", info.FirmwareVersion);
        Assert.Contains("rawPpg", info.Capabilities);
    }

    [Fact]
    public void Parse_SensorStatus_PreservesIndividualSensorStates()
    {
        var result = _parser.Parse(
            "{\"type\":\"sensor_status\",\"deviceId\":\"D1\",\"sequence\":2," +
            "\"uptimeMs\":100,\"max30102\":{\"connected\":true,\"operational\":true}," +
            "\"mlx90614\":{\"connected\":false,\"operational\":false}," +
            "\"oled\":{\"connected\":true,\"operational\":true}}");

        var status = Assert.IsType<DeviceSensorStatusMessage>(result.Message);
        Assert.True(status.Max30102.Connected);
        Assert.False(status.Mlx90614.Operational);
        Assert.True(status.Oled.Operational);
    }

    [Fact]
    public void Parse_SensorStatus_PreservesOledVerificationLimits()
    {
        var result = _parser.Parse(
            "{\"type\":\"sensor_status\",\"deviceId\":\"D1\",\"sequence\":2," +
            "\"uptimeMs\":100,\"max30102\":{\"connected\":true,\"operational\":true}," +
            "\"mlx90614\":{\"connected\":true,\"operational\":true}," +
            "\"oled\":{\"connected\":true,\"operational\":false," +
            "\"initializationCallReturned\":true,\"updateAttempted\":true}}");

        var status = Assert.IsType<DeviceSensorStatusMessage>(result.Message);
        Assert.True(status.Oled.Connected);
        Assert.False(status.Oled.Operational);
        Assert.True(status.Oled.InitializationCallReturned);
        Assert.True(status.Oled.UpdateAttempted);
    }

    [Fact]
    public void Parse_DeviceError_PreservesCodeAndDescription()
    {
        var result = _parser.Parse(
            "{\"type\":\"error\",\"deviceId\":\"D1\",\"sequence\":3," +
            "\"uptimeMs\":120,\"code\":\"MAX30102_INIT_FAILED\"," +
            "\"description\":\"Sensor missing\",\"recoverable\":true}");

        var error = Assert.IsType<DeviceErrorMessage>(result.Message);
        Assert.Equal("MAX30102_INIT_FAILED", error.Code);
        Assert.Equal("Sensor missing", error.Description);
        Assert.True(error.Recoverable);
    }

    [Fact]
    public void Parse_UnknownType_ReturnsUnknownMessage()
    {
        var result = _parser.Parse("{\"type\":\"future_event\"}");

        Assert.Equal("future_event", Assert.IsType<UnknownDeviceMessage>(result.Message).MessageType);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Parse_MalformedJson_ReturnsErrorWithoutThrowing()
    {
        var result = _parser.Parse("{\"type\":\"reading\"");

        Assert.Null(result.Message);
        Assert.Equal("MALFORMED_JSON", result.Error?.Code);
    }

    [Fact]
    public void Framer_FragmentedLines_EmitsOnlyAfterNewline()
    {
        var framer = new NdjsonLineFramer();
        var first = framer.Append(Encoding.UTF8.GetBytes("{\"type\":\"rea"));
        var second = framer.Append(Encoding.UTF8.GetBytes("dy\"}\r\n"));

        Assert.Empty(first.Lines);
        Assert.Single(second.Lines);
        Assert.Equal("{\"type\":\"ready\"}", second.Lines[0]);
    }

    [Fact]
    public void Framer_MultipleMessagesInOneChunk_EmitsEachLine()
    {
        var framer = new NdjsonLineFramer();
        var result = framer.Append(Encoding.UTF8.GetBytes("{\"type\":\"ready\"}\n{\"type\":\"error\"}\n"));

        Assert.Equal(2, result.Lines.Count);
        Assert.Equal("{\"type\":\"ready\"}", result.Lines[0]);
        Assert.Equal("{\"type\":\"error\"}", result.Lines[1]);
    }

    [Fact]
    public void Parse_PpgBatchArrayLengthMismatch_ReturnsProtocolError()
    {
        var result = _parser.Parse(PpgJson(red: "[100,101]", ir: "[200]", sampleCount: 2));

        Assert.Null(result.Message);
        Assert.Equal("INVALID_MESSAGE", result.Error?.Code);
    }

    [Fact]
    public void Parse_PpgBatchSampleCountMismatch_ReturnsProtocolError()
    {
        var result = _parser.Parse(PpgJson(sampleCount: 2));

        Assert.Null(result.Message);
        Assert.Equal("INVALID_MESSAGE", result.Error?.Code);
    }

    [Fact]
    public void Parse_PpgBatch_ReturnsMetadataWithoutSampleHistory()
    {
        var result = _parser.Parse(PpgJson(
            sequences: "[10,11,14]",
            sampleCount: 3));

        var batch = Assert.IsType<PpgBatchMetadata>(result.Message);
        Assert.Equal(3, batch.SampleCount);
        Assert.Equal((ulong)10, batch.FirstSampleSequence);
        Assert.Equal((ulong)14, batch.LastSampleSequence);
        Assert.Equal(2, batch.SequenceGapCount);
        Assert.True(batch.FingerDetected);
    }

    private static string ReadingJson(
        string heartRate = "78.0",
        string heartRateValid = "true",
        string spo2 = "98.0",
        string spo2Valid = "true",
        string? objectTempC = "36.5",
        string? ambientTempC = "28.2",
        string? temperatureValid = "true",
        string? hrSampleSequence = "17") =>
        "{\"type\":\"reading\",\"deviceId\":\"D1\",\"sequence\":4," +
        "\"uptimeMs\":200,\"heartRate\":" + heartRate +
        ",\"heartRateValid\":" + heartRateValid +
        (hrSampleSequence is null ? string.Empty : ",\"hr_sample_seq\":" + hrSampleSequence) +
        ",\"spo2\":" + spo2 +
        ",\"spo2Valid\":" + spo2Valid +
        (objectTempC is null ? string.Empty : ",\"objectTempC\":" + objectTempC) +
        (ambientTempC is null ? string.Empty : ",\"ambientTempC\":" + ambientTempC) +
        (temperatureValid is null ? string.Empty : ",\"temperatureValid\":" + temperatureValid) + "}";

    private static string PpgJson(
        string red = "[100,101,102]",
        string ir = "[200,201,202]",
        string sequences = "[10,11,12]",
        int sampleCount = 3) =>
        "{\"type\":\"ppg_batch\",\"deviceId\":\"D1\",\"sequence\":8," +
        "\"uptimeMs\":300,\"batchSequence\":1,\"firstSampleSequence\":10," +
        "\"firstSampleUptimeMs\":280,\"samplePeriodUs\":10000," +
        "\"sampleCount\":" + sampleCount + ",\"fingerDetected\":true," +
        "\"red\":" + red + ",\"ir\":" + ir +
        ",\"sampleSequences\":" + sequences + "}";
}
