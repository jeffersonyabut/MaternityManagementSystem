# Goldi Hardware Integration Plan — Phase 1

**Status:** Assessment and proposed contract only. No integration is implemented. All protocol details below are proposals pending agreement by the Goldi and hardware teams and clinic review.

## Hardware inventory

### Confirmed from the supplied project brief

- ESP32; MAX30102 pulse oximeter; SSD1306 128×64 OLED.
- Arduino IDE and the `MAX30105.h` and `spo2_algorithm.h` libraries, including `maxim_heart_rate_and_oxygen_saturation()`.
- I2C on GPIO 21 (SDA) and GPIO 22 (SCL); USB connection to the Goldi Windows computer; serial 115200 baud.
- Firmware calculates heart rate (BPM) and SpO2 (percent).

These are brief-supplied facts, not independently verified against a sketch or physical device. No `.ino` file or sketch text was present in the repository or visible conversation content during this assessment.

## Confirmed decisions and pending decisions

| Area | Current status |
|---|---|
| USB Serial from ESP32 to Goldi PC | Selected by project brief |
| Serial settings | Proposed: 115200, 8 data bits, no parity, 1 stop bit, no flow control |
| Framing | Proposed: UTF-8 NDJSON; one JSON object per LF-terminated line (accept CRLF on input) |
| Patient association | Must be selected explicitly by nurse/midwife in Goldi; never sent by ESP32 or auto-assigned |
| Saving | Nurse/midwife reviews and explicitly confirms; Goldi's existing authorized service remains responsible for save, validation, and audit |
| Device identifier, firmware version, sampling cadence, validity rules, COM selection UX, timeout values | Pending joint approval |
| Medical performance and clinical use | Not established; device is not presumed medically validated |

## Existing Goldi vital-sign architecture

- **Entity:** `MaternityManagementSystem/Models/VitalSign.cs`, `VitalSign`. It stores nullable systolic/diastolic blood pressure, heart rate, respiratory rate, temperature, oxygen saturation, weight, and fetal heart rate, plus prenatal visit ID, recorded/created/updated UTC timestamps, notes, and archive state. It has no source-device or signal-quality fields.
- **Registration:** `MaternityManagementSystem/Views/VitalSignRegistrationView.xaml` presents manual inputs, including heart rate in BPM and oxygen saturation in percent. `Views/VitalSignRegistrationView.xaml.cs` constructs the service and view model for a supplied `PrenatalVisit`. `MaternityManagementSystem/ViewModels/VitalSignRegistrationViewModel.cs` keeps manual values as text, enables saving only when numeric inputs parse and at least one measurement is supplied, builds the entity, and calls `VitalSignService.CreateVitalSignAsync` from `SaveAsync`.
- **Other vital-sign workflows:** `Views/VitalSignsView.xaml(.cs)` and `ViewModels/VitalSignsViewModel.cs` show/list records; `Views/VitalSignEditView.xaml(.cs)` and `ViewModels/VitalSignEditViewModel.cs` edit; `ViewModels/VitalSignHistoryViewModel.cs` supports history.
- **Service:** `MaternityManagementSystem/Services/VitalSignService.cs`. `CreateVitalSignAsync` verifies authentication, validates a selected existing prenatal visit, normalizes notes, calls `VitalSignValidator.Validate`, sets timestamps/archive defaults, captures the current session user, constructs a “Created” audit record, then calls the repository. Update and archive methods likewise enforce authenticated session and create audit records.
- **Validation:** `MaternityManagementSystem/Services/VitalSignValidator.cs` performs technical/data checks: paired blood pressure, at least one value, positivity and configured numeric bounds/relationships for stored fields. The validator should remain the authoritative Goldi validation path. Device-specific protocol parsing and technical integrity checks belong before form population; clinical acceptability thresholds must be approved, not inferred from code or firmware.
- **Persistence and audit:** `MaternityManagementSystem/Repositories/VitalSignRepository.cs` saves creation and audit in a transaction; updates create audit plus `RecordVersion`; archives record audit. `VitalSignServiceTests.cs` and `VitalSignRepositoryTests.cs` cover authenticated creation/audit, unauthenticated rejection, missing visit, validation, and repository persistence/audit behaviors.
- **Authorization:** `Services/AuthorizationService.cs` exposes `EnsureAuthenticatedAsync`, which verifies the active staff record, role, and security stamp against the session; `VitalSignService` calls this. It does not explicitly require a particular nurse/midwife role in `CreateVitalSignAsync`. UI nurse/staff visibility is not equivalent to a role-specific service check. Any future role policy change must be separately approved and is out of scope for this plan.
- **Manual Mode:** current registration is direct manual text entry. No hardware mode or device source is present in the registration view model. Keep these same inputs and save behavior available; a device can offer a reviewed draft in the existing registration workflow without taking over it.

### Recommended data path

The serial layer should produce typed candidate observations, not create or persist `VitalSign` records. A nurse opens the existing visit-specific registration view, explicitly chooses “use device reading” (proposed UI), reviews the measurement and timestamp, may keep entering other values manually, and confirms Save. The existing `VitalSignService.CreateVitalSignAsync` then owns authorization, visit existence checks, `VitalSignValidator`, audit creation, and the repository owns persistence. If protocol provenance is needed for the clinical record, first assess whether existing notes are adequate; do not add schema fields or migrations without a separate approved change.

## Proposed USB Serial communication contract

All details in this section are proposals. Both teams must approve the version, limits, timeouts, and exact field semantics before firmware implementation.

### Transport and framing

- USB virtual COM port; 115200 baud, 8-N-1, flow control none.
- UTF-8 JSON Lines / NDJSON: exactly one JSON object per line, LF terminator; Goldi should tolerate CRLF. Firmware should not emit banners or debug text on the protocol port. Put diagnostics on the OLED or a separately selected debug mode.
- Suggested common fields: `protocolVersion` (string, initially `"1.0"`), `type` (string), `deviceId` (stable provisioned identifier), `sequence` (unsigned monotonically increasing integer for each emitted frame, including status/error frames), `uptimeMs` (unsigned milliseconds since boot). Device ID must not contain patient data.
- No patient name, patient ID, visit ID, or other patient information is sent by firmware.

### Message types

1. **Handshake / identification — `hello`:** `protocolVersion`, `deviceId`, `firmwareVersion`, `capabilities` (array of strings, e.g. `heartRate`, `spo2`), sequence and uptime. Sent on boot and after a host reconnect request if such a request is adopted. Goldi verifies protocol compatibility and expected device identity.
2. **Ready — `ready`:** common fields, `sensors` object with initialization booleans (e.g. `max30102: true`, `oled: true`), and optionally a concise `status`. Ready means initialized, not that a patient is measuring.
3. **Completed measurement — `reading`:** common fields, `measurementId` (per completed window, stable across retransmissions), `measuredAtUptimeMs` (end or midpoint semantics to be agreed), `heartRateBpm` and `spo2Percent` (JSON number or null), `validHeartRate` and `validSpo2` booleans, and `quality` object with explicit algorithm/signal indicators if the firmware can supply them. A field is null when invalid; never substitute zero. Include a valid physiological value only when its corresponding validity flag is true. Avoid transmitting unbounded raw samples.
4. **Invalid measurement / not ready — `measurement_status`:** common fields, `status` enum such as `sensor_not_ready`, `finger_not_detected`, `insufficient_samples`, `invalid_heart_rate`, `invalid_spo2`, `poor_signal`, and optional per-metric validity flags/reason. No numeric placeholder values. Define whether one invalid metric can accompany a valid other metric in `reading` or always uses this status event.
5. **Finger removed — `finger_removed`:** common fields, optional `measurementId` for the just-ended window. Treat as a state transition, not a measurement.
6. **Device error — `error`:** common fields, stable machine-readable `code`, brief non-sensitive `message`, and `recoverable` boolean. Do not include patient data or stack dumps.

Example proposed reading:

```json
{"protocolVersion":"1.0","type":"reading","deviceId":"GOLDI-HEALTH-01","sequence":42,"uptimeMs":125000,"measurementId":7,"measuredAtUptimeMs":124900,"heartRateBpm":78,"spo2Percent":98,"validHeartRate":true,"validSpo2":true,"quality":{"fingerDetected":true,"algorithmAccepted":true}}
```

### Validation, malformed data, freshness, duplicates

- Parser: require a JSON object, recognized type, required common fields, supported protocol version, correct JSON types, bounded line length, and valid UTF-8. Reject NaN/Infinity (not valid JSON numbers), unknown enum/status values, negative sequence/uptime, and inconsistent metric validity/value pairs. Numeric clinical limits and acceptable freshness window remain clinic/device-team decisions; do not invent these thresholds.
- Invalid JSON/schema: discard that complete line, record a rate-limited technical diagnostic without sensitive content, and continue reading. Never turn malformed or missing values into zero. Do not acknowledge it as a reading.
- Incomplete line: buffer bytes until LF. Do not parse or display partial JSON. Bound buffer size; if exceeded, discard through the next LF and report a framing error. On disconnect, discard any unterminated partial line.
- Freshness: use `measuredAtUptimeMs` and receipt monotonic time to detect old/replayed windows during one boot; `uptimeMs` must be nondecreasing per connection. On device reboot (uptime decreases), require a new `hello` and reset the per-boot sequence tracker. Goldi also applies a host-side receive-age timeout before allowing confirmation. Exact timeout needs agreement and clinical workflow review.
- Duplicate handling: track `(deviceId, boot/session identity, measurementId)` (or `(deviceId, boot identity, sequence)` if every reading has a unique sequence). Ignore exact repeats for UI/save. Do not deduplicate based on approximate vital values alone. Add a boot/session ID if sequence and uptime restart ambiguously.
- Disconnection: host detects read failure, port removal, or no expected heartbeat/status within an approved timeout; mark disconnected, clear any unconfirmed stale draft, and retain no automatic patient association. Re-enumerate ports and require an explicit reconnect/selection if identity is ambiguous. On reconnect, repeat handshake and reset stream framing state.

### Measurement cadence

**Proposal:** transmit completed measurement windows only, not continuous BPM/SpO2 values. For nurse-supervised use, firmware should collect the agreed sample window, assess device/algorithm validity and signal quality, then emit one final candidate plus status. This reduces UI noise and repeated save risk. Re-measurement should create a new measurement ID. Window duration, averaging, retry behavior, and quality criteria require hardware and clinical validation; no values are specified here.

## Proposed Goldi integration architecture

1. **Serial transport:** isolated service owns one `SerialPort`, configures 115200 8-N-1/no flow control, lists `SerialPort.GetPortNames()` for nurse selection, opens only after explicit selection, reads bytes on a background task, and supports cancellation, close, and deterministic disposal. Prevent duplicate readers with one application-scoped connection owner and a guard against duplicate opens. `System.IO.Ports.SerialPort` is not currently referenced in `MaternityManagementSystem.csproj`; adding its package/reference is an implementation-time dependency decision, not done in Phase 1.
2. **Parser:** separate line framing and strict JSON/schema parsing from transport. Emit typed protocol events or parse errors; never call the database.
3. **Measurement gate:** enforce protocol integrity, duplicate filtering, per-metric validity, and approved freshness/quality policy; create a candidate display model, not a database entity.
4. **Device state:** maintain disconnected/connecting/identified/ready/measuring/error state, selected port/device ID, last receive time, and per-boot sequence. Surface status and errors in the registration UI without blocking manual entry.
5. **Existing registration workflow:** device values populate a clearly marked editable draft in the visit already selected by the nurse. The user reviews and explicitly confirms. Save calls the existing `VitalSignRegistrationViewModel.SaveAsync` / service path. Never auto-select a patient or visit and never save a reading automatically.

Use a background reader (`ReadAsync` loop or equivalent cancellation-aware worker); never perform blocking serial reads on the WPF dispatcher. Publish state via the established WPF dispatcher/`Dispatcher.InvokeAsync` or UI-context-bound view model updates. The actual WPF patterns are mixed: `App.OnStartup` is async and uses `Task.Run` for the reminder worker; the device path should explicitly marshal observable property updates to the UI thread. On application shutdown, cancel the reader, close/dispose the port, await bounded worker completion, and ensure exceptions during unplug do not terminate the UI. Buffer only bounded frames and the current unconfirmed candidate; define overflow behavior. No integration code is added here.

## Firmware assessment

### Code-level review status

The referenced Arduino sketch was not available as a repository file or in the visible conversation text, so exact compile errors, blocking calls, buffer lengths, sampling logic, and validity/finger-detection implementation cannot be verified. The project brief explicitly calls out `ledBrightness` as apparently commented out but passed to `particleSensor.setup()`; **if that declaration is indeed commented out in the actual sketch and no other declaration is in scope, it is a compile error (undeclared identifier)**. Please provide the exact `.ino` and dependency versions for a line-by-line review. No firmware was changed.

### Reliability and clinical validation review items (not verified defects)

- Confirm I2C sensor presence/configuration and check all initialization return values; failure should emit `error`/not-ready and must not produce plausible-looking values.
- Confirm the algorithm input sample count, sampling frequency, buffer capacity, and whether the algorithm expects arrays of a specific size. Avoid blocking waits for a full buffer if they stop serial/status servicing.
- Confirm finger detection uses an agreed sensor signal criterion with hysteresis/debounce; emit finger-removed once per transition. Exact threshold needs sensor/firmware evidence and clinical approval.
- Check algorithm validity flags before emitting values; reject sentinel/out-of-domain output and preserve each metric's independent valid/invalid state. Never report invalid as zero or retain a previous value as if it were fresh.
- Assess signal quality, motion artifacts, sample window age, timestamp semantics, and whether displayed/serial values are stable enough for nurse review. Compare against a validated reference device across intended conditions before clinical reliance; no such comparison has been confirmed.
- Review blocking `delay`, display updates, serial writes, and algorithm calls for worst-case duration and watchdog/overflow effects. Use bounded, scheduled work where necessary; exact sketch behavior is unknown.
- Verify OLED and sensor I2C addresses, board voltage/power, wiring, and whether OLED refresh competes with sampling.

## Safety and validation requirements

- Treat device values as unverified candidates until engineering tests and clinic approval are complete. Technical parsing validity is not a clinical interpretation.
- Do not set clinical thresholds, alert behavior, or acceptability policy from assumptions. Obtain clinic approval and document it before implementation.
- Keep manual entry available and visibly distinguish device-derived drafts. Nurse/midwife must verify patient/visit, review values and measurement time, and explicitly save.
- Validate the device and firmware against an appropriate validated reference and representative conditions. Define calibration/maintenance, operator training, failure handling, and intended-use limitations with the responsible clinical/hardware teams.
- Audit persistence remains through Goldi's current service/repository. Any desire to record device provenance requires separate data-model review and approval.

## Hardware-team questions

1. What is the exact ESP32 board/model and USB-to-UART implementation?
2. Does the supplied USB cable support data, and what Windows driver is required?
3. What COM port appears on the intended Goldi PC, and can Windows assign a stable port/device identity?
4. Can the Goldi software team modify the firmware, protocol, and debug behavior?
5. Are there additional sensors or data fields beyond MAX30102-derived heart rate and SpO2?
6. Have readings been compared with a validated reference device? What test method, population/conditions, and results can be shared?
7. Is there a working Arduino IDE project, exact board package, library names/versions, and the complete `.ino` source? Please specifically confirm the `ledBrightness` declaration and `setup()` call.
8. What are the actual sampling frequency, window length, algorithm buffer size, finger detection method, validity criteria, and worst-case processing/blocking time?
9. What device ID provisioning, firmware update, and boot/session identifier can the firmware support?
10. What clinic-approved timeout, remeasurement, and operator review policies should apply?

## Phased implementation roadmap

1. **Phase 1 — Assessment and contract (this document):** inspect Goldi, agree on proposed protocol and workflow, obtain sketch and hardware answers. No implementation.
2. **Phase 2 — Protocol and firmware readiness:** hardware team supplies reproducible sketch/dependencies; both teams approve schema, framing, validity semantics, cadence, and timeout policy. Review firmware against the approved contract.
3. **Phase 3 — Isolated transport prototype:** implement COM selection, background line reader, strict parser, lifecycle/disconnect handling, and synthetic protocol tests; no database writes and no patient binding.
4. **Phase 4 — Supervised registration draft:** display a device reading within an explicitly selected visit, preserve manual entry, enforce explicit review/confirmation, and route confirmed values through existing workflow. Add focused tests and verify audit behavior.
5. **Phase 5 — Bench and clinic validation:** test unplug/reconnect, malformed/partial/duplicate/stale frames, sensor failures, performance, and comparison against an approved reference; clinic reviews operational safeguards before any clinical rollout.

## Progress log

- **2026-12-02 — Phase 1 assessment:** inspected Goldi vital-sign model, view/view model, service, validator, repository, authorization, startup, project references, and focused tests. Confirmed USB Serial is not implemented and `System.IO.Ports` is not currently referenced. No Arduino sketch was available for code-level review. No application, firmware, schema, authentication, SMS, or publishing files were modified. Existing single-instance working-tree changes were preserved.
