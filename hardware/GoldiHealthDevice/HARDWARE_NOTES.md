# Hardware Notes and Bench Checklist

Acquisition-specific descriptions from Stages 1 and 1B below are historical. The **Stage 1C** section at the end describes the current direct checked FIFO acquisition and supersedes the earlier software-ring drain details.

## Target and supplied pin assignments

| Signal | ESP32 DevKit V1 pin / setting | Status |
|---|---|---|
| I2C SDA | GPIO 21 | Supplied specification; not physically checked |
| I2C SCL | GPIO 22 | Supplied specification; not physically checked |
| Buzzer signal | GPIO 19 | Supplied specification; buzzer circuit/type unknown |
| OLED | I2C address `0x3C`, SSD1306 128×64 | Supplied specification; not scanned/verified |
| MAX30102 | I2C, SparkFun MAX3010x driver `MAX30105` class | Driver class is not the physical sensor model |
| MLX90614 / GY-906 | I2C default address `0x5A` in firmware | Typical library default; actual module not checked |
| USB Serial | 115200 baud, 8-N-1, no flow control | Supplied specification |

No additional pins are assigned by this firmware. It uses the ESP32 Arduino core's `tone()`/`noTone`-family buzzer support on GPIO 19. Confirm compatibility with the actual core version and buzzer circuit.

## Initialization and runtime assumptions

- `Wire.begin(21, 22)` and `Wire.setClock(100000)` are called, but the installed SparkFun `begin(Wire, I2C_SPEED_FAST)` implementation then sets the shared `Wire` clock to `I2C_SPEED_FAST` (400 kHz). The effective post-initialization bus rate is therefore expected to be 400 kHz, not 100 kHz; this source behavior was not changed and still needs physical compatibility verification with all breakouts.
- MAX30102 initialization uses `particleSensor.begin(Wire, I2C_SPEED_FAST)` and preserves supplied settings: brightness 60, average 4, LED mode 2, configured sample rate 100, pulse width 411 µs, ADC range 4096. Red LED amplitude is set to `0x0A`; green is disabled. These settings have not been experimentally optimized.
- MLX90614 is initialized at its library's default address `0x5A`. Firmware retries failed initialization on a timer.
- OLED uses Adafruit SSD1306 at `0x3C`, 128×64 on the shared `Wire` bus. Rendering shows HR, SpO2, object temperature, ambient temperature, and a compact state line; updates are limited to once per second. The library's display update returns no transfer status, so firmware records that an update was attempted and keeps OLED `operational` false rather than claiming successful pixels. Address detection, library initialization return, and physical rendering remain distinct and require hardware verification.
- MAX30102 initialization status is kept separate from sample-flow health. A sample-stale timeout clears calculated values and reports stale acquisition without changing the cached successful part-ID initialization result. A cached initialization result does not prove continuous electrical connectivity.
- The installed SparkFun MAX3010x library is **1.1.2** and the ESP32 Arduino core is **4.0.0**. The firmware reads paired queued samples with `getFIFORed()` and `getFIFOIR()` from the same software-ring tail, then calls `nextSample()` once.
- SparkFun 1.1.2 defines `STORAGE_SIZE` as 4, so its ring can distinguish at most three pending samples. Before `check()`, firmware rejects a non-empty software queue, nonzero MAX30102 FIFO overflow counter, or hardware FIFO pointer backlog above three. After `check()`, it compares the returned copied-record count with both the safe capacity and `available()` before reading any ring data. Over-capacity copies are discarded through queue advancement only; their potentially overwritten values are never read.
- During acquisition, hardware FIFO pointers and overflow count are still observed through the installed library's `readRegister8()` APIs before `check()`; those observations are not transaction-checked and a failed library read may appear as zero. During recovery, separate checked `Wire` transactions are used. A nonzero overflow counter is treated only as evidence of loss, not an exact lost-record count. Ring-capacity and pointer/count mismatches are fail-closed when observable.
- The firmware also bounds the interval between FIFO observations to 250 ms. This uses the configured 100 Hz sensor conversion rate as a conservative upper bound (25 possible conversions in 250 ms, below the 32-record hardware FIFO depth), rather than assuming the nominal averaged 25 Hz loop will always run promptly. It discards and resets the window when the bound is exceeded, and checks the completed `check()` duration before consuming data. This is not the software-ring capacity limit: at nominal 25 FIFO records/s, 250 ms may accumulate about six records, and the separate pointer backlog check should reject more than three before `check()`. The guard can therefore cause routine recovery if actual loop intervals approach its boundary; its practical operating margin must be measured under display, serial, and algorithm load.
- Startup, successful recovery, and successful sensor reinitialization set a priming flag. On the first nonempty software queue, firmware advances the tail once without reading data, discarding the retained pre-queue ring slot. This is based on the installed source's empty-constructor/advance-head-before-write behavior. If that first check copied one, two, or three records, the discard removes only the old tail slot; any remaining queued values are newly copied records in order. If no records are available, the flag remains set and the tail is not advanced. The latest sample copied by `check()` remains one record behind the software tail during normal use; estimated sample time accounts for this nominal one-record latency. This indexing behavior still needs physical confirmation.
- Recovery uses checked ESP32 `Wire` transactions rather than `readRegister8()`/`clearFIFO()` as proof of success. It verifies shutdown by mode-register write/readback, drains the public software queue, writes FIFO registers `0x04`, `0x05`, `0x06` individually, verifies successful transactions and zero readbacks, then verifies wake-up by mode-register readback. A failed transaction, short response, or nonzero readback leaves acquisition unavailable and does not report reset success. This verifies I2C transaction completion/readback, not sensor conversion quality or correctness of SparkFun `check()` FIFO data reads.
- Recovery is bounded: at most three reset attempts for a persistent I2C recovery failure, with 500 ms then 1,000 ms backoff; three acquisition-recovery events are allowed in a 10-second stability window. Further recurrence enters a stable acquisition-fault state. Fault mode retries sensor reinitialization every 30 seconds and reports status, while serial communication and other device functions continue.
- Recovery no longer adds synthetic increments to the raw sample sequence. Sequence numbers advance only for pairs read from the software ring (including a known invalid pair). Unknown FIFO loss or a stale-slot discard is reported through the acquisition error/status fields, not represented as an exact missing-sample count.
- Recovery guards are source-verified, but physical timing, I2C behavior, reset sequencing, and queue priming have not been exercised on the board. Deliberate delay, overflow, unplug, and repeated-recovery tests remain required.
- MAX30102 finger detection uses raw IR threshold 50,000 as a provisional engineering value. It needs characterization on the exact sensor, enclosure, optical geometry, and intended users. It is not a clinical threshold.
- The algorithm is called after 100 paired raw samples are available. The project must verify the bundled `spo2_algorithm.h` signature and sampling-rate assumptions against the selected source/version.

## Sample timing and sample average

The sketch preserves the supplied configured rate 100 Hz and sample average 4. It calculates nominal FIFO output period as `1,000,000 × SAMPLE_AVERAGE / SENSOR_SAMPLE_RATE_HZ`, therefore 40,000 µs for these constants. This assumes FIFO averaging acts as decimation. It does **not** assert that the FIFO effectively delivers 100 samples/second.

`firstSampleUptimeMs` is an estimate based on the FIFO sample count available at drain and this nominal interval. Measure actual sensor/FIFO timing and inspect the exact SparkFun library implementation before using the reported time for anything consequential. Polling, bus transfers, serial transmission, FIFO behavior, and device clock resolution affect the estimate.

Sample average 1 should retain the 100-element array interface used by the Maxim routine and can be explored for higher-resolution raw PPG research. However, it changes the effective output cadence, noise, and the time span represented by a 100-sample algorithm window. Confirm the algorithm's fixed sampling assumptions and compare output before enabling it. The firmware leaves the supplied average at 4.

## Verified and unverified

**Verified from the requested specification:** board target family, supplied pin numbers, sensor roles, OLED address, serial configuration, and existing sensor configuration values.

**Verified from local source/metadata:** ESP32 Arduino core **4.0.0**, SparkFun MAX3010x library **1.1.2**, and Adafruit BusIO **1.17.4**, GFX **2.0.0**, MLX90614 **2.1.7**, SSD1306 **2.5.18**. The FIFO API semantics and four-slot ring are confirmed from the installed SparkFun source. Firmware build result for this change: see the Stage 1 results section below.

**Not physically verified:** physical board revision, cable/data path, sensor modules and addresses, wiring/pullups, voltage levels, buzzer circuit, sensor initialization, I2C speed compatibility, FIFO output frequency, ring priming, checked recovery, retry behavior, finger threshold, algorithm validity/accuracy, and all measurements. No physical device test was performed for this change.

## Stage 1 FIFO acquisition correction

The original drain used `getRed()` and `getIR()`. In SparkFun library 1.1.2 these are latest/head accessors that call `safeCheck()`. The queue-based firmware loop, however, consumes from the tail with `nextSample()`. Polling twice while reading the channels could also change the head between red and IR. This could duplicate, skip, or mispair queued samples.

The corrected drain reads `getFIFORed()` and `getFIFOIR()` consecutively from the same tail, performs no polling between them, and advances once with `nextSample()`. It consumes in the library's oldest-to-newest tail order.

The four-slot ring has only three distinguishable pending entries. Firmware checks `available()`, the MAX30102 hardware read/write pointers, and overflow register `0x05` before calling `check()`. It refuses to call `check()` if the software queue is unexpectedly nonempty, hardware overflow is reported, or more than three hardware records are pending. It then checks the actual `check()` return count and post-call software queue length before reading any sample. If copied count exceeds three or does not match `available()`, no sample is read; the software queue is advanced without reading its contents and hardware FIFO reset is attempted while the sensor is in shutdown. The reset is accepted only if read pointer, write pointer, and overflow counter read back as zero. Every such event invalidates HR/SpO2 and resets the 100-pair algorithm window.

Invalid raw red/IR pairs are rejected together and invalidate the current application algorithm window, so later samples cannot bridge the known gap. The rejected pair advances the raw sample sequence because it was read as an actual pair. Unknown FIFO loss and stale software-slot discards do not create sequence increments; they are reported as acquisition discontinuities. `sensor_status` includes bounded acquisition diagnostics for checks, consumption, priming, retry/fault state, overflow counter, polling interval, window invalidation count, and reasons. These are optional additions; existing message types and required fields are unchanged.

SpO2 is considered technically valid only when the Maxim validity flag is true and its result is in `(0, 100]`, matching Goldi's existing host parser. Heart-rate validity remains independent. This is wire-range validation, not a clinical threshold or accuracy claim.

### Stage 1 build and test status

- Target: `esp32:esp32:esp32` (ESP32 Dev Module), using installed core 4.0.0 and local libraries listed above.
- Compiler/build: Stage 1B successful with Arduino CLI 1.6.0, FQBN `esp32:esp32:esp32`, installed core 4.0.0, and installed local libraries. From the repository root, run `arduino-cli compile --fqbn esp32:esp32:esp32 --libraries "$env:USERPROFILE\Documents\Arduino\libraries" --build-path "$env:TEMP\GoldiHealthDevice-build" hardware/GoldiHealthDevice` in PowerShell. Adjust the libraries path if the Arduino sketchbook is configured elsewhere. No upload was performed.
- Automated firmware tests: no existing firmware test harness was present; no separate harness was added for this focused change.
- Physical checklist below remains **not run**.

## Electrical and compatibility concerns

- Confirm each breakout's supply voltage and I/O logic compatibility with ESP32 3.3 V GPIO. Do not assume a breakout has level shifting or safe pullups.
- Confirm I2C pullup voltage and resistance when modules share SDA/SCL; avoid pullups to 5 V on ESP32 pins.
- Confirm power budget and grounding with OLED, MAX30102 LED load, MLX90614, and buzzer. Drive a buzzer only through an appropriate circuit if its current exceeds a GPIO's safe capability; circuit details were not supplied.
- Verify I2C addresses do not conflict and that all modules work at the effective post-initialization 400 kHz clock (SparkFun `begin()` changes the shared bus from the earlier 100 kHz setting). If a different clock is needed, document and bench-test the change rather than silently changing the setting.
- Verify the USB connector's data capability and the board's USB-to-UART chip/driver. Do not infer COM port or driver from board name.
- Sensor readings and MAXIM algorithm outputs are experimental. No claim of clinical equivalence, calibration, or medical validation is made.

## Bench testing checklist

1. Record exact board revision, ESP32 board-package version, each Arduino library/source version, and wiring photographs/diagram.
2. With power off, inspect wiring, supply voltages, common ground, pullups, and buzzer driver circuit.
3. Build with the selected versions; resolve API compatibility and record the compiler output.
4. Power on and verify `device_info`, `sensor_status`, `ready`, and structured error messages with each sensor disconnected in turn.
5. Verify OLED and each sensor on the shared I2C bus; check bus behavior at configured 100 kHz.
6. Capture serial output and parse every line as JSON. Confirm no debug text, no patient identifiers, matching red/IR/`sampleSequences` lengths, `sampleCount`, sequence monotonicity, and reported timing.
7. Repeatedly place and remove a finger; verify that raw red/IR pairs and sequence order remain synchronized and that invalid/no-finger readings clear the algorithm window.
8. Verify OLED refresh and NDJSON output simultaneously, then deliberately delay the acquisition loop. Confirm more than three hardware records are rejected before `check()` where detectable, that `check()` counts above capacity are discarded without reading ring values, and that overflow/reset diagnostics appear.
9. Verify algorithm-window invalidation and recovery after each detected gap, and repeat HR/SpO2 calculation attempts only on fresh contiguous windows.
10. Disconnect the MAX30102 at startup and after successful initialization. Confirm `MAX30102_INIT_FAILED` remains distinct from `MAX30102_DATA_STALE` and stale flow does not rewrite cached initialization status.
11. Characterize finger detection threshold and transition behavior on a sensor fixture; do not infer clinical validity from detection.
12. Verify invalid/missing algorithm results are null with false flags, and temperature failures are invalid rather than stale values.
13. Compare candidate HR/SpO2 against an appropriate validated reference under an approved test protocol before considering any clinical workflow.
14. For any later BP research, obtain consent and ethics review and compare estimates against a validated upper-arm cuff with participant-level validation. No BP estimate is produced by this firmware.

The initial prototype must not be used for patient screening, diagnosis, maternity-care decisions, or as a substitute for validated measurement equipment.

## Stage 1C — checked acquisition-side FIFO access

This section supersedes the earlier software-ring acquisition description above. The Stage 1C firmware does not call SparkFun `check()`, `readRegister8()`, `getFIFORed()`, `getFIFOIR()`, `nextSample()`, or `available()` for acquisition. SparkFun MAX3010x 1.1.2 is retained for `begin()` and the existing sensor `setup()` configuration only.

After SparkFun `setup()`, firmware verifies the FIFO average/rollover, SpO2 mode, ADC range, configured rate, and pulse-width register bits using checked readback. It repeats that configuration check on every acquisition poll and after each FIFO data transfer, before decoded pairs can be accepted. Before acquisition, firmware reads FIFO write pointer (`0x04`), overflow counter (`0x05`), and read pointer (`0x06`) as a checked three-byte register burst. It rejects reserved pointer bits, any observed overflow, and more than three pending records. The MAX30102 has a 32-record FIFO; the three-record drain bound is a conservative operating policy, not the hardware capacity. With the unchanged average of four and configured 100 Hz rate, nominal FIFO cadence is 25 records/s or 40 ms per record. The separate 250 ms observation deadline is not a capacity guarantee: about six records can accumulate in that interval, so the three-record bound should reject a delay around 160 ms or more at nominal timing.

For one to three pending records, firmware selects FIFO_DATA (`0x07`) and requests exactly six bytes per record in one transaction. The checked reader verifies the register-address transmission status, exact byte count returned by `requestFrom()`, exact receive-buffer length, and every byte read before decoding. It decodes consecutive Red and IR three-byte values in FIFO order into a local bounded array. A checked post-read state verifies the read pointer advanced exactly by the number of requested records and checks overflow/residual backlog before any pair is appended to a PPG batch or algorithm window. A short transfer, unreadable byte, malformed configuration or pointer, pointer-advance mismatch, overflow, or excessive backlog invalidates the whole algorithm window; no uncertain pair is accepted.

The existing recovery remains: checked shutdown, checked FIFO-register clearing/readback, checked wake, up to three recovery attempts with 500 ms then 1,000 ms backoff, acquisition fault after the retry/event limit, and scheduled 30-second reinitialization while faulted. Recovery success is not reported unless all checked operations succeed. A failed checked acquisition emits `PPG_FIFO_READ_FAILED`; unknown loss is not converted into a fabricated sample-sequence gap. Sequence increments occur only after the complete FIFO transfer and pointer checks pass.

These guarantees are source-level only. The [Analog Devices MAX30102 datasheet](https://www.analog.com/media/en/technical-documentation/data-sheets/MAX30102.pdf), FIFO sections on pages 13–16, describes a 32-record FIFO, six bytes per two-channel record, FIFO_DATA fixed-address reads, pointer behavior, and the overflow counter. Installed ESP32 core 4.0.0 `Wire` exposes transaction status, `requestFrom()` byte counts, receive-buffer length, and per-byte reads. ACK/length checks cannot detect every silent bit corruption because the device FIFO data has no checksum. Neither source inspection nor compilation proves the physical breakout’s behavior, timing, or electrical integrity. Test actual byte order, pointer advance, disconnect/short-read handling, overflow, loop timing under OLED/serial/algorithm load, and recovery on the board before any measurement testing.

### Stage 1C build status

Arduino CLI 1.6.0 compiled for `esp32:esp32:esp32` using ESP32 core 4.0.0, SparkFun MAX3010x 1.1.2, and installed Adafruit libraries. The successful Stage 1C build reported 351,275 bytes program storage (26%) and 27,212 bytes global memory (8%), with no warnings or errors. No upload or physical test was performed. The 100-pair Maxim algorithm and sensor configuration were unchanged.
