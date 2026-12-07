/*
 * Goldi Health Device prototype firmware.
 * Experimental sensor acquisition only. Not for screening, diagnosis, or care decisions.
 * JSON protocol output only on Serial; no patient data is accepted or transmitted.
 */
#include <Wire.h>
#include <MAX30105.h>
#include "spo2_algorithm.h"
#include <Adafruit_GFX.h>
#include <Adafruit_SSD1306.h>
#include <Adafruit_MLX90614.h>
#include <math.h>
#include <string.h>

static const char DEVICE_ID[] = "GOLDI-ESP32-001";
static const char FIRMWARE_VERSION[] = "0.1.0";
static const char PROTOCOL_VERSION[] = "1.1";

static constexpr int I2C_SDA_PIN = 21;
static constexpr int I2C_SCL_PIN = 22;
static constexpr int BUZZER_PIN = 19;
static constexpr uint8_t OLED_ADDRESS = 0x3C;
static constexpr uint32_t SERIAL_BAUD = 115200;

// Preserve the hardware team's supplied MAX30102 configuration.
static constexpr uint8_t PPG_BUFFER_SIZE = 100;
static constexpr uint8_t PPG_BATCH_SIZE = 25;
// Keep each directly-read batch bounded to a small margin under the
// MAX30102's 32-record hardware FIFO capacity.
static constexpr uint8_t MAX_SAFE_FIFO_RECORDS_PER_DRAIN = 3;
static constexpr uint8_t MAX30102_ADDRESS = 0x57;
static constexpr uint8_t MAX30102_FIFO_OVERFLOW_REGISTER = 0x05;
static constexpr uint8_t MAX30102_FIFO_WRITE_POINTER_REGISTER = 0x04;
static constexpr uint8_t MAX30102_FIFO_READ_POINTER_REGISTER = 0x06;
static constexpr uint8_t MAX30102_FIFO_DATA_REGISTER = 0x07;
static constexpr uint8_t MAX30102_FIFO_DEPTH = 32;
static constexpr uint8_t MAX30102_BYTES_PER_CHANNEL = 3;
static constexpr uint8_t MAX30102_ACTIVE_CHANNELS = 2;
static constexpr uint8_t MAX30102_BYTES_PER_RECORD =
    MAX30102_BYTES_PER_CHANNEL * MAX30102_ACTIVE_CHANNELS;
static_assert(MAX30102_FIFO_READ_POINTER_REGISTER ==
                  MAX30102_FIFO_WRITE_POINTER_REGISTER + 2,
              "MAX30102 FIFO state registers must remain contiguous.");
// Independent elapsed-time fail-closed guard; this is not a FIFO capacity
// guarantee. The separate record-count check limits each drain to three.
static constexpr uint32_t MAX_SAFE_FIFO_POLL_INTERVAL_US = 250000;
static constexpr uint8_t MAX_RECOVERY_ATTEMPTS = 3;
static constexpr uint8_t MAX_RECOVERY_EVENTS_PER_WINDOW = 3;
static constexpr uint32_t RECOVERY_STABILITY_WINDOW_MS = 10000;
static constexpr uint32_t RECOVERY_RETRY_BASE_MS = 500;
static constexpr uint32_t FAULT_REINITIALIZE_INTERVAL_MS = 30000;
static constexpr uint8_t LED_BRIGHTNESS = 60;
static constexpr uint8_t SAMPLE_AVERAGE = 4;
static constexpr uint8_t LED_MODE = 2;
static constexpr uint16_t SENSOR_SAMPLE_RATE_HZ = 100;
static constexpr uint16_t PULSE_WIDTH_US = 411;
static constexpr uint16_t ADC_RANGE = 4096;

// Engineering starting value only; characterize actual hardware before use.
// This is a raw IR signal threshold, not a clinical criterion.
static constexpr uint32_t FINGER_IR_THRESHOLD = 50000;

static constexpr uint32_t STATUS_INTERVAL_MS = 2000;
static constexpr uint32_t DISPLAY_INTERVAL_MS = 1000;
static constexpr uint32_t TEMPERATURE_INTERVAL_MS = 1000;
static constexpr uint32_t TEMPERATURE_RETRY_MS = 3000;
static constexpr uint32_t OLED_RETRY_MS = 5000;
static constexpr uint32_t PPG_STALE_TIMEOUT_MS = 2000;
static constexpr uint32_t HOST_DISPLAY_STATUS_LEASE_MS = 15000;
static constexpr size_t HOST_COMMAND_BUFFER_SIZE = 64;
static constexpr uint8_t MAX_HOST_COMMAND_BYTES_PER_LOOP = 64;

enum class HostDisplayStatus : uint8_t {
  Automatic,
  Ready,
  Reading,
  Preview
};

MAX30105 particleSensor;
Adafruit_MLX90614 mlx = Adafruit_MLX90614();
Adafruit_SSD1306 display(128, 64, &Wire, -1);

bool max30102Initialized = false;
bool max30102AcquisitionHealthy = false;
bool max30102StaleReported = false;
bool max30102AcquisitionFault = false;
bool recoveryPending = false;
bool mlxReady = false;
bool oledReady = false;
bool oledConnected = false;
bool oledUpdateAttempted = false;
bool startupInitializationComplete = false;
bool fingerDetected = false;
bool previousFingerDetected = false;
bool heartRateValid = false;
bool spo2Valid = false;
bool temperatureValid = false;
bool displayDirty = true;
bool displayForceRefresh = true;
float heartRate = NAN;
float spo2 = NAN;
float objectTempC = NAN;
float ambientTempC = NAN;
uint64_t outputSequence = 0;
uint64_t ppgBatchSequence = 0;
uint64_t rawSampleSequence = 0;
uint64_t hrSampleSequence = 0;
uint32_t lastStatusMs = 0;
uint32_t lastDisplayMs = 0;
uint32_t lastTemperatureMs = 0;
uint32_t nextMlxRetryMs = 0;
uint32_t nextOledRetryMs = 0;
uint32_t lastValidPpgMs = 0;
uint32_t batchFirstSampleUptimeMs = 0;
uint64_t batchFirstSampleSequence = 0;
uint8_t batchCount = 0;
uint32_t batchRed[PPG_BATCH_SIZE];
uint32_t batchIr[PPG_BATCH_SIZE];
uint64_t batchSampleSequence[PPG_BATCH_SIZE];
uint32_t irAlgorithmBuffer[PPG_BUFFER_SIZE];
uint32_t redAlgorithmBuffer[PPG_BUFFER_SIZE];
uint8_t algorithmIndex = 0;
uint16_t algorithmSamples = 0;
uint32_t lastAlgorithmMs = 0;
uint32_t consecutiveInvalidSamples = 0;
uint16_t lastFifoRecordsPending = 0;
uint16_t lastConsumedRecordCount = 0;
uint16_t lastAcceptedRecordCount = 0;
uint16_t lastRejectedRecordCount = 0;
uint32_t lastHardwareOverflowCount = 0;
uint32_t lastAcquisitionPollIntervalUs = 0;
uint32_t lastAcquisitionPollUs = 0;
uint32_t algorithmWindowInvalidations = 0;
const char *lastWindowInvalidationReason = "none";
const char *pendingRecoveryReason = "none";
const char *lastRecoveryFailureReason = "none";
uint8_t recoveryFailures = 0;
uint8_t recoveryEventsInWindow = 0;
uint32_t recoveryWindowStartedMs = 0;
uint32_t nextRecoveryAttemptMs = 0;
uint32_t nextFaultReinitializeMs = 0;
HostDisplayStatus hostDisplayStatus = HostDisplayStatus::Automatic;
bool hostDisplayStatusActive = false;
uint32_t lastHostDisplayStatusMs = 0;
char hostCommandBuffer[HOST_COMMAND_BUFFER_SIZE];
size_t hostCommandLength = 0;
bool hostCommandOverflow = false;

struct PpgPair {
  uint32_t red;
  uint32_t ir;
};

struct Max30102FifoState {
  uint8_t writePointer;
  uint8_t overflowCount;
  uint8_t readPointer;
};

static uint32_t effectiveSamplePeriodUs() {
  // MAX3010x FIFO averaging decimates the configured sensor sample rate.
  // This is the nominal FIFO output interval derived from current settings;
  // validate it against the installed SparkFun library and physical board.
  return (1000000UL * SAMPLE_AVERAGE + SENSOR_SAMPLE_RATE_HZ / 2) /
         SENSOR_SAMPLE_RATE_HZ;
}

static void invalidateAlgorithmWindow(const char *reason) {
  algorithmSamples = 0;
  algorithmIndex = 0;
  heartRateValid = false;
  spo2Valid = false;
  heartRate = NAN;
  spo2 = NAN;
  ++algorithmWindowInvalidations;
  lastWindowInvalidationReason = reason;
  displayDirty = true;
}

static void emitPrefix(const char *type) {
  Serial.print(F("{\"type\":\""));
  Serial.print(type);
  Serial.print(F("\",\"deviceId\":\""));
  Serial.print(DEVICE_ID);
  Serial.print(F("\",\"sequence\":"));
  Serial.print(++outputSequence);
  Serial.print(F(",\"uptimeMs\":"));
  Serial.print(millis());
}

static void emitError(const char *code, const char *description) {
  emitPrefix("error");
  Serial.print(F(",\"code\":\""));
  Serial.print(code);
  Serial.print(F("\",\"description\":\""));
  Serial.print(description);
  Serial.println(F("\",\"recoverable\":true}"));
}

static void emitDeviceInfo() {
  emitPrefix("device_info");
  Serial.print(F(",\"firmwareVersion\":\""));
  Serial.print(FIRMWARE_VERSION);
  Serial.print(F("\",\"board\":\"ESP32 DevKit V1\",\"protocolVersion\":\""));
  Serial.print(PROTOCOL_VERSION);
  Serial.println(F("\",\"capabilities\":[\"rawPpg\",\"heartRate\",\"spo2\",\"infraredTemperature\"]}"));
}

static void emitSensorStatus() {
  emitPrefix("sensor_status");
  Serial.print(F(",\"max30102\":{\"connected\":"));
  Serial.print(max30102Initialized ? F("true") : F("false"));
  Serial.print(F(",\"operational\":"));
  Serial.print((max30102Initialized && max30102AcquisitionHealthy) ? F("true") : F("false"));
  Serial.print(F(",\"acquisitionFault\":"));
  Serial.print(max30102AcquisitionFault ? F("true") : F("false"));
  Serial.print(F("},\"mlx90614\":{\"connected\":"));
  Serial.print(mlxReady ? F("true") : F("false"));
  Serial.print(F(",\"operational\":"));
  Serial.print(mlxReady ? F("true") : F("false"));
  Serial.print(F("},\"oled\":{\"connected\":"));
  Serial.print(oledConnected ? F("true") : F("false"));
  Serial.print(F(",\"initializationCallReturned\":"));
  Serial.print(oledReady ? F("true") : F("false"));
  Serial.print(F(",\"updateAttempted\":"));
  Serial.print(oledUpdateAttempted ? F("true") : F("false"));
  // Adafruit_SSD1306::display() returns void and ignores I2C transfer status.
  // Keep operational false until firmware can verify a completed update.
  Serial.print(F(",\"operational\":false"));
  Serial.print(F("},\"ppgAcquisition\":{\"lastFifoRecordsPending\":"));
  Serial.print(lastFifoRecordsPending);
  Serial.print(F(",\"lastConsumedRecords\":"));
  Serial.print(lastConsumedRecordCount);
  Serial.print(F(",\"lastAcceptedPairs\":"));
  Serial.print(lastAcceptedRecordCount);
  Serial.print(F(",\"lastRejectedPairs\":"));
  Serial.print(lastRejectedRecordCount);
  Serial.print(F(",\"maxRecordsPerDrain\":"));
  Serial.print(MAX_SAFE_FIFO_RECORDS_PER_DRAIN);
  Serial.print(F(",\"recoveryFailures\":"));
  Serial.print(recoveryFailures);
  Serial.print(F(",\"recoveryEventsInWindow\":"));
  Serial.print(recoveryEventsInWindow);
  Serial.print(F(",\"recoveryPending\":"));
  Serial.print(recoveryPending ? F("true") : F("false"));
  Serial.print(F(",\"recoveryReason\":\""));
  Serial.print(pendingRecoveryReason);
  Serial.print('"');
  Serial.print(F(",\"recoveryFailureReason\":\""));
  Serial.print(lastRecoveryFailureReason);
  Serial.print('"');
  Serial.print(F(",\"hardwareOverflowCount\":"));
  Serial.print(lastHardwareOverflowCount);
  Serial.print(F(",\"lastPollIntervalUs\":"));
  Serial.print(lastAcquisitionPollIntervalUs);
  Serial.print(F(",\"windowInvalidations\":"));
  Serial.print(algorithmWindowInvalidations);
  Serial.print(F(",\"lastWindowInvalidationReason\":\""));
  Serial.print(lastWindowInvalidationReason);
  Serial.println(F("\"}}"));
}

static void emitReady() {
  emitPrefix("ready");
  Serial.print(F(",\"max30102\":"));
  Serial.print(max30102Initialized ? F("true") : F("false"));
  Serial.print(F(",\"mlx90614\":"));
  Serial.print(mlxReady ? F("true") : F("false"));
  Serial.print(F(",\"oled\":"));
  Serial.print(oledReady ? F("true") : F("false"));
  Serial.println('}');
}

static void emitPpgBatch() {
  if (batchCount == 0) return;
  emitPrefix("ppg_batch");
  Serial.print(F(",\"batchSequence\":"));
  Serial.print(++ppgBatchSequence);
  Serial.print(F(",\"firstSampleSequence\":"));
  Serial.print(batchFirstSampleSequence);
  Serial.print(F(",\"firstSampleUptimeMs\":"));
  Serial.print(batchFirstSampleUptimeMs);
  Serial.print(F(",\"samplePeriodUs\":"));
  Serial.print(effectiveSamplePeriodUs());
  Serial.print(F(",\"sampleCount\":"));
  Serial.print(batchCount);
  Serial.print(F(",\"fingerDetected\":"));
  Serial.print(fingerDetected ? F("true") : F("false"));
  Serial.print(F(",\"red\":["));
  for (uint8_t i = 0; i < batchCount; ++i) {
    if (i) Serial.print(',');
    Serial.print(batchRed[i]);
  }
  Serial.print(F("],\"ir\":["));
  for (uint8_t i = 0; i < batchCount; ++i) {
    if (i) Serial.print(',');
    Serial.print(batchIr[i]);
  }
  Serial.print(F("],\"sampleSequences\":["));
  for (uint8_t i = 0; i < batchCount; ++i) {
    if (i) Serial.print(',');
    Serial.print(batchSampleSequence[i]);
  }
  Serial.println(F("]}"));
  batchCount = 0;
}

static void emitReading() {
  emitPrefix("reading");
  Serial.print(F(",\"heartRate\":"));
  if (heartRateValid) Serial.print(heartRate, 1); else Serial.print(F("null"));
  Serial.print(F(",\"heartRateValid\":"));
  Serial.print(heartRateValid ? F("true") : F("false"));
  Serial.print(F(",\"hr_sample_seq\":"));
  Serial.print(hrSampleSequence);
  Serial.print(F(",\"spo2\":"));
  if (spo2Valid) Serial.print(spo2, 1); else Serial.print(F("null"));
  Serial.print(F(",\"spo2Valid\":"));
  Serial.print(spo2Valid ? F("true") : F("false"));
  Serial.print(F(",\"objectTempC\":"));
  if (temperatureValid) Serial.print(objectTempC, 2); else Serial.print(F("null"));
  Serial.print(F(",\"ambientTempC\":"));
  if (temperatureValid) Serial.print(ambientTempC, 2); else Serial.print(F("null"));
  Serial.print(F(",\"temperatureValid\":"));
  Serial.print(temperatureValid ? F("true") : F("false"));
  Serial.println('}');
}

static void startBuzzer(uint16_t frequency, uint16_t durationMs) {
  tone(BUZZER_PIN, frequency, durationMs);
}

static bool verifyMax30102AcquisitionConfigChecked();

static bool initializeMax30102() {
  max30102Initialized = particleSensor.begin(Wire, I2C_SPEED_FAST);
  max30102AcquisitionHealthy = false;
  max30102StaleReported = false;
  displayDirty = true;
  displayForceRefresh = true;
  if (!max30102Initialized) {
    emitError("MAX30102_INIT_FAILED", "MAX30102 was not detected on I2C.");
    return false;
  }
  particleSensor.setup(LED_BRIGHTNESS, SAMPLE_AVERAGE, LED_MODE,
                       SENSOR_SAMPLE_RATE_HZ, PULSE_WIDTH_US, ADC_RANGE);
  particleSensor.setPulseAmplitudeRed(0x0A);
  particleSensor.setPulseAmplitudeGreen(0);
  if (!verifyMax30102AcquisitionConfigChecked()) {
    max30102Initialized = false;
    emitError("MAX30102_CONFIG_UNVERIFIED", lastRecoveryFailureReason);
    return false;
  }
  lastValidPpgMs = millis();
  lastAcquisitionPollUs = micros();
  invalidateAlgorithmWindow("sensor_initialized");
  return true;
}

static void initializeMlx90614() {
  mlxReady = mlx.begin(0x5A, &Wire);
  if (!mlxReady) emitError("MLX90614_INIT_FAILED", "MLX90614 was not detected on I2C.");
  nextMlxRetryMs = millis() + TEMPERATURE_RETRY_MS;
}

static void initializeOled() {
  Wire.beginTransmission(OLED_ADDRESS);
  oledConnected = Wire.endTransmission(true) == 0;
  oledReady = false;
  oledUpdateAttempted = false;
  if (!oledConnected) {
    emitError("OLED_NOT_DETECTED", "No I2C acknowledgment at OLED address 0x3C.");
    nextOledRetryMs = millis() + OLED_RETRY_MS;
    displayDirty = true;
    displayForceRefresh = true;
    return;
  }

  oledReady = display.begin(SSD1306_SWITCHCAPVCC, OLED_ADDRESS);
  if (!oledReady) {
    emitError("OLED_INIT_FAILED", "SSD1306 display buffer allocation failed.");
    nextOledRetryMs = millis() + OLED_RETRY_MS;
    return;
  }
  display.clearDisplay();
  display.setTextColor(SSD1306_WHITE);
  display.setTextSize(1);
  if (!startupInitializationComplete) {
    display.setCursor(0, 0);
    display.print(F("GOLDI HEALTH DEVICE"));
    display.setCursor(0, 14);
    display.print(F("Initializing..."));
    display.setCursor(0, 24);
    display.print(F("HR       -- BPM"));
    display.setCursor(0, 34);
    display.print(F("SpO2       -- %"));
    display.setCursor(0, 44);
    display.print(F("Object temp: --.- C"));
    display.setCursor(0, 54);
    display.print(F("Ambient: --.- C"));
  }
  display.display();
  oledUpdateAttempted = true;
  displayDirty = true;
  displayForceRefresh = true;
}

static bool validRawSample(uint32_t red, uint32_t ir) {
  return red != 0 && ir != 0 && red != UINT32_MAX && ir != UINT32_MAX;
}

static void updateAlgorithm(uint32_t red, uint32_t ir, uint32_t nowMs) {
  redAlgorithmBuffer[algorithmIndex] = red;
  irAlgorithmBuffer[algorithmIndex] = ir;
  algorithmIndex = (algorithmIndex + 1) % PPG_BUFFER_SIZE;
  if (algorithmSamples < PPG_BUFFER_SIZE) ++algorithmSamples;
  if (algorithmSamples < PPG_BUFFER_SIZE || !fingerDetected) {
    heartRateValid = false;
    spo2Valid = false;
    heartRate = NAN;
    spo2 = NAN;
    displayDirty = true;
    return;
  }

  uint32_t orderedRed[PPG_BUFFER_SIZE];
  uint32_t orderedIr[PPG_BUFFER_SIZE];
  for (uint8_t i = 0; i < PPG_BUFFER_SIZE; ++i) {
    uint8_t index = (algorithmIndex + i) % PPG_BUFFER_SIZE;
    orderedRed[i] = redAlgorithmBuffer[index];
    orderedIr[i] = irAlgorithmBuffer[index];
  }

  int32_t algorithmSpo2 = 0;
  int32_t algorithmHeartRate = 0;
  int8_t algorithmSpo2Valid = 0;
  int8_t algorithmHeartRateValid = 0;
  maxim_heart_rate_and_oxygen_saturation(
      orderedIr, PPG_BUFFER_SIZE, orderedRed, &algorithmSpo2,
      &algorithmSpo2Valid, &algorithmHeartRate, &algorithmHeartRateValid);

  // The Maxim algorithm's output validity flags are necessary, but do not
  // establish clinical accuracy or signal quality.
  heartRateValid = algorithmHeartRateValid == 1 && algorithmHeartRate > 0;
  spo2Valid = algorithmSpo2Valid == 1 && algorithmSpo2 > 0 && algorithmSpo2 <= 100;
  heartRate = heartRateValid ? (float)algorithmHeartRate : NAN;
  spo2 = spo2Valid ? (float)algorithmSpo2 : NAN;
  if (heartRateValid) ++hrSampleSequence;
  lastAlgorithmMs = nowMs;
  displayDirty = true;
}

static void handleFingerState(bool detected) {
  fingerDetected = detected;
  if (fingerDetected == previousFingerDetected) return;
  previousFingerDetected = fingerDetected;
  displayDirty = true;
  displayForceRefresh = true;
  if (fingerDetected) {
    invalidateAlgorithmWindow("finger_detected");
    startBuzzer(1800, 60);
  } else {
    emitPrefix("finger_removed");
    Serial.println('}');
    startBuzzer(1000, 60);
    invalidateAlgorithmWindow("finger_removed");
  }
}

static uint8_t hardwareFifoPendingCount(uint8_t readPointer, uint8_t writePointer) {
  return (writePointer - readPointer) & (MAX30102_FIFO_DEPTH - 1);
}

static bool readMax30102RegistersChecked(uint8_t firstRegister,
                                         uint8_t *values,
                                         size_t valueCount) {
  Wire.beginTransmission(MAX30102_ADDRESS);
  if (Wire.write(firstRegister) != 1) {
    lastRecoveryFailureReason = "i2c_register_address_write_failed";
    return false;
  }
  uint8_t transactionStatus = Wire.endTransmission(false);
  if (transactionStatus != 0) {
    lastRecoveryFailureReason = "i2c_register_address_transaction_failed";
    return false;
  }

  size_t received = Wire.requestFrom(MAX30102_ADDRESS, valueCount, true);
  if (received != valueCount) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "i2c_register_response_incomplete";
    return false;
  }
  if (Wire.available() != static_cast<int>(valueCount)) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "i2c_receive_buffer_incomplete";
    return false;
  }
  for (size_t i = 0; i < valueCount; ++i) {
    int response = Wire.read();
    if (response < 0) {
      while (Wire.available() > 0) Wire.read();
      lastRecoveryFailureReason = "i2c_register_read_failed";
      return false;
    }
    values[i] = static_cast<uint8_t>(response);
  }
  if (Wire.available() != 0) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "i2c_receive_buffer_unexpected_bytes";
    return false;
  }
  return true;
}

static bool readMax30102RegisterChecked(uint8_t reg, uint8_t &value) {
  return readMax30102RegistersChecked(reg, &value, 1);
}

static bool verifyMax30102AcquisitionConfigChecked() {
  // Verify that the SparkFun setup() writes succeeded without changing them.
  // FIFO_CONFIG: average=4 and rollover enabled; MODE_CONFIG: SpO2 mode;
  // SPO2_CONFIG: 4096 nA range, 100 Hz, 411 us pulse width.
  uint8_t config[3];
  if (!readMax30102RegistersChecked(0x08, config, sizeof(config))) return false;
  if ((config[0] & 0xF0) != 0x50 || (config[1] & 0xC7) != 0x03 ||
      (config[2] & 0x7F) != 0x27) {
    lastRecoveryFailureReason = "sensor_fifo_configuration_mismatch";
    return false;
  }
  return true;
}

static bool readMax30102FifoStateChecked(Max30102FifoState &state) {
  uint8_t values[3];
  if (!readMax30102RegistersChecked(MAX30102_FIFO_WRITE_POINTER_REGISTER,
                                    values, sizeof(values))) {
    return false;
  }
  if ((values[0] & 0xE0) != 0 || (values[1] & 0xE0) != 0 ||
      (values[2] & 0xE0) != 0) {
    lastRecoveryFailureReason = "fifo_state_reserved_bits_nonzero";
    return false;
  }
  state.writePointer = values[0];
  state.overflowCount = values[1];
  state.readPointer = values[2];
  return true;
}

static uint32_t decodeMax30102Channel(const uint8_t *bytes) {
  return ((uint32_t)bytes[0] << 16 |
          (uint32_t)bytes[1] << 8 |
          (uint32_t)bytes[2]) & 0x3FFFF;
}

static bool readMax30102FifoRecordsChecked(uint8_t expectedReadPointer,
                                           uint8_t recordCount,
                                           PpgPair *records) {
  if (recordCount == 0 || recordCount > MAX_SAFE_FIFO_RECORDS_PER_DRAIN) {
    lastRecoveryFailureReason = "fifo_record_count_out_of_range";
    return false;
  }

  uint8_t rawBytes[MAX_SAFE_FIFO_RECORDS_PER_DRAIN * MAX30102_BYTES_PER_RECORD];
  size_t byteCount = (size_t)recordCount * MAX30102_BYTES_PER_RECORD;
  Wire.beginTransmission(MAX30102_ADDRESS);
  if (Wire.write(MAX30102_FIFO_DATA_REGISTER) != 1) {
    lastRecoveryFailureReason = "fifo_data_register_address_write_failed";
    return false;
  }
  if (Wire.endTransmission(false) != 0) {
    lastRecoveryFailureReason = "fifo_data_address_transaction_failed";
    return false;
  }

  size_t received = Wire.requestFrom(MAX30102_ADDRESS, byteCount, true);
  if (received != byteCount) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "fifo_data_response_incomplete";
    return false;
  }
  if (Wire.available() != static_cast<int>(byteCount)) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "fifo_data_receive_buffer_incomplete";
    return false;
  }
  for (size_t i = 0; i < byteCount; ++i) {
    int response = Wire.read();
    if (response < 0) {
      while (Wire.available() > 0) Wire.read();
      lastRecoveryFailureReason = "fifo_data_byte_read_failed";
      return false;
    }
    rawBytes[i] = static_cast<uint8_t>(response);
  }
  if (Wire.available() != 0) {
    while (Wire.available() > 0) Wire.read();
    lastRecoveryFailureReason = "fifo_data_receive_buffer_unexpected_bytes";
    return false;
  }

  // Do not expose a decoded pair until the sensor confirms that exactly the
  // requested FIFO records were popped and no overflow is now observable.
  Max30102FifoState afterRead;
  if (!readMax30102FifoStateChecked(afterRead)) return false;
  lastHardwareOverflowCount = afterRead.overflowCount;
  uint8_t expectedNextReadPointer =
      (expectedReadPointer + recordCount) & (MAX30102_FIFO_DEPTH - 1);
  if (afterRead.readPointer != expectedNextReadPointer) {
    lastRecoveryFailureReason = "fifo_read_pointer_advance_mismatch";
    return false;
  }
  if (afterRead.overflowCount != 0) {
    lastRecoveryFailureReason = "fifo_overflow_during_read";
    return false;
  }
  uint8_t remaining = hardwareFifoPendingCount(afterRead.readPointer,
                                                afterRead.writePointer);
  if (remaining > MAX_SAFE_FIFO_RECORDS_PER_DRAIN) {
    lastRecoveryFailureReason = "fifo_backlog_after_read_exceeds_bound";
    return false;
  }
  if (!verifyMax30102AcquisitionConfigChecked()) return false;

  for (uint8_t i = 0; i < recordCount; ++i) {
    const uint8_t *sample = rawBytes + (size_t)i * MAX30102_BYTES_PER_RECORD;
    records[i].red = decodeMax30102Channel(sample);
    records[i].ir = decodeMax30102Channel(sample + MAX30102_BYTES_PER_CHANNEL);
  }
  return true;
}

static bool writeMax30102RegisterChecked(uint8_t reg, uint8_t value) {
  Wire.beginTransmission(MAX30102_ADDRESS);
  if (Wire.write(reg) != 1 || Wire.write(value) != 1) {
    lastRecoveryFailureReason = "i2c_register_write_buffer_failed";
    return false;
  }
  if (Wire.endTransmission(true) != 0) {
    lastRecoveryFailureReason = "i2c_register_write_transaction_failed";
    return false;
  }
  return true;
}

static bool setMax30102ShutdownChecked(bool shutdown) {
  static constexpr uint8_t MODE_CONFIG_REGISTER = 0x09;
  static constexpr uint8_t SHUTDOWN_MASK = 0x80;
  uint8_t mode = 0;
  if (!readMax30102RegisterChecked(MODE_CONFIG_REGISTER, mode)) return false;
  uint8_t desired = shutdown ? (mode | SHUTDOWN_MASK) :
                               (mode & static_cast<uint8_t>(~SHUTDOWN_MASK));
  if (!writeMax30102RegisterChecked(MODE_CONFIG_REGISTER, desired)) return false;
  uint8_t verifiedMode = 0;
  if (!readMax30102RegisterChecked(MODE_CONFIG_REGISTER, verifiedMode)) return false;
  if (((verifiedMode & SHUTDOWN_MASK) != 0) != shutdown) {
    lastRecoveryFailureReason = shutdown ? "shutdown_state_not_set" : "shutdown_state_not_cleared";
    return false;
  }
  return true;
}

static bool clearMax30102FifoChecked() {
  if (!writeMax30102RegisterChecked(0x04, 0) ||
      !writeMax30102RegisterChecked(MAX30102_FIFO_OVERFLOW_REGISTER, 0) ||
      !writeMax30102RegisterChecked(0x06, 0)) {
    return false;
  }

  uint8_t writePointer = 0xFF;
  uint8_t overflowCount = 0xFF;
  uint8_t readPointer = 0xFF;
  if (!readMax30102RegisterChecked(0x04, writePointer) ||
      !readMax30102RegisterChecked(MAX30102_FIFO_OVERFLOW_REGISTER, overflowCount) ||
      !readMax30102RegisterChecked(0x06, readPointer)) {
    return false;
  }
  if (writePointer != 0 || overflowCount != 0 || readPointer != 0) {
    lastRecoveryFailureReason = "fifo_register_readback_nonzero";
    return false;
  }
  return true;
}

static bool attemptMax30102Recovery() {
  // Leave the sensor shut down on any unverified step. No recovery success is
  // reported and no new acquisition is permitted until all checks pass.
  if (!setMax30102ShutdownChecked(true)) return false;
  if (!clearMax30102FifoChecked()) return false;
  if (!setMax30102ShutdownChecked(false)) return false;

  lastAcquisitionPollUs = micros();
  return true;
}

static void enterMax30102AcquisitionFault(const char *reason) {
  max30102AcquisitionFault = true;
  max30102AcquisitionHealthy = false;
  recoveryPending = false;
  pendingRecoveryReason = reason;
  invalidateAlgorithmWindow(reason);
  nextFaultReinitializeMs = millis() + FAULT_REINITIALIZE_INTERVAL_MS;
  emitError("MAX30102_ACQUISITION_FAULT", "Acquisition is paused after bounded recovery attempts; a reinitialization retry is scheduled.");
  emitSensorStatus();
}

static void requestMax30102Recovery(const char *reason, uint8_t overflowCount) {
  uint32_t nowMs = millis();
  if (max30102AcquisitionFault || recoveryPending) return;

  if (recoveryEventsInWindow == 0 ||
      nowMs - recoveryWindowStartedMs > RECOVERY_STABILITY_WINDOW_MS) {
    recoveryEventsInWindow = 0;
    recoveryWindowStartedMs = nowMs;
  }
  ++recoveryEventsInWindow;
  pendingRecoveryReason = reason;
  lastHardwareOverflowCount = overflowCount;
  recoveryPending = true;
  recoveryFailures = 0;
  nextRecoveryAttemptMs = nowMs;
  max30102AcquisitionHealthy = false;
  invalidateAlgorithmWindow(reason);
  fingerDetected = false;
  previousFingerDetected = false;
  displayDirty = true;
  displayForceRefresh = true;
  emitPpgBatch();

  if (recoveryEventsInWindow > MAX_RECOVERY_EVENTS_PER_WINDOW) {
    enterMax30102AcquisitionFault("recovery_event_limit_exceeded");
    return;
  }
  emitSensorStatus();
}

static void serviceMax30102Recovery() {
  uint32_t nowMs = millis();
  if (max30102AcquisitionFault) {
    if ((int32_t)(nowMs - nextFaultReinitializeMs) < 0) return;
    if (initializeMax30102() && attemptMax30102Recovery()) {
      max30102AcquisitionFault = false;
      recoveryPending = false;
      recoveryFailures = 0;
      recoveryEventsInWindow = 0;
      lastRecoveryFailureReason = "none";
      emitError("MAX30102_RECOVERY_SUCCEEDED", "MAX30102 reinitialization and checked FIFO reset succeeded; acquisition can resume.");
      emitSensorStatus();
    } else {
      if (max30102Initialized) {
        emitError("PPG_FIFO_RESET_FAILED", lastRecoveryFailureReason);
      }
      nextFaultReinitializeMs = millis() + FAULT_REINITIALIZE_INTERVAL_MS;
      emitSensorStatus();
    }
    return;
  }

  if (!recoveryPending || (int32_t)(nowMs - nextRecoveryAttemptMs) < 0) return;
  if (attemptMax30102Recovery()) {
    recoveryPending = false;
    recoveryFailures = 0;
    max30102AcquisitionFault = false;
    max30102AcquisitionHealthy = false;
    lastValidPpgMs = millis();
    max30102StaleReported = false;
    lastRecoveryFailureReason = "none";
    emitError("PPG_ACQUISITION_GAP", "The affected PPG window was discarded and the hardware FIFO reset was verified.");
    emitSensorStatus();
    return;
  }

  ++recoveryFailures;
  emitError("PPG_FIFO_RESET_FAILED", lastRecoveryFailureReason);
  if (recoveryFailures >= MAX_RECOVERY_ATTEMPTS) {
    enterMax30102AcquisitionFault("recovery_attempt_limit_exceeded");
    return;
  }
  uint32_t backoffMs = RECOVERY_RETRY_BASE_MS << (recoveryFailures - 1);
  nextRecoveryAttemptMs = millis() + backoffMs;
  emitSensorStatus();
}

static void failCheckedFifoAcquisition(const char *recoveryReason,
                                       uint8_t overflowCount) {
  emitError("PPG_FIFO_READ_FAILED", lastRecoveryFailureReason);
  requestMax30102Recovery(recoveryReason, overflowCount);
}

static void acquirePpg() {
  if (max30102AcquisitionFault || recoveryPending) {
    serviceMax30102Recovery();
    return;
  }
  if (!max30102Initialized) {
    static uint32_t nextRetryMs = 0;
    uint32_t retryNow = millis();
    if ((int32_t)(retryNow - nextRetryMs) >= 0) {
      initializeMax30102();
      emitSensorStatus();
      nextRetryMs = retryNow + TEMPERATURE_RETRY_MS;
    }
    return;
  }
  uint32_t nowMs = millis();
  uint32_t nowUs = micros();
  if (lastAcquisitionPollUs != 0) {
    lastAcquisitionPollIntervalUs = nowUs - lastAcquisitionPollUs;
  }
  lastFifoRecordsPending = 0;
  lastConsumedRecordCount = 0;
  lastAcceptedRecordCount = 0;
  lastRejectedRecordCount = 0;

  if (lastAcquisitionPollIntervalUs > MAX_SAFE_FIFO_POLL_INTERVAL_US) {
    requestMax30102Recovery("poll_interval_exceeded_safe_bound",
                            lastHardwareOverflowCount);
    return;
  }
  if (!verifyMax30102AcquisitionConfigChecked()) {
    emitError("MAX30102_CONFIG_UNVERIFIED", lastRecoveryFailureReason);
    requestMax30102Recovery("sensor_fifo_configuration_unverified", 0);
    return;
  }

  Max30102FifoState beforeRead;
  if (!readMax30102FifoStateChecked(beforeRead)) {
    failCheckedFifoAcquisition("fifo_state_read_failed", 0);
    return;
  }
  lastHardwareOverflowCount = beforeRead.overflowCount;
  if (beforeRead.overflowCount != 0) {
    requestMax30102Recovery("hardware_fifo_overflow", beforeRead.overflowCount);
    return;
  }
  uint8_t recordCount = hardwareFifoPendingCount(beforeRead.readPointer,
                                                 beforeRead.writePointer);
  lastFifoRecordsPending = recordCount;
  if (recordCount > MAX_SAFE_FIFO_RECORDS_PER_DRAIN) {
    requestMax30102Recovery("hardware_backlog_exceeds_safe_drain",
                            beforeRead.overflowCount);
    return;
  }
  if (recordCount == 0) {
    lastAcquisitionPollUs = nowUs;
    return;
  }

  PpgPair records[MAX_SAFE_FIFO_RECORDS_PER_DRAIN];
  if (!readMax30102FifoRecordsChecked(beforeRead.readPointer,
                                      recordCount, records)) {
    failCheckedFifoAcquisition("fifo_data_transfer_uncertain",
                               lastHardwareOverflowCount);
    return;
  }
  uint32_t readCompletedUs = micros();
  uint32_t readCompletedMs = millis();
  uint32_t completePollIntervalUs = readCompletedUs - lastAcquisitionPollUs;
  lastAcquisitionPollIntervalUs = completePollIntervalUs;
  if (completePollIntervalUs > MAX_SAFE_FIFO_POLL_INTERVAL_US) {
    requestMax30102Recovery("poll_interval_exceeded_safe_bound",
                            beforeRead.overflowCount);
    return;
  }
  lastAcquisitionPollUs = readCompletedUs;
  lastConsumedRecordCount = recordCount;

  // FIFO_DATA preserves the sensor's oldest-to-newest record order.
  uint8_t ageRecordCount = recordCount;
  uint32_t estimatedOldestAgeMs =
      ((uint32_t)ageRecordCount * effectiveSamplePeriodUs() + 500) / 1000;
  uint32_t estimatedFirstSampleUptimeMs = readCompletedMs - estimatedOldestAgeMs;
  for (uint8_t recordIndex = 0; recordIndex < recordCount; ++recordIndex) {
    uint32_t red = records[recordIndex].red;
    uint32_t ir = records[recordIndex].ir;
    ++rawSampleSequence;
    uint32_t thisSampleUptimeMs = estimatedFirstSampleUptimeMs +
        ((uint32_t)recordIndex * effectiveSamplePeriodUs()) / 1000;

    if (!validRawSample(red, ir)) {
      ++lastRejectedRecordCount;
      emitPpgBatch();
      invalidateAlgorithmWindow("invalid_raw_pair");
      ++consecutiveInvalidSamples;
      if (consecutiveInvalidSamples == 1 || consecutiveInvalidSamples % 25 == 0) {
        emitError("INVALID_PPG_SAMPLE", "MAX30102 returned a zero or out-of-range raw channel.");
      }
      continue;
    }
    consecutiveInvalidSamples = 0;
    ++lastAcceptedRecordCount;
    lastValidPpgMs = nowMs;
    max30102StaleReported = false;
    max30102AcquisitionHealthy = true;
    handleFingerState(ir >= FINGER_IR_THRESHOLD);

    if (batchCount == 0) {
      batchFirstSampleSequence = rawSampleSequence;
      batchFirstSampleUptimeMs = thisSampleUptimeMs;
    }
    if (batchCount < PPG_BATCH_SIZE) {
      batchRed[batchCount] = red;
      batchIr[batchCount] = ir;
      batchSampleSequence[batchCount] = rawSampleSequence;
      ++batchCount;
    } else {
      // Never overwrite buffered samples. Emit an explicit loss report.
      emitPpgBatch();
      emitError("PPG_BATCH_OVERFLOW", "PPG batch buffer filled before it could be emitted.");
      batchRed[0] = red;
      batchIr[0] = ir;
      batchSampleSequence[0] = rawSampleSequence;
      batchCount = 1;
      batchFirstSampleUptimeMs = thisSampleUptimeMs;
      batchFirstSampleSequence = rawSampleSequence;
    }
    updateAlgorithm(red, ir, nowMs);
    if (batchCount == PPG_BATCH_SIZE) emitPpgBatch();
  }
}

static void acquireTemperature(uint32_t nowMs) {
  if (!mlxReady) {
    if ((int32_t)(nowMs - nextMlxRetryMs) >= 0) {
      initializeMlx90614();
      emitSensorStatus();
    }
    return;
  }
  if (nowMs - lastTemperatureMs < TEMPERATURE_INTERVAL_MS) return;
  lastTemperatureMs = nowMs;
  float objectC = mlx.readObjectTempC();
  float ambientC = mlx.readAmbientTempC();
  bool valid = isfinite(objectC) && isfinite(ambientC) &&
               objectC > -70.0f && objectC < 380.0f &&
               ambientC > -70.0f && ambientC < 380.0f;
  temperatureValid = valid;
  objectTempC = valid ? objectC : NAN;
  ambientTempC = valid ? ambientC : NAN;
  displayDirty = true;
  if (!valid) {
    emitError("INVALID_TEMPERATURE", "MLX90614 returned an invalid temperature value.");
    mlxReady = false;
    nextMlxRetryMs = nowMs + TEMPERATURE_RETRY_MS;
    emitSensorStatus();
  }
}

static void printDisplayTemperature(const __FlashStringHelper *label,
                                    float value,
                                    bool valid,
                                    int16_t y) {
  display.setCursor(0, y);
  display.print(label);
  if (valid) display.print(value, 1);
  else display.print(F("--.-"));
  display.print(' ');
  int16_t degreeX = display.getCursorX() + 2;
  display.drawCircle(degreeX, y + 3, 1, SSD1306_WHITE);
  display.print('C');
}

static void applyHostDisplayCommand(const char *command) {
  HostDisplayStatus requestedStatus = HostDisplayStatus::Automatic;
  bool recognized = true;
  if (strcmp(command,
             "{\"type\":\"display_status\",\"status\":\"ready\"}") == 0) {
    requestedStatus = HostDisplayStatus::Ready;
  } else if (strcmp(command,
                    "{\"type\":\"display_status\",\"status\":\"reading\"}") == 0) {
    requestedStatus = HostDisplayStatus::Reading;
  } else if (strcmp(command,
                    "{\"type\":\"display_status\",\"status\":\"preview\"}") == 0) {
    requestedStatus = HostDisplayStatus::Preview;
  } else if (strcmp(command,
                    "{\"type\":\"display_status\",\"status\":\"auto\"}") != 0) {
    recognized = false;
  }

  if (!recognized) return;
  bool requestedActive = requestedStatus != HostDisplayStatus::Automatic;
  if (hostDisplayStatus != requestedStatus ||
      hostDisplayStatusActive != requestedActive) {
    hostDisplayStatus = requestedStatus;
    hostDisplayStatusActive = requestedActive;
    displayDirty = true;
    displayForceRefresh = true;
  }
  lastHostDisplayStatusMs = millis();
}

// Consume a bounded amount of host input after servicing the sensor FIFO.
// Status commands are short, newline-delimited control messages; malformed or
// oversized lines are ignored without affecting device-to-host NDJSON output.
static void readHostDisplayCommands() {
  uint8_t bytesRead = 0;
  while (Serial.available() > 0 &&
         bytesRead < MAX_HOST_COMMAND_BYTES_PER_LOOP) {
    int incoming = Serial.read();
    if (incoming < 0) break;
    ++bytesRead;

    if (incoming == '\n') {
      if (!hostCommandOverflow) {
        if (hostCommandLength > 0 &&
            hostCommandBuffer[hostCommandLength - 1] == '\r') {
          --hostCommandLength;
        }
        hostCommandBuffer[hostCommandLength] = '\0';
        applyHostDisplayCommand(hostCommandBuffer);
      }
      hostCommandLength = 0;
      hostCommandOverflow = false;
      continue;
    }

    if (hostCommandOverflow) continue;
    if (hostCommandLength + 1 >= HOST_COMMAND_BUFFER_SIZE) {
      hostCommandLength = 0;
      hostCommandOverflow = true;
      continue;
    }
    hostCommandBuffer[hostCommandLength++] = static_cast<char>(incoming);
  }
}

static void renderDisplay(uint32_t nowMs) {
  if (!oledReady) {
    if ((int32_t)(nowMs - nextOledRetryMs) >= 0) {
      initializeOled();
      emitSensorStatus();
    }
    return;
  }
  if (!displayForceRefresh &&
      (!displayDirty || nowMs - lastDisplayMs < DISPLAY_INTERVAL_MS)) return;
  lastDisplayMs = nowMs;
  displayDirty = false;
  displayForceRefresh = false;
  display.clearDisplay();

  display.setTextSize(1);
  display.setCursor(0, 0);
  bool max30102Error = !max30102Initialized || max30102AcquisitionFault ||
                       recoveryPending || max30102StaleReported;

  // Hardware faults retain priority over the host's workflow indicator.
  if (!max30102Error && mlxReady && hostDisplayStatusActive) {
    display.setCursor(0, 0);
    display.print(F("GOLDI DEVICE"));
    if (hostDisplayStatus == HostDisplayStatus::Ready) {
      display.setCursor(0, 20);
      display.print(F("READY"));
      display.setCursor(0, 42);
      display.print(F("Waiting for"));
      display.setCursor(0, 52);
      display.print(F("measurement"));
    } else if (hostDisplayStatus == HostDisplayStatus::Reading) {
      display.setTextSize(2);
      display.setCursor(0, 20);
      display.print(F("READING..."));
      display.setTextSize(1);
      display.setCursor(0, 48);
      display.print(F("Please remain still"));
    } else if (hostDisplayStatus == HostDisplayStatus::Preview) {
      display.setCursor(0, 20);
      display.print(F("PREVIEW ON PC"));
      display.setCursor(0, 48);
      display.print(F("Measurement finished"));
    }
    display.display();
    oledUpdateAttempted = true;
    return;
  }

  // Standalone/idle title screen. Workflow-specific screens above are unchanged.
  display.setTextSize(2);
  display.setCursor(0, 0);
  display.print(F("GOLDI"));

  display.setTextSize(1);
  display.setCursor(72, 4);
  display.print(max30102Error || !mlxReady ? F("ERROR") :
                (!fingerDetected ? F("STANDBY") :
                 (heartRateValid || spo2Valid ? F("READING") : F("MEASURING"))));
  display.drawFastHLine(0, 18, 128, SSD1306_WHITE);

  display.setTextSize(1);
  display.setCursor(31, 28);
  display.print(F("SMART VITAL"));
  display.setTextSize(2);
  display.setCursor(4, 39);
  display.print(F("MONITORING"));
  display.display();
  oledUpdateAttempted = true;
}

void setup() {
  pinMode(BUZZER_PIN, OUTPUT);
  digitalWrite(BUZZER_PIN, LOW);
  Serial.begin(SERIAL_BAUD, SERIAL_8N1);
  Wire.begin(I2C_SDA_PIN, I2C_SCL_PIN);
  Wire.setClock(100000);

  emitDeviceInfo();
  initializeMax30102();
  initializeMlx90614();
  initializeOled();
  emitSensorStatus();
  emitReady();
  startupInitializationComplete = true;
  startBuzzer(1500, 80);
}

void loop() {
  // Service FIFO first on every pass; all periodic I/O is bounded and millis-based.
  acquirePpg();
  readHostDisplayCommands();
  uint32_t nowMs = millis();
  if (hostDisplayStatusActive &&
      nowMs - lastHostDisplayStatusMs >= HOST_DISPLAY_STATUS_LEASE_MS) {
    hostDisplayStatusActive = false;
    hostDisplayStatus = HostDisplayStatus::Automatic;
    displayDirty = true;
    displayForceRefresh = true;
  }
  if (max30102Initialized && !max30102StaleReported &&
      nowMs - lastValidPpgMs > PPG_STALE_TIMEOUT_MS) {
    max30102StaleReported = true;
    max30102AcquisitionHealthy = false;
    invalidateAlgorithmWindow("sample_flow_stale");
    handleFingerState(false);
    displayDirty = true;
    displayForceRefresh = true;
    emitError("MAX30102_DATA_STALE", "No valid MAX30102 PPG samples arrived before the timeout; initialization status is unchanged.");
    emitSensorStatus();
  }
  acquireTemperature(nowMs);
  renderDisplay(nowMs);

  if (nowMs - lastAlgorithmMs >= 1000 && algorithmSamples == 0) {
    heartRateValid = false;
    spo2Valid = false;
  }
  if (nowMs - lastStatusMs >= STATUS_INTERVAL_MS) {
    lastStatusMs = nowMs;
    emitSensorStatus();
    emitReading();
  }
}
