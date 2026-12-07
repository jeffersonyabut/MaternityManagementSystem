# Goldi ESP32 Serial Protocol (prototype 1.1)

Transport is USB virtual COM, 115200 baud, 8 data bits, no parity, 1 stop bit, no flow control. Device-to-host output is UTF-8 NDJSON: every output object ends with LF. The host may send the small `display_status` control command documented below. No debug text or patient data is sent.

> The acquisition-specific paragraphs below include the earlier Stage 1B implementation. The Stage 1C acquisition update at the end of this document describes the current firmware and supersedes Stage 1B software-ring details.

## Common behavior

- Every message has `type`, `deviceId` (`GOLDI-ESP32-001`), `sequence` (unsigned 64-bit-in-practice counter incremented per emitted message), and `uptimeMs` (ESP32 milliseconds since boot).
- Sequence is monotonic until reboot; this prototype does not include a boot UUID. A host must treat a new `device_info` after uptime reset as a new stream session.
- No patient, visit, or clinical-record identifiers are accepted or transmitted. Host input is limited to the display status command.
- JSON `null` is used for unavailable/invalid calculated values; associated validity booleans are `false`. Raw PPG arrays contain only acquired unsigned raw values; invalid zero/sentinel pairs are omitted and a structured error is emitted. This omission can make sample sequence gaps visible.
- Firmware emits status every 2 seconds and a reading snapshot alongside that status. Sensor/status errors are emitted when detected and may be repeated during retry.
- Host-side software should reject malformed lines, unknown message types, invalid field types, inconsistent arrays/counts, and stale streams. Firmware does not implement host acknowledgements or retransmission.

## Host display status command

Goldi may send one newline-terminated UTF-8 JSON command to coordinate the OLED with its Device Measurement Dialog:

```ndjson
{"type":"display_status","status":"ready"}
{"type":"display_status","status":"reading"}
{"type":"display_status","status":"preview"}
{"type":"display_status","status":"auto"}
```

Only the exact `type`/`status` combinations above are accepted; unknown, malformed, or overlong lines are ignored. `ready`, `reading`, and `preview` select the corresponding OLED status page. `auto` clears the host override so firmware-local sensor status is shown. Commands do not generate serial acknowledgements or alter the device-to-host sequence, sensor messages, or measurement data. The firmware consumes at most 64 input bytes per main-loop pass after servicing the PPG FIFO.

Host-selected pages have a 15-second lease. Goldi refreshes the active status every 5 seconds; if the host disconnects or stops refreshing, firmware returns to its local display. Sensor faults take precedence over host status pages. Older firmware does not parse these commands, so status synchronization requires this firmware version; existing device-to-host messages remain unchanged.

## Message types

### `device_info`

Fields: `deviceId` string, `sequence` integer, `uptimeMs` integer, `firmwareVersion` string (`0.1.0`), `board` string, `protocolVersion` string (`1.0`), `capabilities` string array.

Emitted once during boot. Board string identifies intended target, not an electronically verified board model.

### `ready`

Fields: common fields plus `max30102`, `mlx90614`, `oled` booleans. A `false` value means the library initialization did not succeed. Readiness does not imply a valid measurement or clinical readiness.

### `sensor_status`

Fields: common fields; `max30102`, `mlx90614`, and `oled` objects each include `connected` and `operational` booleans. For MAX30102, `connected` reflects the most recent successful `begin()` part-ID check and `operational` reflects whether valid sample flow has recently been observed. The cached initialization result does not prove continuous electrical connection. A stale-data timeout changes operational status and invalidates calculated values without claiming that part-ID initialization failed.

The OLED object additionally includes `initializationCallReturned` and `updateAttempted`. `connected` means an I²C address probe at configured address `0x3C` most recently received an ACK; it is a cached probe result, not continuous presence or proof of SSD1306 identity. `initializationCallReturned` records the boolean return of Adafruit SSD1306 `begin()`; in installed library 2.5.18 this is false on framebuffer allocation failure, but it does not check I²C command acknowledgments. `updateAttempted` means firmware called the library's `display()` transfer function at least once since the most recent initialization attempt. The installed `display()` returns void and ignores `Wire.endTransmission()` status, so firmware cannot verify a successful update or visible pixels. Therefore this firmware deliberately reports OLED `operational:false`; do not interpret it as proof that the panel is physically failed. `ready.oled` continues to carry the `begin()` return value for protocol compatibility and is not a physical-output verification.

The OLED uses Adafruit SSD1306 at 128×64, I²C address `0x3C`, on the shared `Wire` bus with the MAX30102 and MLX90614. In local mode firmware redraws a status line and HR, SpO2, object-temperature, and ambient-temperature values; invalid/unavailable readings render as placeholders. During the dialog it can instead show READY, READING, or PREVIEW status pages. Object temperature is not body temperature, and no simulated clinical values are sent to the OLED. `OLED_NOT_DETECTED` reports no ACK at `0x3C`; `OLED_INIT_FAILED` reports framebuffer allocation failure. A successful address probe does not prove the module is an SSD1306 or that its panel is visibly working. Display refresh is capped at once per second and is synchronous in the main loop; timing and interaction with FIFO acquisition require physical bench verification.

The firmware also emits optional diagnostic properties in `sensor_status`: `max30102.acquisitionFault`, and a `ppgAcquisition` object containing check/consumption counts, `softwareRingCapacity`, retained-slot discard count, retry/fault state, recovery reasons, overflow counter, poll interval, and window invalidation details. The C# parser may ignore these properties. `hardwareOverflowCount` is the five-bit MAX30102 overflow-counter value observed before draining; it can saturate and is not an exact count of all lost samples. Existing required fields remain present.

### `ppg_batch`

Fields: common fields; `batchSequence` integer; `firstSampleSequence` integer; `firstSampleUptimeMs` integer; `samplePeriodUs` integer; `sampleCount` integer; `fingerDetected` boolean; `red` and `ir` arrays of unsigned integer raw ADC counts; `sampleSequences` array of unsigned integers identifying each red/IR pair.

Red, IR, and `sampleSequences` elements are inserted together for each accepted sample, preserving oldest-to-newest order. Their lengths are equal and equal `sampleCount`. The target batch size is 25; current code emits a batch when it reaches 25 samples and may emit a shorter batch before discarding a damaged acquisition window. Batch sequence increments per emitted batch. Sample sequence increments only for software-ring pairs actually read, including a known invalid raw pair. Unknown FIFO loss and retained-slot discards do not create synthetic sequence increments; a separate error/status event reports the discontinuity. The host's `SequenceGapCount` therefore represents known omitted raw pairs such as a rejected invalid pair, not an exact count of samples lost during an unknown FIFO event. Every rejected raw pair produces a rate-limited `INVALID_PPG_SAMPLE` error.

The installed SparkFun MAX3010x 1.1.2 software ring has `STORAGE_SIZE=4`, which represents at most three distinguishable pending entries. Firmware checks for an empty software queue, reads the MAX30102 hardware FIFO pointers and overflow counter before `check()`, and calls `check()` only when the pending hardware backlog is at most three and no overflow is reported. It then verifies that `check()`'s returned record count is at most three and matches `available()` before consuming any entry. Any mismatch/overflow discards the affected queue and resets the algorithm window; potentially overwritten entries are never read.

The library constructor is empty, `check()` advances `head` before writing, and FIFO getters read `tail`. After startup, reinitialization, or recovery, the first nonempty queue therefore begins with the retained tail slot. Firmware discards exactly that first queue slot by calling `nextSample()` only after verifying `available() > 0`; it does not read or sequence the retained value. This preserves actual newly copied records whether `check()` returns one, two, or three. It also means normal getter delivery has one-record latency: the latest record written by `check()` becomes the tail entry on a later check. Timestamp estimation accounts for this nominal delay. This behavior is source-derived and still needs board verification.

Recovery uses ESP32 `Wire` transactions with transmit-status, received-byte-count, receive-buffer, and readback checks. It verifies the shutdown bit, drains the software queue, clears FIFO registers `0x04`–`0x06`, verifies their zero values, then verifies wake-up. It does not rely on SparkFun `readRegister8()`/`clearFIFO()` return values for proof; those APIs cannot distinguish a valid zero from a failed read. Failed verification leaves acquisition paused. Recovery is limited to three attempts with 500 ms then 1,000 ms backoff; more than three recovery events within ten seconds enters an acquisition-fault state. Fault mode retries sensor reinitialization every 30 seconds. Physical timing and recovery behavior still require board testing.

**Timing:** configuration is sensor sample rate 100 Hz and sample average 4. The firmware reports `round(1,000,000 × sampleAverage / configuredSampleRateHz)`, currently 40,000 µs (nominally 25 FIFO output samples/s if averaging decimates as expected). The tail accessor has one-record latency after priming, so the estimated oldest sample time includes that delay; it remains a calculation based on queue count and nominal period, not a measured timestamp. Verify effective FIFO timing and estimate error on the exact board before relying on it.

`PPG_ACQUISITION_GAP` is emitted after a detected discontinuity and verified FIFO reset. `PPG_FIFO_RESET_FAILED` reports a failed I2C transaction, incomplete response, or nonzero reset readback. `MAX30102_ACQUISITION_FAULT` reports that the bounded retry limit was reached; `MAX30102_RECOVERY_SUCCEEDED` reports a later scheduled reinitialization. These events invalidate the complete current 100-pair algorithm window. No synthetic sample-sequence gaps are generated for unknown losses. Serial batch output is synchronous and deliberate loop-delay tests remain necessary.

If no valid raw PPG sample arrives for 2 seconds after initialization, the firmware clears HR/SpO2 validity and reports `MAX30102_DATA_STALE`. The MAX30102 initialization/part-ID state remains separate and is not changed by this timeout. The timeout is an engineering setting and needs bench review.

### `reading`

Fields: common fields; `heartRate` number or null in BPM; `heartRateValid` boolean; `hr_sample_seq` unsigned integer identifying a newly calculated valid HR result (unchanged in snapshots that repeat the cached result); `spo2` number or null in percent; `spo2Valid` boolean; `objectTempC` number or null in °C; `ambientTempC` number or null in °C; `temperatureValid` boolean. The HR-result sequence advances independently of the common message sequence and is not reset when a result becomes invalid.

Heart-rate and SpO2 are the Maxim algorithm outputs from the latest rolling 100 contiguous synchronized red/IR pairs, subject to independent validity flags. Any known invalid raw pair or FIFO loss resets the window; the firmware does not bridge a known gap. SpO2 additionally must be in the technical wire range `(0, 100]` to be marked valid, matching Goldi's parser. This range check does not establish clinical validity. Temperature values are MLX90614 infrared object and ambient readings. An object-temperature reading is not core body temperature. Temperature validity is shared for both temperatures in this prototype.

### `finger_removed`

Fields: common fields. Emitted on a detected-to-not-detected state transition. Detection currently uses `IR >= 50000`; this is a configurable engineering threshold requiring characterization, not clinical policy.

### `error`

Fields: common fields; `code` stable string; `description` readable string; `recoverable` boolean. Implemented codes include `MAX30102_INIT_FAILED`, `MAX30102_DATA_STALE`, `MAX30102_ACQUISITION_FAULT`, `MAX30102_RECOVERY_SUCCEEDED`, `MLX90614_INIT_FAILED`, `OLED_NOT_DETECTED`, `OLED_INIT_FAILED`, `INVALID_PPG_SAMPLE`, `PPG_BATCH_OVERFLOW`, `PPG_ACQUISITION_GAP`, `PPG_FIFO_RESET_FAILED`, and `INVALID_TEMPERATURE`. Current emitter marks errors recoverable; actual recovery depends on sensor and bus behavior.

## Invalid data and expected serial behavior

- Invalid calculated HR/SpO2 and temperatures use JSON null with a false validity flag; zero is never used as a placeholder.
- If raw red or IR is zero or `UINT32_MAX`, that pair is not placed in the batch; both channels remain synchronized, the current algorithm window is invalidated, and a rate-limited `INVALID_PPG_SAMPLE` error is emitted. The raw sample sequence still advances.
- Firmware sends no unstructured text on Serial. It parses only the bounded host display status commands documented above.
- A host should treat unplug as a transport disconnect, discard a partial line, and start a new session/handshake after reconnect. Firmware restarts with `device_info` when power/USB serial reset causes a reboot; it does not proactively detect host reconnection while continuing to run.
- The current firmware has no device-side queue retransmission, checksum, or host acknowledgement. UART/USB transport errors and exact FIFO overflow counts are not reported by an independent mechanism.

## Stage 1C acquisition implementation update

The Stage 1C firmware supersedes earlier software-ring acquisition details in this document. It uses SparkFun MAX3010x 1.1.2 for initialization/configuration but does not call the library FIFO polling, software-ring, or FIFO getter APIs. After `setup()`, and on every acquisition poll plus after each FIFO data transfer, checked readback verifies the configured average/rollover, SpO2 mode, ADC range, 100 Hz rate, and 411 µs pulse-width bits. Acquisition reads checked MAX30102 FIFO state registers `0x04`–`0x06`, then makes one checked read of exactly six FIFO_DATA (`0x07`) bytes per record, for at most three records per drain. It requires successful address transmission, exact `requestFrom()` and receive-buffer lengths, successful reads of every byte, an exact expected read-pointer advance, no observed overflow, and no excessive remaining backlog before exposing decoded red/IR pairs.

`sensor_status.ppgAcquisition` now reports `lastFifoRecordsPending`, `lastConsumedRecords`, accepted/rejected pair counts, `maxRecordsPerDrain`, recovery state/reasons, observed overflow counter, poll interval, and window invalidations. The previous `softwareRingCapacity`, retained-slot discard, and ring-priming diagnostic fields are no longer emitted. The current C# parser requires only the existing sensor `connected`/`operational` fields and ignores these optional diagnostics. `PPG_FIFO_READ_FAILED` and `MAX30102_CONFIG_UNVERIFIED` are additional `error.code` values; the parser preserves error codes as strings and does not require a fixed code list.

Every uncertain read, pointer mismatch, overflow, over-bound backlog, or excessive observation interval invalidates the algorithm window and enters the existing bounded checked recovery path. Sequence numbers advance only after complete FIFO transfer and pointer validation; unknown losses remain explicit diagnostics without synthetic sequence gaps. The 250 ms observation bound remains, while the direct drain limit is three records (about 120 ms nominal accumulation at 25 records/s). Physical I2C behavior and timing have not been verified.
