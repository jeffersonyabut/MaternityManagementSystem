# Goldi One-Shot Automatic Vital Measurement — Proposed Design

**Status:** Read-only assessment and proposal. This document does not approve protocol fields, sensor thresholds, measurement criteria, or clinical use. No firmware or application code was changed for this assessment. All additions below are proposals pending review by the hardware team, Goldi team, and clinic.

## Objective and workflow boundary

Support a nurse-initiated, finite measurement session over the existing USB Serial connection. The ESP32 remains connected while idle, acquires only during an accepted session, and returns to standby after a terminal result. Goldi presents one completed candidate for nurse review. Manual entry remains available, and neither the device nor the transport writes clinical records.

Only heart rate and SpO2 currently map to matching fields in `VitalSign`. The MLX90614 provides infrared object and ambient temperatures; object temperature is not established as core/body temperature, so neither temperature should populate `TemperatureCelsius` in the proposed clinical workflow without separate clinical validation and approval. No blood-pressure estimate is proposed.

## 1. Current architecture and findings

### Stage 1C acquisition update

The existing firmware acquisition path has since been changed: it no longer calls SparkFun `check()` or consumes the library software ring. SparkFun remains responsible for sensor initialization and the same configured setup. Checked register readback verifies the configured FIFO averaging, SpO2 mode, ADC range, sample rate, and pulse width. Firmware then reads checked MAX30102 FIFO pointer/overflow state, requests complete six-byte Red/IR records from FIFO_DATA, checks returned byte counts and every byte, and verifies the expected read-pointer advance before forwarding any pair. The direct drain is limited to three records, and any uncertain transfer or pointer/overflow inconsistency invalidates the algorithm window and enters the existing bounded recovery path. This update changes only the current acquisition implementation; the one-shot protocol and state machine described below remain proposals and are not implemented.

### Firmware behavior today

Source: `hardware/GoldiHealthDevice/GoldiHealthDevice.ino`.

- `setup()` starts Serial at 115200 8-N-1, initializes I2C and all three sensors, then emits `device_info`, error/status messages as applicable, and `ready`.
- `loop()` continuously calls `acquirePpg()`, periodically reads the MLX90614, refreshes the OLED, and emits `sensor_status` plus `reading` every two seconds. There is no idle/standby measurement state and no parser for host commands.
- `initializeMax30102()` applies the existing configuration: LED brightness 60, sample average 4, LED mode 2, configured rate 100 Hz, pulse width 411 µs, and ADC range 4096. This plan does not recommend changing those settings.
- `effectiveSamplePeriodUs()` calculates 40,000 µs from `1,000,000 × sampleAverage / configuredRate`. The code and `PROTOCOL.md` correctly describe this as nominal: the effective FIFO output timing has not been verified against the exact SparkFun library and physical device.
- `acquirePpg()` directly reads checked FIFO state and up to three complete six-byte Red/IR records from MAX30102 FIFO_DATA. It verifies transaction status, exact byte counts, each byte read, read-pointer advancement, overflow, and remaining backlog before accepting any pair. Accepted pairs enter synchronized batches of 25; `ppg_batch` is still emitted continuously, whether a nurse requested a measurement or not.
- Finger presence is currently `IR >= 50000`. It changes immediately based on a single accepted sample; there is no debounce/hysteresis or independent signal-quality classification. The threshold is documented in the firmware as an engineering starting value, not a validated criterion.
- `updateAlgorithm()` fills synchronized 100-element red and IR arrays and calls `maxim_heart_rate_and_oxygen_saturation()` on the latest 100 after each subsequent accepted pair. HR and SpO2 validity remain independent, with SpO2 constrained to the host's technical range `(0, 100]`. These flags do not establish signal quality or clinical accuracy.
- Invalid raw pairs and any uncertain FIFO acquisition invalidate the algorithm window; the window is not bridged across a known or suspected gap. Complete pairs receive sequence numbers only after checked transfer and pointer validation. Unknown loss is reported diagnostically, without inventing an exact missing count.
- FIFO overflow is checked through a checked pointer/overflow register read before acquisition. A post-read checked state validates pointer advancement and observable overflow. The drain is limited to three records, below the hardware's 32-record capacity. Physical overflow timing and short-transfer behavior still require bench verification.
- `PPG_STALE_TIMEOUT_MS` marks the MAX30102 unavailable after two seconds without a valid raw pair and tries sensor initialization again. That is a sensor recovery path, not a measurement-session timeout.
- `emitReading()` reports null plus independent validity flags; temperature has a shared validity flag for object and ambient readings. `finger_removed` is emitted only on a detected-to-not-detected transition. Sensor errors and periodic status continue during current continuous acquisition.
- Temperature readings are infrared object and ambient values. Current firmware does not calculate blood pressure.

### Current firmware protocol

`hardware/GoldiHealthDevice/PROTOCOL.md` defines prototype 1.0, UTF-8 NDJSON over 115200 8-N-1, with common device ID, monotonically increasing emitted-message sequence, and device uptime. Existing device-originated message types are `device_info`, `ready`, `sensor_status`, `reading`, `ppg_batch`, `finger_removed`, and `error`.

The protocol explicitly says firmware does not parse incoming commands, does not acknowledge commands, does not retransmit, and has no boot UUID. It describes `reading` as a snapshot from the rolling 100 valid red/IR samples. These facts mean one-shot command messages are a protocol extension and cannot be sent successfully to the current sketch.

### Current C# transport and parsing

- `MaternityManagementSystem/Services/Esp32SerialService.cs` owns the COM port. It uses one dedicated `TaskCreationOptions.LongRunning` worker and blocking `SerialPort.Read(...)` with a 250 ms finite read timeout. `TimeoutException` means idle; cancellation followed by port close stops the reader. It preserves the existing framing, parser, sequence checks, lifecycle logs, and communication-error events.
- `ConnectAsync()` opens the selected port and starts that sole reader. `DisconnectAsync()` cancels, closes, awaits the worker, and disposes it. A static active-port claim prevents another `Esp32SerialService` instance from opening the same port inside the process.
- `HandleLine()` passes complete lines to `Esp32ProtocolParser`, then publishes typed events. `AcceptSequence()` checks per-device message sequence and uptime/reboot behavior. The parser bounds and validates NDJSON messages and PPG arrays, and reduces PPG batches to `PpgBatchMetadata` instead of retaining raw arrays.
- `MaternityManagementSystem/Models/Device/Esp32Messages.cs` contains device-originated records only. Measurement records have no session ID, and there are no command or in-progress/completed session records.
- `IEsp32SerialService` currently exposes connect/disconnect and incoming events, but no serialized command-write method. There is no second reader and one must not be added for the proposed feature.
- `HardwareDiagnosticsViewModel` subscribes to those events, marshals updates with its UI dispatch delegate, and presents continuous readings, stale state, and PPG metadata. It owns/disposes the service instance supplied to that diagnostics surface. It is a diagnostics UI, not a one-shot registration workflow; reusing it as a second serial owner would risk competing port ownership.

### Current vital-sign registration path

- `Models/VitalSign.cs` has nullable fields for blood pressure, HR, respiratory rate, temperature, SpO2, weight, and fetal HR, plus the selected `PrenatalVisitId`, recorded/created/updated timestamps, notes, and archive state. It has no device source or signal-quality fields.
- `Views/VitalSignRegistrationView.xaml(.cs)` is constructed with a specific `PrenatalVisit`. Its code-behind creates `VitalSignService`, `VitalSignRepository`, `PrenatalVisitRepository`, `AuthorizationService`, and `VitalSignRegistrationViewModel` for that visit.
- `ViewModels/VitalSignRegistrationViewModel.cs` currently exposes editable manual-entry strings. `SaveAsync()` parses them, builds one `VitalSign`, and calls `VitalSignService.CreateVitalSignAsync`. It has no device or measurement-session behavior.
- `Services/VitalSignService.CreateVitalSignAsync()` verifies the authenticated session, verifies the selected visit, calls `VitalSignValidator.Validate`, timestamps the entity, creates the audit record, and delegates to the repository. `VitalSignRepository.AddAsync()` persists the vital sign and audit record in one transaction.
- `VitalSignValidator` requires at least one value, paired blood-pressure fields, positive HR and other applicable values, SpO2 greater than 0 and at most 100, and a non-default recording time. This is current technical/data validation; no new device thresholds or clinical policy should be inferred from it.
- Manual inputs and the current Save path should remain available. A device result must be an explicitly reviewed draft in the already selected visit, and only an explicit user action may copy supported fields into the editable form. Final Save must continue through `SaveAsync()` and the existing service/repository/audit path.

### Existing integration-plan status

`docs/HARDWARE_INTEGRATION_PLAN.md` contains useful prior safety boundaries and a proposed device-to-reviewed-draft data path. Some statements are now stale: it says no `.ino` was available, proposes a cancellable `ReadAsync` reader, and describes a continuous device-reading integration that predates the current blocking dedicated reader and this one-shot direction. It should be reconciled in a later approved documentation update; it was not changed in this read-only assessment.

## 2. Proposed firmware state machine

Use a single active session at a time. Keep USB Serial service, command parsing, device status, OLED, and temperature behavior independent of whether PPG acquisition is active.

| State | Behavior and allowed transitions |
|---|---|
| `BOOTING` | Initialize existing hardware with existing settings; emit `device_info`, sensor status, and existing `ready`. Then enter `STANDBY` if MAX30102 is usable, otherwise `ERROR_STANDBY`. |
| `STANDBY` | Keep USB Serial open and service incoming command bytes. Do not drain/calculate/transmit PPG continuously. Put the MAX30102 into its supported low-power/shutdown state if the installed library and device behavior are verified. Continue appropriate status/OLED/temperature behavior. A valid `measurement_start` claims its `sessionId`; otherwise remain idle. |
| `STARTING` | Confirm required sensor state, clear/flush device FIFO as supported, reset all session-local red/IR/sample-sequence and algorithm buffers, counters, finger debounce/quality state, and timers. Acknowledge with `measurement_started` only after the device has accepted the session and resumed acquisition. If unavailable/busy, emit a matching terminal `measurement_failed`. |
| `WAITING_FOR_FINGER` | Acquire only for the active session. Require a stable finger indication and a hardware-team-defined signal-quality gate before counting the capture window. Send bounded `measurement_progress`. No patient data is present in firmware messages. |
| `CAPTURING` | Accumulate ordered, paired valid samples into a bounded window. Current Maxim call requires the existing 100-element arrays; initially target at least 100 valid pairs for that call, while separately validating signal stability/window duration. On detected FIFO overflow, invalid pair, missing sequence, or loss of quality, discard/reset the session window and either return to `WAITING_FOR_FINGER` under a bounded retry policy or terminate with a specific failure. Never calculate from a knowingly discontinuous window. |
| `FINALIZING` | Run the existing Maxim algorithm on the accepted full window; validate HR and SpO2 independently using algorithm validity flags and technical protocol checks. Collect temperature independently if available. Emit exactly one matching `measurement_complete` containing nullable values and independent validity flags. Do not fabricate or zero-fill invalid values. |
| `CANCELLING` | Stop accepting new samples for the session, clear buffers, acknowledge `measurement_cancelled`, and return to standby. Define command/completion race behavior: one terminal response wins; if completion was already emitted, cancellation must not reinterpret it as cancelled. |
| `STANDBY` / `ERROR_STANDBY` | After any terminal result, clear session-local buffers and return to idle without closing USB Serial. Sensor recovery may be attempted using verified library APIs; report failure distinctly and do not claim ready while acquisition cannot run. |

### Standby and FIFO guidance

The desired design is software state gating plus the MAX30102's documented low-power/shutdown mode, not repeatedly reinitializing the USB connection. Verify the installed SparkFun library's shutdown/wake methods and register/FIFO semantics before choosing the exact call. If no safe library operation is available, implement the mode using a reviewed driver-supported mechanism; do not guess register values in this plan. Reinitialize or wake the sensor, clear stale FIFO data, and verify fresh samples before acknowledging capture.

Do not call the FIFO drain while standby and then treat old queued values as a new session. On session start, flush/reset FIFO and clear all application buffers before counting samples. During active acquisition, check the vendor FIFO overflow indicator/counter if available. If the exact library hides overflow, use sequence/timing evidence to mark loss as detectable-but-not-countable; invalidate the window and report `fifo_overflow` or `sample_loss` rather than silently accepting it. Recovery must establish a fresh synchronized red/IR window before calculation.

### Sample count and signal quality

The only code-supported minimum for the existing algorithm call is 100 paired input elements. At the nominal documented 40 ms FIFO interval that is approximately four seconds, but actual timing is unverified. Treat 100 as a software buffer/API minimum, not a clinically validated acquisition duration or accuracy guarantee. Hardware engineering must test the algorithm's sampling assumptions, stable-window duration, motion tolerance, and reference-device agreement.

Current finger detection is a single raw IR threshold; there is no quality metric. Proposed measurement progress should report at least `fingerDetected`, `validSampleCount`, `requiredSampleCount`, and a conservative `signalQuality` enum (`waiting`, `acceptable`, `poor`, or `unknown`). The hardware team must define and verify stable detection/debounce/hysteresis and any pulse/saturation/continuity tests. Do not invent numerical quality thresholds or equate `acceptable` to clinical validity. A sample window with no verified quality gate must remain engineering-only and must not be presented as a clinically accepted measurement.

## 3. Proposed serial command/response protocol

**Proposal only; protocol version and exact names/fields require joint approval.** Keep existing USB settings and NDJSON framing: UTF-8, one complete JSON object per LF-terminated line, 115200 8-N-1, no flow control. Preserve the existing common device fields on device-originated events: `deviceId`, monotonic `sequence`, and `uptimeMs`. Do not include patient names, IDs, visit IDs, or clinical records in any command or device message.

Use a Goldi-generated random UUID `sessionId` for every attempt. The ESP32 echoes it on every session-scoped acknowledgment, progress, sample-batch (if enabled), and terminal event. Never reuse it. Only a matching active session from the currently connected device stream can advance the UI. A new session gets a new UUID even when retrying the same patient/visit.

### Message set

| Direction | Type | Proposed purpose and fields |
|---|---|---|
| ESP32 → Goldi | Existing `device_info`, `ready`, `sensor_status` | Keep existing startup/readiness types. Reuse `ready`; do not add a synonymous `device_ready` message unless a separate boot/recovery semantic is approved. `ready` means initialized/available, not measuring or medically validated. |
| Goldi → ESP32 | `measurement_start` | `{ "type":"measurement_start", "protocolVersion":"1.0", "sessionId":"<UUID>" }`. No patient data. One outstanding session only. |
| ESP32 → Goldi | `measurement_started` | Common device fields plus `sessionId`; emitted after command validation and acquisition setup/FIFO reset/wake succeed. If it cannot start, send a matching `measurement_failed` with a stable code. |
| ESP32 → Goldi | `measurement_progress` | Common fields plus `sessionId`, `stage` (`waiting_for_finger`, `checking_signal`, `capturing`), `fingerDetected` boolean, `signalQuality` enum, `validSampleCount`, and `requiredSampleCount`. Send on state/count milestones or a modest rate-limited cadence, not once per sample. |
| Goldi → ESP32 | `measurement_cancel` | `{ "type":"measurement_cancel", "protocolVersion":"1.0", "sessionId":"<UUID>" }`. Cancel only the matching active session; unknown/old IDs must not affect a newer session. |
| ESP32 → Goldi | `measurement_cancelled` | Common fields plus matching `sessionId`, after sampling stopped and buffers cleared. If the device already emitted `measurement_complete`, retain that terminal outcome and do not emit a conflicting cancellation result. |
| ESP32 → Goldi | `measurement_complete` | Common fields plus `sessionId`, `measuredAtUptimeMs`, `heartRate` number/null, `heartRateValid` boolean, `spo2` number/null, `spo2Valid` boolean, `objectTempC` number/null, `ambientTempC` number/null, `temperatureValid` boolean, and explicit signal-quality/algorithm status fields agreed by the teams. Null requires the corresponding false validity flag. HR and SpO2 validity are independent. This is one terminal result per session. |
| ESP32 → Goldi | `measurement_failed` | Common fields plus `sessionId`, stable `code`, readable `description`, and optionally `retryable`. Proposed codes: `busy`, `sensor_unavailable`, `start_failed`, `finger_timeout`, `finger_removed`, `signal_quality_failed`, `fifo_overflow`, `sample_loss`, `acquisition_timeout`, `algorithm_invalid`, and `cancelled` only if cancellation is represented as failure rather than `measurement_cancelled` (choose one convention). Failure is terminal for that session. |
| ESP32 → Goldi | Existing `error` | Retain for device-wide errors outside a particular session. Session-scoped failures should use `measurement_failed` so Goldi can correlate them. |

Optional raw data: routine one-shot registration should not require `ppg_batch` transmission or retain a raw PPG history in Goldi. If an approved engineering/research capture mode needs raw batches, send them only during an explicitly enabled capture, tag each with `sessionId`, preserve sequence/count validation, and keep them out of clinical records. Do not implement BP estimation.

### Host parsing, command writes, and session safety

- Extend the existing parser/model switch for proposed incoming types; strictly validate UUID shape, required session IDs, message type, sequence/uptime, enum values, numeric finiteness/ranges, and validity/value consistency. Treat protocol parsing validity separately from clinical validity.
- Extend `IEsp32SerialService` with a serialized command-write operation. The same `Esp32SerialService` instance remains the only COM-port owner and the only incoming reader. Its dedicated blocking reader continues to frame all device messages; no UI code, command handler, or second service reads from the port. Serialize outbound NDJSON writes through the service so command lines cannot interleave. Keep writes short, bounded, and off the WPF dispatcher.
- A session coordinator/ViewModel subscribes to parsed events and sends start/cancel through that service. It does not create another `SerialPort`. A single active session guard prevents simultaneous start commands from the UI.
- Accept a session event only when its `deviceId`, current device stream/connection, and `sessionId` match the active session. Require the matching `measurement_started` before treating progress/completion as belonging to the active request. Reject/record mismatched, duplicate, old-sequence, or terminal-after-terminal events. Do not complete a future session from a late response.
- On disconnect, port error, device reboot (sequence/uptime reset or new `device_info`), or connection replacement, invalidate and clear the active session and candidate. Never carry a pending session across reconnect. A host-generated UUID plus the connection's device/sequence tracking prevents stale replies from a prior attempt being applied to a new attempt; a separate firmware boot UUID is optional if later testing finds reboot ambiguity.
- Current `Esp32SerialService.AcceptSequence()` handles device message sequence/reboot per stream; session tracking should build on that state, not replace it. Existing callbacks isolate subscriber exceptions. Keep UI property changes marshalled through the established dispatcher mechanism.

## 4. Proposed nurse dialog states and transitions

Open the automatic option only from the existing registration view, which is already bound to a specific prenatal visit. The nurse must not choose or change a patient implicitly. Keep the manual form accessible and unchanged when the device is unavailable or an attempt fails.

1. **Standby / connect:** show discovered COM port and device status. Do not auto-connect on app startup or dialog open. Wait for `device_info`/`ready` after connection before enabling Start.
2. **Instructions:** nurse chooses Automatic Device Measurement; explain fingertip placement and that the result is a candidate for review. Start creates one new `sessionId` and sends one command.
3. **Starting:** wait for matching `measurement_started` with a bounded start-ack timeout. Ignore unrelated device messages for session completion.
4. **Place finger / signal check:** present `measurement_progress`; show stable finger and signal status as reported. If no stable/acceptable signal before the approved timeout, show a recoverable failure and allow a fresh session.
5. **Capturing:** display coarse progress from valid samples only. Do not display rolling HR/SpO2 as a completed result. Reset/restart or fail on known sample loss according to the approved firmware policy.
6. **Finalizing:** wait for one matching terminal event. Keep cancellation available until completion wins the terminal race.
7. **Review result:** show HR and SpO2 independently; `--` for invalid/null values. Clearly show capture time, device identity/status, quality caveat, and object/ambient temperature as infrared readings only. Do not map object temperature into the clinical body-temperature field. Nurse may accept supported values, reject them, or retry.
8. **Draft in registration:** only after explicit nurse action copy valid supported HR and/or SpO2 to their existing editable fields (without overwriting unrelated manual fields silently). If a field is invalid, leave that field unchanged or clear it only after a clearly confirmed replace action; never turn invalid into zero. The nurse can continue manual entry.
9. **Save:** explicit existing Save action continues through `VitalSignRegistrationViewModel.SaveAsync()` → `VitalSignService.CreateVitalSignAsync()` → validator, authorization, audit, and repository. Device completion alone never writes to the database.
10. **Cancel/retry/close:** send `measurement_cancel` for an active session and await `measurement_cancelled` or a bounded cancellation timeout. On dialog close, disconnect, or device failure clear the candidate and invalidate the session. Do not auto-reconnect. A later attempt must get a new UUID.

## 5. Error handling and cancellation

| Condition | Proposed device/host response |
|---|---|
| Start arrives while busy or sensor is not ready | Do not replace active session. Return a correlated `measurement_failed` (`busy` or `sensor_unavailable`) for requested ID. Keep existing session state intact. |
| No finger / poor signal beyond approved timeout | Terminal `measurement_failed` with `finger_timeout` or `signal_quality_failed`; clear session buffers and return to standby. Timeout duration and quality criteria need engineering/clinic agreement. |
| Finger is removed during capture | Invalidate all samples in the active window. Either return to `WAITING_FOR_FINGER` for a bounded grace period or fail `finger_removed`; choose explicitly and test. Do not calculate from a partial window. |
| Invalid raw sample, sequence gap, or FIFO overflow | Mark the window discontinuous. Reset it and reacquire within a bounded retry budget or fail with `sample_loss` / `fifo_overflow`. Report count only if the driver exposes a trustworthy count. |
| Sensor bus/read failure or sensor unavailable | Stop the session, emit matching `measurement_failed` plus appropriate device-level `error`/`sensor_status`, and attempt only verified recovery. Do not send `measurement_complete` for that session. |
| Algorithm returns one or both metrics invalid | Complete the session if the capture itself is valid; encode each unavailable metric as JSON `null` with its own flag false. One valid metric must not depend on the other. Do not replace with zero. The exact policy for both invalid should be agreed (prefer `measurement_failed: algorithm_invalid` if no usable result). |
| Host cancels | Send cancellation with current `sessionId`. Device stops capture, clears arrays, returns `measurement_cancelled`, and enters standby. Host disables duplicate cancellation/start while pending. |
| Cancellation races with completion | Device emits only the terminal state that won. Host processes one matching terminal event once. After host cancellation is locally finalized, any delayed completion for that ID is logged/ignored and cannot populate a new session. |
| Missing start/progress/terminal response | Host-side per-phase timeout ends the attempt, sends best-effort cancel if connected, clears candidate, and marks session abandoned. A late response cannot match a later UUID. Do not auto-reconnect. Timeout values require review. |
| Malformed JSON, unknown type, wrong session, duplicate/old sequence | Existing serial framing/parser handles malformed input and diagnostics; add typed protocol errors for invalid command-response fields. Do not crash the sole reader or change UI/session state. Keep bounded logs; do not log patient data. |
| USB disconnect or ESP32 reset | Existing reader reports transport error and connection state. Clear active session and candidate. A reconnect starts a new protocol stream/ready handshake and never revives the old request. |

## 6. Ordered implementation phases and affected files

All phases below are future work and require review/approval before implementation. Do not change clinical thresholds or sensor configuration as part of protocol plumbing.

### Phase A — Confirm design and bench behavior

- Hardware team confirms SparkFun library and ESP32 core versions, sensor wake/shutdown and FIFO-clear APIs, actual FIFO sample timing, overflow observability, MAX algorithm's expected sample cadence/window, measured finger/signal-quality methods, and current firmware build.
- Clinic/hardware owners define whether this prototype can be used for supervised data collection, timeout/operator behavior, and any future clinical validation. Do not infer authorization from technical readiness.
- Agree exact command schema, enum/code list, HR/SpO2 invalid-result semantics, temperature presentation, signal-quality reporting, timeout values, and cancellation race behavior.
- No file changes in this confirmation phase.

### Phase B — Firmware session state machine and protocol

Likely files: `hardware/GoldiHealthDevice/GoldiHealthDevice.ino`, `hardware/GoldiHealthDevice/PROTOCOL.md`, `hardware/GoldiHealthDevice/README.md`, and `hardware/GoldiHealthDevice/HARDWARE_NOTES.md`.

- Add bounded nonblocking host NDJSON command parsing to the existing main loop; keep Serial full-duplex open in standby.
- Add state transitions, session IDs, device acknowledgments/progress/terminal responses, safe sensor wake/standby and FIFO reset, bounded buffer reset, quality/finger handling, loss recovery, and explicit errors.
- Gate acquisition and routine raw PPG transmission to the approved behavior. Preserve current sensor settings unless a separate reviewed change approves and documents a setting change.
- Compile against recorded library versions, then run bench tests and timing/FIFO instrumentation before connecting to clinical workflow.

### Phase C — C# protocol and transport command support

Likely files: `MaternityManagementSystem/Models/Device/Esp32Messages.cs`, `Services/Esp32ProtocolParser.cs`, `Services/IEsp32SerialService.cs`, `Services/Esp32SerialService.cs`, plus focused tests such as `Esp32ProtocolParserTests.cs` and `Esp32SerialServiceTests.cs`.

- Add typed session command/ack/progress/complete/fail/cancel models and strict parser validation.
- Add serialized outbound NDJSON writing to the existing service while preserving the single dedicated reader, active-port guard, bounded line framing, sequence diagnostics, and disconnect lifecycle.
- Add session-correlation logic so stale, duplicate, mismatched, or late messages cannot complete another attempt. Never persist raw PPG arrays or an unbounded event history.
- Test parser schemas, command serialization, reader/writer concurrency, timeouts, cancellation, malformed lines, stale UUIDs, duplicate terminal events, reconnect/reset invalidation, and thread-safe events without physical COM hardware.

### Phase D — Nurse-initiated registration review UI

Likely files: `MaternityManagementSystem/Views/VitalSignRegistrationView.xaml(.cs)`, `MaternityManagementSystem/ViewModels/VitalSignRegistrationViewModel.cs`, and new focused automatic-measurement dialog/view-model files and tests. Review `DashboardWindow` ownership/navigation before deciding where the serial service is constructed/disposed.

- Add explicit Start/Cancel/retry and review states, dispatch event updates to the WPF UI thread, and disable duplicate starts.
- Make serial ownership unambiguous: the registration flow uses one existing serial-service instance and does not open another COM connection alongside Hardware Diagnostics. Decide how diagnostics and registration serialize access if both surfaces exist.
- Require an already selected visit and explicit nurse action to copy supported valid values into the manual registration draft. Preserve manual entry, current validation, authorization, audit, save, and cancellation behavior. Keep temperature visually distinct and out of the body-temperature field absent separate approval.
- No database schema or migration is anticipated for this UI-only draft path. Any provenance/storage request needs separate data-model review.

### Phase E — Verification and controlled physical testing

- **Build/unit:** build WPF solution; run parser, serial service, session ViewModel, and existing vital-sign workflow tests. Verify no database writes occur before explicit Save and that the existing manual workflow still passes.
- **Firmware bench:** verify idle serial remains connected with no PPG stream; one start yields one matching acknowledgment; finger and quality gates behave under placement/removal/motion; full window yields one terminal result; cancellation and every failure returns to standby; sample ordering/count/timing and FIFO overflow recovery are observable; temperature remains labeled object/ambient.
- **Physical COM9:** close Arduino Serial Monitor; record timestamps, device sequence/uptime, session UUID, state transitions, read errors, and result counts. Test connect/standby for multiple timeout intervals, one session, repeated sessions with unique IDs, wrong/duplicate/late IDs, cancel at each phase, finger removal, sensor unplug/recovery, deliberate host disconnect/reconnect, and ESP32 reset. Confirm no second reader/port open and no false completion after reset.
- **Clinical safety boundary:** device/reference comparison and participant-level validation require the relevant clinical, consent, and ethics approvals. Until those reviews establish intended use, results remain engineering candidates, not screening/diagnostic inputs or maternity-care decisions.

## 7. Decisions still requiring approval

1. Which exact SparkFun MAX3010x API safely enters standby, resumes, and clears FIFO for the installed library version?
2. Is 100 paired samples a sufficient engineering window for this algorithm at the verified effective FIFO rate, and what validated signal-quality criteria/window duration are required?
3. Should finger removal return to waiting-for-finger for a bounded grace period or terminate the attempt immediately?
4. What start, finger-acquisition, capture, cancel, and stale-result timeouts are appropriate? No timeout values are proposed as clinical policy here.
5. Should raw PPG batches be sent during normal one-shot capture, or only under a separately enabled engineering mode?
6. How should both-invalid HR/SpO2 results be represented: terminal `measurement_failed` or `measurement_complete` with both null? The proposed default is failure if no usable metric, but approval is required.
7. How should diagnostics and registration share the one COM port/service instance so they cannot compete for ownership?
8. What operator-facing language and training are approved, and what reference-device, ethics, consent, and participant validation are needed before clinical use?

## Scope boundary

This document proposes the next engineering steps only. It does not implement a serial command writer, change protocol or firmware, alter Goldi screens, add patient selection, change roles, write a `VitalSign`, add a migration, or authorize clinical use. Manual Mode and the existing authorized/audited save path remain the required baseline.
