# Goldi Health Device Firmware

Standalone Arduino firmware for the ESP32 DevKit V1 prototype. It acquires MAX30102 red/IR PPG, computes candidate heart-rate and SpO2 values using the Maxim algorithm, reads MLX90614 object and ambient temperatures, updates an SSD1306 display, and emits NDJSON on USB Serial.

**Prototype boundary:** experimental sensor acquisition only. Not for patient screening, diagnosis, maternity care, or clinical decisions. Object temperature is an infrared object reading and is not represented as core body temperature. No blood pressure estimation is implemented. The firmware neither accepts nor stores patient data.

## Hardware overview

| Component | Connection / purpose |
|---|---|
| ESP32 DevKit V1 | Arduino board selection: ESP32 Dev Module |
| MAX30102 | I2C red and IR PPG |
| MLX90614 / GY-906 | I2C infrared object and ambient temperature |
| SSD1306 128×64 OLED | I2C, address `0x3C` |
| Buzzer | GPIO 19 |
| I2C | SDA GPIO 21, SCL GPIO 22 |
| USB Serial | 115200 baud, 8-N-1, no flow control |

See [HARDWARE_NOTES.md](HARDWARE_NOTES.md) for unverified wiring and electrical considerations.

## Required Arduino libraries

The locally verified build environment contains ESP32 Arduino core **4.0.0**, SparkFun MAX3010x Sensor Library **1.1.2** (including the Maxim `spo2_algorithm` source), Adafruit GFX **2.0.0**, Adafruit SSD1306 **2.5.18**, Adafruit MLX90614 **2.1.7**, and Adafruit BusIO **1.17.4**. These versions identify the local verification environment; they are not a recommendation to upgrade or downgrade.

- ESP32 by Espressif Systems board platform (select **ESP32 Dev Module**).
- SparkFun MAX3010x Sensor Library (`MAX30105.h`).
- Maxim `spo2_algorithm.h` implementation compatible with `maxim_heart_rate_and_oxygen_saturation()` (often included in the SparkFun example set; verify the exact source/version).
- Adafruit GFX Library.
- Adafruit SSD1306.
- Adafruit MLX90614 Library.

`Wire`, `math.h`, and ESP32 Arduino core APIs are supplied by the board platform. No JSON library is used; JSON is emitted field-by-field to keep firmware dependencies limited.

## Build

1. Open `GoldiHealthDevice.ino` in Arduino IDE 2.
2. Install the libraries above and resolve any library/API differences against the installed versions.
3. Select **Tools → Board → esp32 → ESP32 Dev Module**.
4. Select the appropriate ESP32 flash/partition options for the installed board package; these were not verified here.
5. Select **Sketch → Verify/Compile**. For command-line verification, select FQBN `esp32:esp32:esp32` (ESP32 Dev Module) and use the installed board core and libraries. See the Stage 1 results in [HARDWARE_NOTES.md](HARDWARE_NOTES.md); do not treat source review alone as a successful build.

## Manual upload (later, only after bench review)

Connect the board using a known data-capable USB cable, identify its COM port in Device Manager, select that port in Arduino IDE, then use **Sketch → Upload**. If required, use the board's documented boot procedure. Firmware upload was not attempted. Confirm physical wiring and safe sensor operation before powering the prototype.

## Serial monitor

After a later approved manual upload, select the device's COM port and **115200 baud** in Arduino IDE Serial Monitor. Device output is UTF-8 NDJSON, one complete JSON object per line. Goldi may send the documented newline-delimited `display_status` commands to control the OLED; the firmware accepts no other host commands or patient data. Disconnect the Serial Monitor before another application opens the COM port.

Message definitions and nominal sample timing are in [PROTOCOL.md](PROTOCOL.md).

## Known limitations

- The MAX30102 FIFO correction is source/build verified only; the physical board and sensors have not been used for this stage.
- Sensor addresses, wiring, breakout voltage compatibility, finger threshold, actual FIFO timing, FIFO overflow recovery, and algorithm sampling assumptions need bench verification.
- The 100 Hz configured sensor rate with averaging 4 gives a **nominal calculated FIFO interval of 40,000 µs** if averaging decimates the FIFO output as expected. The code estimates oldest queued sample time from that interval and FIFO queue depth. It is not hardware-measured timing and must be checked against the chosen SparkFun library and a logic analyzer/known timing test.
- The Maxim algorithm receives 100 paired samples. Sample average 1 is technically an input-compatible experiment with the same array length, but its effective timing changes and the algorithm's rate assumptions must be verified. The default remains the supplied average 4; no setting was silently changed.
- PPG batches target 25 samples. Serial transmission and OLED I2C refresh are synchronous; throughput and possible FIFO loss must be stress-tested. The MAX30102 software ring in SparkFun 1.1.2 can represent at most three pending samples; firmware rejects over-capacity/mismatched acquisitions and invalidates the algorithm window instead of consuming potentially overwritten data.
- The raw IR finger threshold is an engineering starting point, not a validated detector or clinical rule.
- Heart rate and SpO2 algorithm validity flags do not establish accuracy, calibration, signal quality, or fitness for clinical use.
- No experimental or measured blood pressure is produced.
