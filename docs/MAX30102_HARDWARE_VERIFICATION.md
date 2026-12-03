# MAX30102 Library and Hardware Capability Verification

## Stage 1D — physical bench preparation (2026-12-03)

This section prepares a controlled procedure for the current Stage 1C sketch in
`hardware/GoldiHealthDevice/GoldiHealthDevice.ino`. It is a test plan only:
**no physical test is recorded as passed**. Do not use a patient or interpret
displayed/serialized HR or SpO2 as clinically validated.

### Evidence categories

- **Source-level verification:** firmware flow and message strings were inspected; this document records those implementation facts.
- **Compilation verification:** the prior Stage 1C note records an Arduino CLI compile (351,275 bytes program, 27,212 bytes globals, no reported warnings/errors). No compile was run for this preparation update.
- **Physical bench verification:** all cases below are pending; record results in the template. No physical test was performed for this update.
- **Clinical validation:** not performed. This prototype and its outputs are not for screening, diagnosis, treatment, or patient care.

### Required equipment and safe setup

- ESP32 DevKit V1 prototype, MAX30102 breakout, MLX90614/GY-906 breakout,
  SSD1306 128×64 OLED, intended buzzer circuit, and known data-capable USB cable.
- Computer with Arduino IDE/Serial Monitor or an equivalent serial terminal,
  set to **115200 baud, 8-N-1, no flow control**. Capture raw NDJSON lines and
  timestamps if the terminal supports logging; do not send serial commands.
- DMM for unpowered continuity and powered rail checks. Optional: logic analyzer
  or oscilloscope with high-impedance probes and a known-compatible I²C decoder.
  A programmable I²C fixture is optional only for non-destructive protocol
  stimulus by a qualified engineer; do not attach arbitrary pull-downs or drive
  the bus against powered devices.
- Nonconductive work surface, magnification, and a means to remove USB power.
  No patient or human test subject is permitted; use no clinical claims.

Before wiring, disconnect USB and all external power. Check module documentation
for each board's supply range, logic voltage, regulator, and level shifting;
breakout boards are not electrically identical. Confirm ESP32 GPIO21=SDA,
GPIO22=SCL, GPIO19=buzzer signal. Connect MAX30102, MLX90614, and OLED in
parallel to the shared SDA/SCL bus with a common ground and compatible supply.
Verify no power-to-ground short with the assembly unpowered, polarity, and
continuity. Do not connect a module's 5 V pull-ups or signals to ESP32 pins unless
that exact module's electrical design is confirmed safe for ESP32 logic. Never
apply incompatible voltage, short pins, hot-plug sensor leads, or use a powered
continuity/ohms test. Power off before making/removing sensor connections.

Firmware expects MAX30102 0x57, MLX90614 0x5A, and OLED 0x3C. A scan may verify
ACKs, but an address ACK alone does not establish identity or correct operation.
Check for duplicate addresses and pull-ups on every breakout: parallel pull-ups
combine, and excessive strength or incompatible pull-up rails can damage parts
or impair edges. The firmware starts Wire on GPIO21/22 at 100 kHz, then the
SparkFun `begin(Wire, I2C_SPEED_FAST)` call is expected from inspected library
source to set the shared bus to 400 kHz. Confirm all modules tolerate the actual
bus speed; do not change it as part of this test plan. Buzzer circuit/current
requirements are not established by source inspection; verify the intended
driver before power-up.

### Actual firmware behavior and observable diagnostics

Startup calls `Serial.begin(115200, SERIAL_8N1)`, starts Wire (21,22), sets
100 kHz, then attempts MAX30102, MLX90614, and OLED initialization in that
order in `setup()`. MAX30102 `begin()` checks part ID; `setup()` applies
the preserved configuration, and checked readback verifies FIFO average/rollover,
SpO2 mode, ADC range, sample rate, and pulse width. The firmware emits
`device_info`, any applicable `error`, `ready`, then periodic `sensor_status`
and `reading` messages (nominally every 2 s); display work is scheduled every
250 ms. MAX30102 initialization failure is retried by acquisition logic.

Each acquisition poll checks configuration, reads checked registers 0x04–0x06,
rejects a nonzero overflow count or more than three pending records, reads exactly
6×N bytes from FIFO_DATA 0x07 for N=1..3, reads/checks post-transfer pointers and
configuration, then decodes 3-byte big-endian Red followed by 3-byte IR, masked
to 18 bits. Read pointer must advance by N, with no overflow and no excessive
remaining backlog. A detected discontinuity invalidates the whole algorithm
window. Recovery checks shutdown-bit write/readback, writes zero to write,
overflow, and read pointers, verifies each is zero, then checks wake-bit
readback. Failed recovery remains paused; attempts are bounded.

Actual emitted error codes used by this procedure include
`MAX30102_INIT_FAILED`, `MAX30102_CONFIG_UNVERIFIED`, `MLX90614_INIT_FAILED`,
`OLED_INIT_FAILED`, `PPG_FIFO_READ_FAILED`, `PPG_FIFO_RESET_FAILED`,
`PPG_ACQUISITION_GAP`, `MAX30102_ACQUISITION_FAULT`,
`MAX30102_RECOVERY_SUCCEEDED`, `MAX30102_DATA_STALE`, `INVALID_PPG_SAMPLE`,
and `PPG_BATCH_OVERFLOW`. Error descriptions are sourced from firmware and can
contain internal reason strings (for example `fifo_overflow_before_read` or
`fifo_backlog_exceeds_safe_bound`). `sensor_status.ppgAcquisition` exposes
pending/consumed/accepted/rejected counts, `maxRecordsPerDrain`, recovery state
and reasons, observed overflow count, last poll interval, and window invalidation
count/reason. These fields update on status emission; there is no per-record
pointer trace, test mode, serial command interface, direct “clear/wake” command,
or separate message announcing a window invalidation. `reading` validity fields
and `ppg_batch` are the available observations. A successful `ready` alone does
not prove FIFO operation.

### Operator sequence and test cases

Perform in order. Start each case with a known safe baseline, log complete NDJSON,
and mark the result **Pending** until physically executed. For reconnect/error
cases, remove power before changing wiring and restore it only after inspection.
Normal raw signals are not expected to equal fixed numbers. Unless otherwise
stated, the safety classification is **safe with the stated power-off handling**;
cases requiring forced bus faults or register stimulus are **not safe/available
with ordinary bench wiring** and must not be improvised.

| ID | Setup and exact operator action | Expected serial/output and pass criteria | Fail criteria | Safety |
|---|---|---|---|---|
| A — Startup | With all modules wired and USB disconnected, inspect polarity/continuity, then connect USB and open terminal at 115200 8-N-1. Capture from reset for at least 10 s. | One `device_info`; `ready` reports expected sensor booleans; no initialization errors for present modules; periodic `sensor_status` and `reading`. OLED initializes/refreshes; no reboot loop. `ready` can precede periodic status. | Missing/malformed NDJSON, unexpected init error, reset loop, or present module remains false. Record exact lines; do not infer hardware identity from `ready`. | Safe after unpowered inspection; use USB only. |
| B — Bus/config readback | Run A with modules connected. Use a compatible logic analyzer/scan without changing wiring; observe addresses and repeated MAX30102 config readback/acquisition transactions. | ACKs observed at 0x57, 0x5A, 0x3C (scan results are fixture-dependent). No `MAX30102_CONFIG_UNVERIFIED`; `sensor_status` shows MAX30102 connected/operational after valid flow. Captured checked config reads match the preserved settings as decoded from source (average 4 + rollover, SpO2 mode, 4096 range, 100 Hz, 411 µs). | Missing ACK, config error, or transactions/settings inconsistent with the source expectation. Record measured bus rate, especially post MAX30102 begin (expected 400 kHz from installed library call). | Safe with high-impedance passive probes and compatible scanner; no bus driving. |
| C1/C2/C3 — one/two/three FIFO records | Normal setup; capture `sensor_status.ppgAcquisition.lastFifoRecordsPending` while allowing naturally occurring FIFO counts. Repeat observation until each count 1, 2, and 3 occurs; do not pause or inject data. | At a status snapshot showing N pending, acquisition does not report a read/reset failure attributable to that count; counters and subsequent `ppg_batch` show complete pairs only. There is no exact per-poll log, so this is only confirmable if timing of diagnostic snapshots or a passive analyzer correlates the poll. | Cannot observe N; `PPG_FIFO_READ_FAILED` / recovery at N≤3; malformed batch arrays. Mark “inconclusive” if status cadence misses the poll. | Safe, passive observation. |
| D — Pointer wraparound | Keep powered in normal continuous operation long enough for FIFO pointers to wrap multiple times (32 slots); passively capture register 0x04–0x06 and FIFO_DATA traffic. | Pointer values wrap within 0..31 and accepted samples continue in order; no pointer advance mismatch, overflow, or recovery solely at wrap. | Firmware error/recovery at ordinary wrap, invalid pointer value, or sequence/data interruption not explained by another event. | Safe, passive capture only. |
| E — Red/IR order and pairing | Use passive I²C capture at sensor and serial capture. Compare FIFO six-byte records to `ppg_batch` values, accounting for 18-bit decode and timing/batching. Keep sensor on stable non-clinical optical target (dark fixture recommended; no person). | For each correlated record, first three bytes decode to corresponding Red value and next three to IR; both arrays have matching lengths and each sample sequence aligns. Chronology is oldest-first. | Channel reversal, split/misaligned pairs, array length mismatch, or chronology reversal. No fixed physiological values expected. | Safe with passive analyzer and non-human target. |
| F — Delays/backlog | Baseline capture. First use ordinary host logging load; then, as a separate run, pause/slow the host-side serial reader only (do not send input or manipulate board), and observe any natural backlog/recovery. Never block firmware via test commands (none exist). | Under normal load, no excessive poll interval/backlog errors; `lastPollIntervalUs` stays ≤250000 and pending ≤3 in observed snapshots. If ordinary host delay causes firmware loop delay, expect `PPG_FIFO_READ_FAILED`, then `PPG_ACQUISITION_GAP` after verified recovery or `PPG_FIFO_RESET_FAILED` / fault if recovery fails; window invalidation count/reason changes in status. | Unexplained missing output, no expected diagnostics after a detected condition, or repeat fault under ordinary attached OLED/serial operation. | Safe as observation; do not induce electrical fault. Host pause may not delay firmware, so may be inconclusive. |
| G — Sensor disconnect/reconnect | With power off, disconnect only MAX30102 connector; inspect, repower, capture ≥10 s. Power off again, reconnect, inspect, repower and capture ≥40 s (fault retry can take 30 s). | On boot absent: `MAX30102_INIT_FAILED`; status indicates MAX30102 unavailable; other bus modules may remain available. On reconnected retry, expect reinitialization and eventually acquisition/status; after fault state, `MAX30102_RECOVERY_SUCCEEDED` only when reinit and checked reset succeed. `MAX30102_DATA_STALE` may appear after 2 s without valid samples. | No failure indication when absent; false success before verified transactions; no retry/recovery after reconnect within retry schedule; bus-wide failures from connector handling. Cached `connected` may remain true until a later init, so do not treat it as live presence. | Safe only power-off disconnect/reconnect. Never hot-plug. |
| H — Incomplete/failed I²C transfer | Do not cause by shorting, wrong voltage, or hot unplug. A qualified engineer may use a purpose-built isolated I²C fault-injection fixture that guarantees no overvoltage/contention and can release the bus immediately; otherwise skip. | If a safe fixture produces a failed/short acquisition transaction, expected `PPG_FIFO_READ_FAILED`, window invalidation, followed by verified `PPG_ACQUISITION_GAP` or reset failure diagnostics. Checked recovery failures report `PPG_FIFO_RESET_FAILED`; bounded persistent failures report `MAX30102_ACQUISITION_FAULT`. | A partial/failed transaction contributes a pair to `ppg_batch`, or acquisition resumes without verified recovery. Mark not run if no suitable fixture. | **Not safe with ordinary wiring; skip without qualified fault fixture.** |
| I — Overflow and invalidation | Do not intentionally fill/overwrite FIFO via blocking, shorting, or code modification. Passively observe natural backlog only. A controlled simulator/fixture is required to test nonzero overflow and >3 pending states deterministically. | When firmware observes overflow/backlog violation, it rejects data and emits `PPG_FIFO_READ_FAILED`; status reports observed count/reason and increased window invalidations; recovery should emit `PPG_ACQUISITION_GAP` only after checked reset. HR/SpO₂ validity is cleared until a fresh contiguous 100-pair window is accumulated. | Affected records accepted, window validity carried through a detected loss, or recovery success without checked reset. | Safe passive only. Deliberate overflow is unavailable/unsafe on ordinary bench. |
| J — Shutdown, clear, wake, recovery | Normal run; use only a naturally triggered recovery from safe cases F/G or a qualified fixture. Capture MAX30102 0x09 and FIFO 0x04/0x05/0x06 traffic passively. No serial command exists to request shutdown. | Sequence shows shutdown bit set/read back, pointers and overflow register written/read back zero, shutdown bit cleared/read back. Then `PPG_ACQUISITION_GAP` (ordinary recovery) or `MAX30102_RECOVERY_SUCCEEDED` (fault reinit) and status; new batches only after recovery. | Missing/mismatched readback, success message despite failed sequence, or samples accepted before recovery. | Safe passive capture; do not manually write registers. |
| K — Repeated windows with OLED/serial active | Full intended bus and OLED connected; allow continuous normal acquisition and serial capture for at least 10 minutes, without touching sensor. | Repeated `ppg_batch` with equally sized red/IR/sequence arrays, increasing sequences; periodic `sensor_status`/`reading`; display refresh; no repeated recovery or stale-data event during ordinary operation. Algorithm validity may remain false on the fixture; values are not judged clinically. | Sustained acquisition gaps/fault, malformed output, serial starvation, or OLED activity disrupting repeated acquisition. | Safe, non-clinical fixture only. |

### Missing diagnostics and testability limits

The sketch has no operator command to pause acquisition, set FIFO pointers, seed
FIFO records, request a one/two/three-record drain, deliberately delay its main
loop, force a short I²C read, trigger shutdown, or request recovery. Normal FIFO
poll and pointer states are not emitted per poll. The two-second status sample
can miss one/two/three pending records and pointer wraparound is not directly
logged. Accordingly C, D, F, H, and I may be inconclusive or require a qualified
passive capture / isolated protocol fixture; do not add test code or alter
registers in this Stage 1D procedure. Firmware does not expose the recovery
substep readbacks in serial; observe them with a passive analyzer. It cannot
detect all silent bit corruption in a complete I²C transfer. No physical test
should be called passed on source evidence alone.

Tests that cannot safely be performed with current firmware and ordinary bench
equipment: deterministic one/two/three record injection; deliberate pointer
wrap control; forced incomplete transfer; deliberate FIFO overflow; direct
shutdown/clear/wake invocation. Do not simulate these by electrical abuse.

### Test-results template

Use one row per test run. Leave actual result/pass-fail blank until physically
performed. Attach serial capture and analyzer trace filenames in Notes.

| Test ID | Date | Firmware build/version | Hardware setup | Expected result | Actual result | Pass/fail | Notes |
|---|---|---|---|---|---|---|---|
| A | | 0.1.0 / build ID: | | | | Pending | |
| B | | 0.1.0 / build ID: | | | | Pending | |
| C1/C2/C3 | | 0.1.0 / build ID: | | | | Pending | |
| D | | 0.1.0 / build ID: | | | | Pending | |
| E | | 0.1.0 / build ID: | | | | Pending | |
| F | | 0.1.0 / build ID: | | | | Pending | |
| G | | 0.1.0 / build ID: | | | | Pending | |
| H | | 0.1.0 / build ID: | | | | Pending / Not run | |
| I | | 0.1.0 / build ID: | | | | Pending / Not run | |
| J | | 0.1.0 / build ID: | | | | Pending | |
| K | | 0.1.0 / build ID: | | | | Pending | |

**Original assessment:** Read-only source inspection recording installed library/core metadata and implementation findings. The Stage 1 update below records the later firmware correction. Installed-source findings do not replace physical sensor testing or clinical validation.

> **Stage 1 update (2026-12-03):** The FIFO acquisition correction is now implemented in the firmware. The read-only findings below describe the original issue and library behavior; the implementation outcome, build result, and outstanding physical checks are recorded in [HARDWARE_NOTES.md](../hardware/GoldiHealthDevice/HARDWARE_NOTES.md). This update does not claim physical verification.

Sections describing “current firmware” or “the firmware currently” in the original assessment refer to the pre-Stage 1 baseline. They document why the correction was needed and should not be read as a description of the updated acquisition path.

## 1. Installed versions and files inspected

| Component | Installed version / location | Evidence |
|---|---|---|
| SparkFun MAX3010x Sensor Library | **1.1.2** in the Arduino sketchbook's `libraries/SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library` directory | `library.properties` contains `version=1.1.2`. |
| Maxim `spo2_algorithm` | Bundled in the SparkFun library **1.1.2**, not a separate installed Arduino library | `src\spo2_algorithm.h` and `src\spo2_algorithm.cpp` are present in that library directory. No separate `spo2_algorithm` library/version metadata was found in the sketchbook library directories. The header/source identify the Maxim MAXREFDES117 algorithm. |
| ESP32 Arduino core/platform | **4.0.0** in the Arduino data directory at `packages/esp32/hardware/esp32/4.0.0` (commonly `%LOCALAPPDATA%/Arduino15` on Windows) | `platform.txt` contains `name=ESP32 Arduino` and `version=4.0.0`. |
| Arduino CLI | Not found on PATH during this inspection | No firmware build was run. |

Primary installed source files reviewed:

- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\src\MAX30105.h`
- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\src\MAX30105.cpp`
- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\src\spo2_algorithm.h`
- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\src\spo2_algorithm.cpp`
- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\examples\Example8_SPO2\Example8_SPO2.ino`
- `...\SparkFun_MAX3010x_Pulse_and_Proximity_Sensor_Library\examples\Example9_RateTesting\Example9_RateTesting.ino`
- `hardware\GoldiHealthDevice\GoldiHealthDevice.ino`
- `hardware\GoldiHealthDevice\PROTOCOL.md`
- `hardware\GoldiHealthDevice\README.md`
- `hardware\GoldiHealthDevice\HARDWARE_NOTES.md`

The Arduino package's metadata verifies the installed version, but this inspection did not query a package registry or prove that 4.0.0 is the newest release. The core version is the installed platform version, not an electronically verified physical ESP32 board revision.

## 2. Standby, wake, initialization, and FIFO clearing

### Confirmed installed API

`MAX30105.h` declares these public methods:

- `begin(TwoWire&, uint32_t, uint8_t)` — header line 50.
- `shutDown()` and `wakeUp()` — lines 59–60.
- `available()`, `nextSample()`, and the FIFO-specific getters — lines 101–111.
- `clearFIFO()` — line 111.
- `setup(...)` — line 125.

The implementation in installed `src\MAX30105.cpp` is:

```cpp
void MAX30105::shutDown(void) {
  // Put IC into low power mode (datasheet pg. 19)
  // During shutdown the IC will continue to respond to I2C commands but will
  // not update with or take new readings (such as temperature)
  bitMask(MAX30105_MODECONFIG, MAX30105_SHUTDOWN_MASK, MAX30105_SHUTDOWN);
}

void MAX30105::wakeUp(void) {
  // Pull IC out of low power mode (datasheet pg. 19)
  bitMask(MAX30105_MODECONFIG, MAX30105_SHUTDOWN_MASK, MAX30105_WAKEUP);
}
```

These are supported in the installed 1.1.2 source. They set/clear the MAX30102 shutdown bit through I2C; they do not close USB Serial, reconstruct the C++ object, or rerun `begin()`/`setup()`. The implementation does **not** call `clearFIFO()` from either method. `wakeUp()` alone therefore is not a stale-sample flush.

The installed FIFO clear implementation (`MAX30105.cpp`, lines 328–334) is:

```cpp
void MAX30105::clearFIFO(void) {
  writeRegister8(_i2caddr, MAX30105_FIFOWRITEPTR, 0);
  writeRegister8(_i2caddr, MAX30105_FIFOOVERFLOW, 0);
  writeRegister8(_i2caddr, MAX30105_FIFOREADPTR, 0);
}
```

It resets the hardware write pointer, overflow counter register, and read pointer. It does not reset the library's separate software `sense.head` and `sense.tail` queue. Therefore, do not treat `clearFIFO()` alone as clearing samples already copied into the library's software ring. Drain that software queue with `while (particleSensor.available()) particleSensor.nextSample()` before clearing the hardware FIFO. A safe proposed standby/start sequence is described in Section 8.

### Initialization behavior

`begin()` (`MAX30105.cpp`, lines 142–163) configures the supplied `TwoWire` instance and I2C speed, then reads the part ID. It returns `false` if the part ID does not equal `0x15`; the source comment says a mismatch may indicate connectivity/power trouble. The library comments that it supports MAX30102 with the MAX30105 class. Since the expected ID is shared, a successful check does not independently prove which physical variant/module is connected.

`begin()` calls `wirePort.begin()` and `wirePort.setClock(i2cSpeed)`. The firmware calls `Wire.begin(21, 22)`, sets 100 kHz, then calls `particleSensor.begin(Wire, I2C_SPEED_FAST)`. In this installed library, `I2C_SPEED_FAST` is the 400 kHz setting used by the SparkFun example. Thus the later `begin()` changes the shared `Wire` clock from the firmware's earlier 100 kHz setting to 400 kHz (and invokes the no-argument `Wire.begin()` again). This conflicts with the current `HARDWARE_NOTES.md` description that the shared bus remains at 100 kHz. Confirm the actual bus behavior and all attached modules on the physical board; do not silently change the setting in this phase.

After a successful `begin()`, firmware `initializeMax30102()` calls `setup(...)`. `setup()` returns `void`; this library path does not give firmware a configuration-write success result. Consequently, `max30102Ready=true` proves the part-ID check passed, not that every subsequent configuration write or actual FIFO acquisition was verified.

## 3. FIFO pointers, buffering, overflow, and stale sample handling

### Hardware and software queue behavior

The library identifies the sensor FIFO registers in `MAX30105.cpp`: write pointer `0x04`, overflow counter `0x05`, read pointer `0x06`, and FIFO data `0x07` (lines 20–24). `setup()` enables FIFO rollover (lines 439–451), which means old FIFO samples can be overwritten if the host does not drain the device promptly.

`check()` (`MAX30105.cpp`, lines 592–698):

1. Reads hardware read and write pointers.
2. Computes the pending count as their difference modulo 32.
3. Reads all pending FIFO records in bursts and copies them into the library's `sense` software ring.
4. Returns the number of hardware FIFO records it read.

`available()` (`MAX30105.cpp`, lines 521–528) reports `(sense.head - sense.tail)` modulo `STORAGE_SIZE`. `MAX30105.h` defines `STORAGE_SIZE` as **4** (lines 144–154), so this is a tiny ring with at most three distinguishable queued items. `check()` can read many more hardware FIFO entries in one call and increments/wraps `sense.head` for each, without first ensuring the four-slot software ring has room. If at least four samples are copied before they are consumed, the ring can wrap and `available()` can no longer represent the full batch; samples can be overwritten/lost in software without a reliable count.

### Confirmed firmware FIFO getter mismatch

The firmware currently drains the queue like this:

```cpp
uint32_t red = particleSensor.getRed();
uint32_t ir = particleSensor.getIR();
particleSensor.nextSample();
```

In installed library 1.1.2, `getRed()` and `getIR()` are the **immediate/latest** getters (`MAX30105.cpp`, lines 530–558). Each calls `safeCheck(250)` and returns `sense.red[sense.head]` or `sense.IR[sense.head]`. By contrast, the FIFO getters `getFIFORed()` and `getFIFOIR()` return the current `sense.tail` entry (lines 560–575), and `nextSample()` advances that tail (lines 578–585).

This is a concrete mismatch for FIFO draining: `available()` and `nextSample()` walk the tail queue, but the firmware reads the head slot. If multiple software samples are pending, repeated loop iterations can read the newest slot repeatedly instead of consuming each queued pair in order. Also, the red and IR getters independently call `safeCheck(250)`, which can fetch more data between the red and IR reads; that can make the two channels refer to different FIFO records. The result can be duplicated/skipped samples, false sequence continuity, poor finger detection, and invalid or unstable algorithm results. This source-level issue is a strong candidate for the reported acquisition problems, but physical signal behavior still needs testing.

The matching FIFO access pattern in this library is to read `getFIFORed()` and `getFIFOIR()` for the same tail index, then call `nextSample()` exactly once. This is a finding and proposed correction for a later approved firmware change; no source was changed here.

### Overflow observability

- Hardware has an overflow counter register (`0x05`), and `clearFIFO()` writes zero to it.
- The installed library has no named public getter for the FIFO overflow counter. `check()` does not read that register; it only compares read/write pointers. Pointer difference modulo 32 cannot reliably reveal one or more missed FIFO wraps.
- `MAX30105.h` exposes generic `readRegister8(address, reg)`, but using it to read a raw overflow register is not a named/typed overflow API. Any such use requires checking the MAX30102 register semantics and counter behavior against the exact sensor datasheet/revision and should be documented; this assessment does not add an accessor or propose an unchecked magic-register read.
- `getINT1()`/`enableALCOVF()` concern the ambient-light-cancellation overflow interrupt, not the FIFO overflow counter. They are not a substitute for reading FIFO overflow status.
- Firmware's `PPG_ACQUISITION_GAP` compares elapsed main-loop time to 31 nominal sample periods. It signals that FIFO loss may have happened; it neither reads the hardware overflow counter nor measures an exact lost-sample count. `PPG_BATCH_OVERFLOW` is an application batch-buffer warning and is separate from the MAX30102 hardware FIFO.

### Safe stale-sample discard proposal

For a later one-shot implementation, do not call getters that poll for new readings while trying to flush. While using the existing library instance:

1. Stop normal acquisition/draining and consume any already-copied software entries by advancing `nextSample()` while `available()` is nonzero.
2. Put the sensor into `shutDown()` so it stops creating new samples while USB Serial remains open.
3. Call the supported `clearFIFO()` to reset hardware pointers and hardware overflow count.
4. Before a session, call `wakeUp()`, clear FIFO again if bench testing confirms the sequence behaves correctly, reset all firmware-side sample/algorithm/session buffers, then accept only fresh FIFO-tail pairs.
5. Do not acknowledge session acquisition as ready until fresh samples are observed.

The exact shutdown/clear/wake ordering and whether pointer writes while shutdown are reliable must be verified on the physical module. If re-running `setup()` is chosen instead, it soft-resets/reconfigures the sensor and calls `clearFIFO()`, but the installed `setup()` does not clear the library's software `sense` indices; drain that software queue first. Do not call private library internals or assume reinitialization resets it.

## 4. Effective sample timing and configured settings

The firmware sets `SENSOR_SAMPLE_RATE_HZ=100` and `SAMPLE_AVERAGE=4`. Installed `MAX30105.cpp` maps average 4 to the MAX30102 FIFO averaging bits (`setFIFOAverage(MAX30105_SAMPLEAVG_4)`, lines 439–448) and configured rate 100 to `MAX30105_SAMPLERATE_100` (lines 470–478). The source describes averaging multiple samples into each FIFO record. Therefore the nominal FIFO output cadence is `100 Hz / 4 = 25 samples/s`, or `40,000 µs` per FIFO record.

This agrees with the firmware's arithmetic and the bundled `Example8_SPO2.ino`, which states that 100 samples represent four seconds at 25 samples/s (line 86). It verifies the **configured/expected nominal rate**, not actual physical timing. The driver does not timestamp each sensor conversion, and the firmware's `firstSampleUptimeMs` is derived from queue depth times this nominal period. It remains an estimate affected by FIFO averaging behavior, polling, I2C read time, timebase resolution, and sample loss.

The Maxim header hard-codes `FreqS=25`; HR calculation uses that constant. Changing averaging from 4 to 1 while leaving configured rate at 100 would nominally yield 100 FIFO records/s while the unchanged algorithm still assumes 25 Hz. That would invalidate the HR timing assumption. Do **not** change sample average or sample rate in this work; sample average 1 is not compatible with the unchanged algorithm's fixed 25 Hz assumption without a separate algorithm/timing design.

### Physical timing verification

Use a test-only sketch/build with the same board, installed libraries, wiring, and settings. Do not print per sample during the measurement interval. Repeatedly call `particleSensor.check()`, accumulate its returned hardware-record count, and compare total records to elapsed `micros()` over a sufficiently long interval (for example, multiple 10-second windows). Log only after each window. Compare the measured average rate and jitter with nominal 25 Hz, and repeat while the OLED and normal NDJSON output are active to expose scheduling/FIFO pressure. SparkFun `Example9_RateTesting.ino` demonstrates measuring the count/time ratio using `micros()` and warns that Serial printing can slow reads and cause FIFO overflow. A logic analyzer or a verified sensor data-ready signal can provide a more direct timing check if the physical wiring/test setup supports it; this plan assigns no new pin.

Also verify estimated oldest-sample uptime against the measured interval and known capture elapsed time. Do not label the firmware's calculated timestamps as sensor-measured timestamps unless physical results support that claim.

## 5. Maxim algorithm requirements and rolling-window assessment

Installed `src\spo2_algorithm.h` contains:

```cpp
#define FreqS 25    //sampling frequency
#define BUFFER_SIZE (FreqS * 4)
#define MA4_SIZE 4 // DONOT CHANGE
```

Thus `BUFFER_SIZE` is **100**, and the function signature on ESP32 takes `uint32_t*` IR and red arrays plus an `int32_t n_ir_buffer_length` and output/validity pointers (header lines 67–92). The implementation uses `n_ir_buffer_length` for some loops but also uses fixed `BUFFER_SIZE` for its four-point moving average, threshold loop, peak detection, and related array indexing (`spo2_algorithm.cpp`, for example lines 107–129). Supply exactly 100 valid elements; the parameter does not make the algorithm safe for shorter/longer buffers. The two arrays must be the same length.

Input pairs must be synchronized: `irBuffer[i]` and `redBuffer[i]` must be the two channels from the same sample record. Preserve acquisition order from oldest to newest. Reordered, duplicated, skipped, or channel-misaligned records can corrupt both HR and SpO2 calculations. The firmware currently orders its 100-slot application ring oldest-to-newest before calling the algorithm, but the installed-library getter mismatch described above undermines the source sample stream before it reaches that ring.

The HR calculation uses `(FreqS * 60) / average_peak_interval`, so the algorithm assumes 25 samples/s regardless of the supplied buffer length. The bundled Example 8 documents 100 samples as four seconds at 25 samples/s, calculates after the first 100, then shifts 25 old samples and acquires 25 new samples before recalculating approximately once per second (lines 86–105 and 107–149).

The current firmware invokes the full calculation every accepted sample after its rolling window first fills. A mechanically repeated full recomputation is possible, but it differs from Example 8's 25-new-sample update cadence and produces highly overlapping, non-independent outputs. For one-shot capture, the minimal proposed behavior is one calculation on the completed, verified 100-pair window. Do not change the algorithm itself. Its validity flags indicate that this implementation found a result; they do not validate sensor quality or clinical accuracy.

## 6. Existing sensor problem findings

### `MAX30102_INIT_FAILED`

In this installed library, `begin()` returns false when the part ID read does not equal `0x15`. That can be caused by a missing/unpowered sensor, I2C wiring/address/bus trouble, or an unexpected part-ID response; it is not proof of one specific physical failure. It also does not report later `setup()` register-write failures because `setup()` returns `void`.

Firmware sets `max30102Ready` from `begin()`. Separately, after two seconds without an accepted raw pair, `loop()` emits `MAX30102_DATA_STALE`, sets `max30102Ready=false`, clears HR/SpO2, and later retries initialization. `emitSensorStatus()` reports `connected` and `operational` as the same `max30102Ready` boolean. Thus a successfully detected/initialized sensor that temporarily produces no accepted samples is subsequently reported identically to a sensor that failed `begin()`. The status model conflates I2C/part-ID initialization with ongoing sample-flow health. Keep separate concepts in any later firmware change (for example, initialization/connection status versus acquisition status), without claiming continuous electrical connection from a cached `begin()` result.

The `getRed()`/`getIR()` versus FIFO-tail mismatch and 4-slot software ring can also cause no/poor sample flow even while I2C part-ID initialization succeeds. Verify wiring, part ID, register configuration, actual FIFO samples, and correct tail reads separately before diagnosing a failed sensor.

### `PPG_ACQUISITION_GAP`

The warning is emitted after a `check()` when time since the prior drain exceeds `(nominalPeriod × 31)`. At 40 ms this is 1.24 seconds. The source assumes the 32-entry hardware FIFO capacity and flags possible loss based on elapsed loop time; it does not inspect overflow count. It can be a useful watchdog clue, but is not proof that an overflow happened or a measure of lost samples. The four-entry software ring can lose samples at much shorter bursts if `check()` copies more records than the software ring can represent.

### Finger detection and invalid HR/SpO2

- Firmware detects finger by `IR >= 50000` on each accepted pair. This is a single engineering threshold, without stable-time filtering, hysteresis, or signal-quality assessment. The installed SparkFun presence example also uses a raw threshold style; neither that example nor this firmware validates the threshold for the actual sensor/enclosure/population.
- Because the current code reads the software ring head instead of its FIFO tail, finger detection may repeatedly inspect a newest/stale value instead of each ordered record. Independent `getRed()` and `getIR()` polling can also impair red/IR pair synchronization.
- The algorithm cannot calculate until 100 samples have been accepted and then requires enough detected peaks for HR; SpO2 validity depends on its red/IR ratio calculations. Early invalid values and invalid flags are therefore expected. Poor placement/pressure, motion, stale/repeated samples, invalid raw values, fixed 25 Hz assumptions, or actual sensor/bus issues can also cause invalid output.
- Invalid zero/sentinel raw pairs are skipped in firmware, but currently do not reset the rolling algorithm window. A one-shot window must be invalidated/restarted after known missing or invalid samples rather than silently combining data across a gap.
- Firmware checks Maxim flags and positive HR/SpO2 outputs, but does not enforce SpO2 `<=100` before marking the result valid. Current Goldi parser does reject SpO2 above 100. This is a protocol-validation mismatch to resolve consistently in a later approved change; do not invent a new clinical threshold.

## 7. Remaining hardware and bench tests

Source review establishes supported library calls and their code paths only. The following are not verified from installed source and need the actual ESP32 DevKit V1 and sensor module:

1. Confirm exact board/module revision, wiring, power, pull-ups, I2C address, and MAX30102 part-ID response. Confirm repeated `Wire.begin()` behavior and the shared bus's actual 400 kHz setting after `particleSensor.begin()`.
2. The Stage 1 source build now succeeds with ESP32 Arduino core 4.0.0 and SparkFun library 1.1.2. Physical-board build/upload behavior remains untested.
3. Verify `shutDown()` stops conversions while leaving I2C and USB Serial usable; verify `wakeUp()` resumes conversions without losing configuration on this board/module.
4. Verify `clearFIFO()` while awake and while shutdown, including hardware pointer and overflow-counter behavior. Specifically test whether draining the library software ring first is sufficient and whether post-wake records are fresh.
5. Exercise more than three samples between calls to `check()` and validate software ring behavior. Test long I2C/Serial/OLED stalls and determine when the 32-entry hardware FIFO or four-entry library software ring loses samples.
6. Confirm the corrected `getFIFORed()`/`getFIFOIR()` path produces chronological red/IR pairing on a stable captured signal. Do not rely on calculated HR/SpO2 alone to infer pair correctness.
7. Measure FIFO output count/rate over long windows under idle, OLED refresh, NDJSON transmission, and stress. Validate 25 Hz nominal and sample timestamp error without per-sample serial printing.
8. Verify application FIFO loss detection and any hardware overflow counter reading under deliberately induced delays, then confirm the proposed one-shot behavior invalidates/restarts the whole sample window.
9. Characterize finger detection on the actual optics and sensor fixture, then evaluate invalid/valid HR and SpO2 against an appropriate reference under an approved engineering/clinical validation plan. Do not use tests to establish unapproved medical thresholds or intended use.

## 8. Safe, minimal firmware implementation plan

After the protocol/state-machine design is approved, implement only the following focused steps; leave sensor settings and algorithm source unchanged:

1. **Correct FIFO consumption:** after `particleSensor.check()`, read paired values with `getFIFORed()` and `getFIFOIR()` at the same tail, then call `nextSample()` once. Avoid the immediate `getRed()`/`getIR()` methods in a queued FIFO drain because they call `safeCheck()` and read the newest head.
2. **Separate state meanings:** track MAX30102 part-ID/configuration success separately from recent valid sample flow. Do not report `connected=false` solely because a data-stale timeout elapsed; emit a distinct acquisition-stale/failure state while retaining the last known initialization result where appropriate.
3. **Add explicit idle state:** once the approved one-shot protocol exists, drain already buffered software samples, call `shutDown()`, and clear the hardware FIFO while keeping the USB Serial port active. Service host command bytes without a blocking serial wait. No continuous PPG arrays, algorithm calls, or `ppg_batch` emission in standby unless explicitly approved for a separate research mode.
4. **Reset before a new capture:** on accepted session start, validate the sensor state, wake the MAX30102, clear stale hardware FIFO, reset all firmware-owned red/IR/sequence/algorithm/window counters, and accept only new synchronized FIFO-tail pairs. Do not trust `clearFIFO()` to reset the library's software `sense` queue; empty that queue first using its public `available()`/`nextSample()` API.
5. **Track loss honestly:** consult the exact MAX30102 datasheet for overflow-counter semantics before adding a raw-register read. If the counter cannot be verified, report only detectable loss/gap, discard the affected session window, and restart or fail it. Never claim an exact loss count from elapsed time alone.
6. **Capture one algorithm window:** preserve configured sample rate 100 and average 4. Acquire at least the exact 100 synchronized ordered samples expected by the bundled algorithm, confirm signal/finger policy separately, run the Maxim function once for the completed window, and keep HR/SpO2 validity independent. Ensure firmware and host agree on technical SpO2 field validity (`null`/false when outside the agreed wire range).
7. **Verify in stages:** compile against recorded versions; unit/host-test command and state handling; then perform bench timing, FIFO overflow, shutdown/wake, finger placement/removal, cancel, sensor failure, and repeated-session tests. Physical success must be reported separately from code/source inspection. Do not use the prototype for screening, diagnosis, or maternity-care decisions absent appropriate validation and approval.

## Summary of confirmed findings

- Installed SparkFun MAX3010x library: **1.1.2**; installed ESP32 Arduino core: **4.0.0**; Maxim algorithm is bundled in that SparkFun library version.
- Supported library APIs are `shutDown()`, `wakeUp()`, `clearFIFO()`, `getFIFORed()`, and `getFIFOIR()`. Shutdown/wake preserve the serial connection; neither implicitly clears FIFO.
- `clearFIFO()` resets hardware pointers and overflow count, but not the library's four-entry software queue.
- The hardware FIFO can roll over; `check()` ignores its overflow counter and copies into a four-entry software ring. There is no named overflow-count getter.
- Current firmware config intends 25 FIFO samples/s (100 Hz configured rate / average 4), giving nominal 40 ms spacing. Physical timing remains unmeasured. The Maxim implementation hard-codes 25 Hz.
- **Confirmed source-level concern:** current firmware calls `getRed()`/`getIR()` while consuming queued data; these read the ring head and call a polling `safeCheck`, whereas FIFO-tail accessors are `getFIFORed()`/`getFIFOIR()`. This can duplicate/skip records or desynchronize red/IR pairs and plausibly contribute to finger/algorithm failures.
- `MAX30102_INIT_FAILED` is based on `begin()`'s part-ID check; later no-sample timeout changes the same status flag, conflating initialization and sample-flow health.
- No installed-source inspection can establish physical sensor integrity, actual measured timing, clinical accuracy, or whether the observed runtime failures are fully explained by the source-level concern.

## Stage 1 implementation outcome

The firmware now consumes red and IR from the same FIFO-tail slot and advances that slot once. Before each SparkFun `check()`, it requires an empty software queue, zero overflow counter, at most three pending hardware FIFO records, and a FIFO observation interval within a 250 ms conservative bound derived from the configured 100 Hz rate. After `check()`, it validates the copied count against the ring capacity and software queue length and checks overflow and elapsed interval again before reading any queue values. Any failed condition discards the entire suspect queue, resets the algorithm window, and attempts a shutdown/clear/verify/wake recovery. Invalid raw pairs also reset the application algorithm window. The Maxim algorithm remains unchanged, its 100 synchronized-pair window and 25 Hz assumptions are preserved, and SpO2's transmitted validity now conforms to the existing host wire range `(0, 100]`.

This is a fail-closed implementation based on the installed public SparkFun API. Its bounded-poll assumption (100 Hz as a conservative maximum sensor conversion rate), overflow-counter semantics, shutdown/clear/wake behavior, and physical FIFO ordering still require bench verification. A scheduler pause longer than the bound is detected and causes discard/recovery; no exact lost-record count is claimed. There is no firmware test harness in this repository, so verification is the successful source build plus code inspection. The physical checklist remains pending.

## Stage 1B implementation update — FIFO recovery and acquisition safety

This section records the Stage 1B source correction and supersedes the earlier recovery and implementation-plan descriptions above where they differ. It does not claim physical verification.

### Retained software-ring slot at startup and recovery

The installed SparkFun 1.1.2 constructor leaves `sense.head` and `sense.tail` at their zero-initialized values. `check()` advances `head` before writing; the FIFO getters read the old `tail`; `available()` is the modulo-four head/tail difference. `clearFIFO()` resets only hardware FIFO registers, not this software ring.

Firmware now drains any publicly available software entries before MAX30102 initialization, then sets a retained-slot priming flag after each successful initialization. It also drains the public queue during recovery and sets the same flag only after the checked FIFO clear and wake sequence succeeds. On the first subsequent `check()` that reports a nonempty software queue, firmware calls `nextSample()` once without reading the tail value. It never advances an empty queue. If `check()` copied one, two, or three records, the old tail is removed and actual newly written records remain in chronological order; any newest record still hidden by the ring's sentinel slot remains available after a later `check()`. Thus the first accepted pair can be delayed by one further check. This indexing proof is based on the installed source and must still be confirmed on the physical board.

### Checked recovery I2C and limits

Recovery uses explicit ESP32 `Wire` calls against address `0x57` on the existing SDA 21/SCL 22 bus. Register-address writes and data writes are checked, `endTransmission()` status must be zero, `requestFrom()` must return exactly one byte, the receive buffer must contain exactly one byte, and `read()` must return a byte. The shutdown mode bit is verified by readback. While shut down, public software-ring entries are advanced away; FIFO registers `0x04`, `0x05`, and `0x06` are explicitly written to zero and each is read back as zero; only then is wake written and verified. Any failed or incomplete transaction/readback stops the sequence, leaves acquisition paused, and does not emit recovery success. This distinguishes an actual zero response from a missing/failed response for these recovery operations.

This does not make all acquisition I2C operations transaction-checked: the pre/post acquisition pointer and overflow observations still use SparkFun `readRegister8()`, which can return zero on a failed read. SparkFun `check()` also does not expose per-byte transaction completion. These remain source-level observability limits; no claim is made that the whole acquisition path detects every bus failure.

### Bounded retry policy

Recovery allows at most three checked reset attempts for a pending recovery, separated by 500 ms and then 1,000 ms backoff. The third failed attempt enters a stable acquisition-fault state. More than three recovery-triggering events inside a 10-second stability window also enters that fault state, even if earlier resets succeeded. Fault mode stops FIFO acquisition and schedules a sensor reinitialization attempt every 30 seconds; it does not spin on every loop. USB Serial continues to report status/errors. These are conservative prototype bounds, not clinically validated timing policy.

### Sequence and window semantics

`rawSampleSequence` advances only when a software-ring red/IR pair is actually read, including a known invalid pair that is rejected. The retained-slot discard and unknown FIFO loss do not get synthetic sample numbers. A known invalid pair is omitted from the transmitted PPG arrays, so the host's `SequenceGapCount` can represent that known omitted pair. For an unknown loss, firmware invalidates the full application algorithm window and emits an acquisition error/status diagnostic; it does not encode an invented exact loss count in sample sequence values. This remains compatible with the existing host parser, which validates arrays and computes gaps from actual `sampleSequences` values; optional `sensor_status` diagnostic fields are ignored by the parser.

The algorithm window is reset at every detected acquisition discontinuity, invalid raw pair, sensor initialization, and successful recovery. HR and SpO2 remain independently validated, with transmitted SpO2 constrained to the host's technical wire range `(0, 100]`. These software invariants are source-verified only; they do not demonstrate physiological accuracy.

### Stage 1B build and verification

- Build command used Arduino CLI 1.6.0, ESP32 core 4.0.0, SparkFun MAX3010x 1.1.2, and the installed Adafruit dependencies:

  ```powershell
  arduino-cli compile --fqbn esp32:esp32:esp32 --libraries "$env:USERPROFILE\Documents\Arduino\libraries" --build-path "$env:TEMP\GoldiHealthDevice-build" hardware/GoldiHealthDevice
  ```

- Result: successful compile; 350,879 bytes program storage (26%) and 27,220 bytes global memory (8%). No compiler warnings or errors were reported. Firmware was not uploaded.
- No firmware unit-test harness exists in the repository; no physical test was performed.
- Still required on hardware: verify startup and recovery slot priming, chronological red/IR pairs, actual output cadence, normal loop timing during OLED/NDJSON/algorithm load, deliberate delay and overflow behavior, checked shutdown/reset/wake readbacks, sensor loss/reinitialization, and repeated stable HR/SpO2 windows. In particular, measure whether 250 ms loop-boundary cases commonly produce more than three pending averaged FIFO records and cause recovery. No physical hardware result is marked passed.

## Stage 1C — checked acquisition-side FIFO integrity

This update supersedes Stage 1B acquisition details above. It does not change sensor settings or the Maxim algorithm and does not claim physical validation.

### Installed source behavior and failure mode

SparkFun MAX3010x 1.1.2 `MAX30105::check()` reads FIFO read/write pointers using `readRegister8()`, calculates the pending record count, writes FIFO_DATA (`0x07`) as the register selector, ignores `endTransmission()` status, calls `requestFrom()` in blocks, ignores the returned byte count, and assigns every `_i2cPort->read()` result into Red/IR values without testing for `-1`. Its `readRegister8()` also ignores transaction status and returns zero when `available()` is false. Thus malformed/short transfers can become zero-filled or partially composed values, and the caller receives only the calculated pointer count, not verified transfer status.

### Stage 1C implementation

The firmware now uses SparkFun only for `begin()` and the same `setup()` configuration. Immediately after setup, on every acquisition poll, and after each FIFO transfer, checked readback verifies the FIFO average/rollover, SpO2 mode, ADC range, sample-rate, and pulse-width bits expected from the unchanged settings; this catches a `setup()` write failure before assuming six bytes per record and prevents forwarding data if configuration changes during a transfer. There is one acquisition owner: direct checked ESP32 `Wire` access. No firmware call site uses SparkFun `check()`, `readRegister8()`, `getFIFORed()`, `getFIFOIR()`, `available()`, or `nextSample()` to consume FIFO data.

Before each drain, firmware reads contiguous registers `0x04`–`0x06` as a checked three-byte transfer and validates reserved bits, overflow count, and pointer difference. More than three pending records is rejected and recovered; the 32-record hardware depth is not treated as an acceptable routine backlog. For one to three records, firmware selects `0x07` and requests exactly `6 × recordCount` bytes in a single transaction. It requires the address phase to succeed, exact `requestFrom()` count, exact `Wire.available()` length, and successful reads for every byte. The MAX30102 datasheet specifies six bytes per SpO2-mode Red/IR record, FIFO_DATA repeated-address reads, and oldest-to-newest FIFO pointer behavior. Firmware decodes the first three bytes as Red and the next three as IR, matching SparkFun's current LED mode 2 `check()` ordering and the datasheet's LED1/LED2 sample layout.

After the full byte transfer, firmware performs another checked `0x04`–`0x06` state read. It requires the read pointer to advance by exactly the requested record count, no observed overflow, and no more than three pending records remaining. It decodes into a bounded local array only after those checks; only then can pairs receive sample sequence values, be added to protocol batches, or enter the 100-pair algorithm buffer. A short transfer or failed post-read verification discards the local data, invalidates the entire algorithm window, emits `PPG_FIFO_READ_FAILED`, and enters the existing verified bounded recovery. The recovery sequence itself remains checked shutdown, FIFO-register clear/readback, and checked wake. Scheduled reinitialization in acquisition-fault state also must complete that checked reset before reporting recovery success.

The configured sensor rate remains 100 Hz and averaging remains four, corresponding to nominal 25 FIFO records/s (40 ms). The poll guard remains 250 ms but is not a capacity guarantee; the separate three-record backlog limit should trigger recovery at roughly 160 ms nominal accumulation. Actual timing and Wire transaction behavior must be measured.

### Guarantees and limits

Source inspection supports that incomplete/uncertain FIFO transfers do not contribute decoded pairs; the expected configuration, read-pointer advance, and checked transfer lengths are required first. FIFO records are consumed in the hardware's oldest-first order, with red and IR kept adjacent within one complete six-byte record. Any detected overflow, state inconsistency, acquisition failure, or known raw invalid pair resets the algorithm window; no missing sample is synthesized. The C# parser remains compatible: required NDJSON fields are unchanged, added error codes `PPG_FIFO_READ_FAILED` and `MAX30102_CONFIG_UNVERIFIED` are strings, and optional `sensor_status` diagnostic fields are ignored.

Residual limitations: source inspection cannot prove the physical sensor returns the expected byte ordering, electrical bus integrity, or exact timing. I2C ACKs and byte counts detect failed/short transfers, but this device transaction has no checksum and cannot detect every silent bit corruption in an otherwise complete response. The FIFO overflow counter is saturating and can clear when a sample is popped; firmware samples it before the read and uses pointer checks afterward, but no exact loss count is claimed. A bus/device fault after a complete valid batch is naturally detected on a later transaction; earlier complete records remain real acquired records, while the failed operation invalidates the current algorithm window. No hardware test or unit-test harness was run.

### Stage 1C verification and pending bench tests

- Arduino CLI 1.6.0, ESP32 core 4.0.0, SparkFun MAX3010x 1.1.2, and installed Adafruit dependencies; target `esp32:esp32:esp32`.
- Compile succeeded: 351,275 bytes program storage (26%); 27,212 bytes global memory (8%); no warnings/errors. No upload performed.
- `git diff --check` result is reported with the implementation.
- Physical tests still required: verify register-burst and FIFO_DATA transfers on the actual module; compare captured byte order and chronology against a known pattern/reference capture; induce a disconnected sensor and short/failed reads where safely testable; verify pointer advances for one/two/three records and wraparound; deliberately exceed the three-record drain bound and hardware FIFO capacity; measure 25 Hz timing and loop intervals under OLED, serial, and algorithm load; verify overflow, full-window invalidation, bounded recovery, and repeated stable 100-pair windows. No physical result is marked passed.
