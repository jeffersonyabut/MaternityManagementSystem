# Golddie Development Progress

## Accepted accumulated UI baseline before Stage 1

The current baseline is the existing, intentional working tree on branch `master` at
`2c9129f591e2dd97178211c726782a337a8eff40`. It includes 56 modified tracked paths and five untracked
files; these are accumulated implementation work and must be preserved. The untracked UI resources are
`Themes/AccentColorCatalog.cs`, `Themes/ControlStyles.xaml`, `Themes/IconCatalog.cs`, and
`Themes/IconStyles.xaml`; the fifth untracked file is `MaternityManagementSystem.Tests/IconCatalogTests.cs`.
The current worktree changes already include semantic theme palettes, shared button/input/card styles,
icon catalogs, dashboard shell refinements, and theme-aware edits across workflow screens and dialogs.

The preceding UI refinement stage standardized table presentation, replaced the shell's text theme ComboBox
with an accessible Light/Dark/System icon control, and refined Login and Admin Setup. Existing bindings,
commands, authentication, setup behavior, navigation, database code, and clinic workflows remain preserved.

This stage's changes and verification are recorded below. No production database migration or real SMS
operation was performed.

### Completed tables, theme selector, and authentication screen refinement

- Added a shared `GoldiDataGridStyle` with a 44-pixel row height, 40-pixel header height, neutral surfaces,
  subtle horizontal rules, alternate rows, semantic selection and focus styling, and shared header and cell
  styles. Table-specific styles inherit the shared base while keeping their existing read-only, selection,
  visibility, and report presentation settings.
- Updated table styling across Patients and appointment patient selection, appointments and dashboard upcoming
  appointments, Admin staff, audit logs, SMS reminder monitoring, patient master list, and the appointment,
  individual patient, laboratory, pregnancy summary, prenatal care, and prenatal visit reports. Structured
  history displays that already use card-based `ItemsControl` layouts continue to use those layouts and their
  theme-aware semantic resources.
- Replaced the shell's text ComboBox with three keyboard-operable icon toggle buttons for Light (sun), Dark
  (moon), and System (monitor). Each has a tooltip and automation name. Selection updates and follows the
  existing `ThemeService`, including saved preference and effective Windows System theme behavior.
- Refined Login and first-run Admin Setup as compact, centered forms with neutral theme surfaces, subtle borders,
  Goldi branding, concise headings, and shared input/button styles. Login and setup fields, validation, password
  handling, registration, and first-run behavior remain unchanged. The login host window is sized to the form.
- No navigation destinations, data bindings, sorting/filtering, CRUD commands, pagination, authentication,
  database code, migrations, or clinic workflows were changed by this stage.

Verification results:

- **Solution build:** succeeded with 0 errors. The initial build emitted 10 existing CS0108 `BorderBrush`
  hiding warnings (five report-view warnings emitted for both WPF targets); the subsequent incremental build
  succeeded with 0 warnings and 0 errors.
- **Focused theme, icon catalog, and dashboard tests:** 24 passed, 0 failed, and 0 skipped.
- **Full solution tests:** 304 passed, 3 failed, and 0 skipped (307 total). The three failures are existing
  `UniSmsCredentialServiceTests` secure-storage cases that throw `IOException` while storing the API key in
  this environment; this is unrelated to the UI changes.
- **Diff check:** `git diff --check` passed. Git printed line-ending normalization notices only.
- **Manual WPF verification:** not performed for this stage. Please inspect the shared table appearance and
  Login/Admin Setup sizing in the running WPF app, and confirm icon focus/selected states under Light, Dark,
  and System preferences.
- **Database and SMS:** no production database was accessed or migrated and no SMS was sent.

## UI refinement Stage 1 — Balanced Modern theme selector and buttons

- Replaced the three theme icon toggles with one compact ComboBox in the existing dashboard top bar. Its three
  options are Light (sun, warm accent), Dark (moon, indigo accent), and System (monitor, neutral accent). The
  selected item shows its icon and label, the ComboBox supplies the dropdown indicator, and the menu highlights
  the selected item. Tooltips and automation names identify the control and options.
- Selection continues through the existing `ThemeService.SetPreference` path. Startup selection reads the saved
  preference; `ThemeChanged` synchronizes the displayed preference; the service remains responsible for saved
  per-staff preferences and Windows System theme changes.
- Refined `ControlStyles.xaml` with shared primary, secondary, outlined, text/ghost, icon-only, and default button
  styles, a restrained rounded template, theme-aware hover/pressed/focus states, and readable disabled colors.
  Light primary actions use blue with white text; Dark uses light blue with dark text. Secondary and outlined
  variants remain neutral, and no global purple accent was introduced.
- Updated the app-wide TextBlock style so labels inside buttons follow the button's foreground in both themes;
  disabled labels use the semantic disabled foreground. `ButtonActionIconStyle` binds action icons to the parent
  button foreground. Fixed the shell wordmark to use the readable page text resource rather than the primary
  button foreground.
- Replaced remaining explicit Material Design raised/outlined button usages in patient and appointment forms
  with the shared Goldi variants. Existing dialog-local styles now inherit the shared variants, while dialog
  appearance and commands remain in place. Report-card and sidebar button templates retain their layouts and
  have focus and disabled contrast states.
- Changed shared resources in `Themes/ControlStyles.xaml`, `Themes/LightTheme.xaml`, `Themes/DarkTheme.xaml`,
  and `Themes/IconStyles.xaml`; updated the dashboard shell/code-behind, relevant form and dialog button usages,
  and the theme palette test. No package, database, authentication, authorization, navigation, or clinic workflow
  changes were made.

Verification results:

- **Solution build:** succeeded with 0 errors and 10 existing CS0108 `BorderBrush` warnings (five report-view
  warnings emitted for each WPF target).
- **Focused theme, icon catalog, and dashboard tests:** 24 passed, 0 failed, and 0 skipped. The theme palette
  test now verifies the intentionally colored primary resources separately from monochrome neutral surfaces.
- **Full solution tests:** 304 passed, 3 failed, and 0 skipped (307 total). All failures are the existing
  `UniSmsCredentialServiceTests` secure-storage cases, each throwing `IOException` while storing an API key in
  this environment. DPAPI CurrentUser implementation and tests were not changed.
- **Diff check:** `git diff --check` passed; Git printed line-ending normalization notices only.
- **Manual WPF verification:** not performed. Confirm dropdown rendering, selection synchronization, and button
  contrast/focus/disabled states in Light and Dark modes before starting another stage.
- **Stage boundary:** Stage 1 is complete and ready for manual review. Stage 2 has not started.

## Project and architecture

Golddie is a maternity clinic management system built with C#, WPF, .NET 10 for Windows, EF Core, SQLite, CommunityToolkit.Mvvm, MaterialDesignInXamlToolkit, and LiveCharts.

The solution contains one WPF application and one xUnit test project. The application is organized around WPF views and view models, services, repositories, EF Core data access, models, and supporting navigation and session code.

Established architecture decisions:

- Keep one WPF application; do not split it into separate Admin and Nurse applications.
- Keep SQLite as the database.
- Use shared services and a shared data layer.
- Provide role-specific Admin and Nurse/Midwife experiences within the application.
- Prioritize Nurse-side workflows.
- Keep manual vital-sign entry supported alongside future ESP32 device integration.

## Database and migrations

ClinicDbContext uses SQLite. Its default database is clinic.db under the current user's Local Application Data Golddie directory.

The application applies EF Core migrations during startup. Startup includes a staged username-normalization migration process that applies the normalized-username column migration, backfills existing usernames, and then applies later migrations. The repository contains 21 migration classes and an EF Core model snapshot.

Most tests use temporary SQLite databases created with EnsureCreatedAsync. Focused migration tests also exercise migration Up and Down against temporary SQLite databases; no production migration is applied by those tests.

The assumption behind the existing +8-hour prenatal date migration has not been confirmed and remains a pending review item.

## Completed development improvements

Steps 1 through 5 represent completed development improvements; they do not necessarily correspond to five separate commits.

1. **Patient update field assignments:** PatientRepository.UpdateAsync now explicitly assigns editable fields, preserving PatientNumber and CreatedAtUtc.
2. **Password policy:** Password validation uses a standardized minimum length of 12 characters.
3. **Pregnancy validation and obstetric history:** Pregnancy input validation and obstetric-history calculations were updated.
4. **Vital-sign validation and archive handling:** VitalSignValidator and VitalSignService include the confirmed validation and archive-handling changes.
5. **Patient search consistency:** Relevant patient search methods share consistent search behavior.

Clinical policies or workflow decisions implied by these changes that have not been approved by the clinic remain subject to confirmation.

## Completed laboratory workflow

The laboratory-result workflow is implemented across the data layer and user interface:

- Added the laboratory lifecycle data model, EF Core migration, validation, service, repository, and audit tracking.
- Added laboratory registration and editing workflows.
- Added laboratory history to the patient profile.
- Added laboratory status, requested date, test date, and result availability display to prenatal visits.

Verification results:

- **Focused laboratory workflow tests:** 18 passed, 0 failed.
- **Full test suite:** 141 passed, 0 failed, and 0 skipped.
- **Solution build:** 0 errors and 10 existing CS0108 warnings.
- **Manual verification:** Patient profile laboratory history and prenatal visit laboratory status displays were verified.

The migration is present in the application, but the production SQLite database migration has not been applied as part of this work.

## Completed administrative database backup

An Admin-only live SQLite database backup action is available from System Settings:

- `DatabaseBackupService` uses `SqliteConnection.BackupDatabase` to create a consistent backup without copying the live database file directly.
- The service writes to a timestamped temporary file in the selected destination and validates it with `PRAGMA integrity_check` and `PRAGMA foreign_key_check` before moving it to its final backup filename.
- Service-layer access is restricted with `AuthorizationService.EnsureAdminAsync`; the settings UI does not serve as the only authorization boundary.
- Backup failures are reported without exposing database contents or low-level exception details.

Verification results:

- **Focused database backup tests:** 3 passed, 0 failed.
- **Solution build:** succeeded; 0 errors and 0 warnings.
- **Manual verification:** Admin backup workflow was verified in the WPF application.
- **Database restoration:** not implemented or verified.
- **Production migration:** no production SQLite database migration was run for this feature.

## Completed UniSMS test messaging integration

UniSMS API key configuration and an Admin-only manual test SMS workflow are available in System Settings:

- `UniSmsCredentialService` stores the API Secret Key encrypted with Windows DPAPI using the `CurrentUser` scope under the local Golddie application data directory. Credential access is protected by `AuthorizationService.EnsureAdminAsync`.
- `UniSmsClient` sends the fixed test message to `POST https://unismsapi.com/api/sms` using HTTP Basic Authentication (API key as username and an empty password), with the `Unisoft` sender ID.
- The Admin explicitly enters a Philippine mobile number and selects **Send Test SMS**. The interface prevents repeat submission while a request is in progress. No automatic appointment reminders or retries are implemented.
- Provider message statuses are presented distinctly. Pending and retrying are not described as delivered; provider-reported sent is not described as confirmed receipt. Unclear outcomes direct the Admin to check the provider before trying again.
- Client tests use a fake HTTP handler and temporary test data; they make no real provider requests.

Verification results:

- **Focused UniSMS tests:** 14 passed, 0 failed, and 0 skipped.
- **Full test suite:** 173 passed, 0 failed, and 0 skipped.
- **Solution build:** succeeded; 0 errors and 0 warnings.
- **Manual verification:** a test SMS was successfully received on a TM mobile number.
- **Production database:** no production SQLite database was accessed or modified, and no migration was run for this feature.

## Completed appointment SMS consent-generation schema

The patient SMS consent and appointment reminder schema now supports separate consent generations without changing the meaning of `Appointment.ScheduleRevision`:

- Added `Patient.SmsReminderConsentGeneration` and `AppointmentSmsReminder.ConsentGeneration`, both defaulting to `0`; existing rows are migrated with value `0`. A new patient who explicitly grants consent during registration starts at generation `1`.
- Expanded the reminder unique key to `(AppointmentId, ScheduleRevision, ConsentGeneration, ReminderType)`, allowing a new reminder pair after consent is granted again while retaining terminal history from previous consent decisions.
- Explicit consent state changes increment the generation, including a grant selected during registration. Repeating the current consent state and ordinary patient profile edits do not. Existing consent timestamps, staff attribution, audit logs, and record versions remain recorded.
- Migration `20261126210209_AddPatientSmsConsentGeneration` updates the schema and snapshot. Its Down migration checks for collisions under the old unique key before changing indexes or dropping columns. A collision aborts with an actionable error; the migration transaction leaves schema and reminder rows unchanged.
- This schema checkpoint did not implement scheduling or reconciliation; those capabilities are recorded in the following section. Workers and automatic SMS dispatch remain unimplemented.

Verification results:

- **Focused patient consent, consent-generation, and reminder schema tests:** 18 passed, 0 failed, and 0 skipped.
- **Full test suite:** 191 passed, 0 failed, and 0 skipped.
- **Solution build:** succeeded; 0 warnings and 0 errors.
- **Migration verification:** Up and collision-free Down preserved test data; collision Down failed safely and retained the expanded schema and all reminder rows. Tests used temporary SQLite databases only.
- **Production database and messaging:** no production database was accessed or migrated; no SMS was sent and no network request was made.

## Completed appointment SMS reminder scheduling and reconciliation

Persistent appointment reminders are scheduled and reconciled locally without sending SMS:

- `AppointmentSmsReminderService` converts clinic-local appointment date/time using `Singapore Standard Time` (Asia/Manila, UTC+8), calculates the exact 72-hour and 24-hour instants, and stores them as UTC. SQLite `DateTimeKind.Unspecified` values from UTC fields are explicitly treated as UTC.
- Eligible future Scheduled and Confirmed appointments with current patient consent and a usable Philippine mobile number receive pending reminders for their current schedule revision and consent generation. No recipient number, appointment purpose, pregnancy detail, or message content is stored in reminder rows.
- Reconciliation is idempotent. A process-wide gate serializes overlapping passes, while the database unique key and duplicate-safe repository insertion protect reminder creation. Old schedule revisions are superseded; pending reminders are skipped when an appointment has passed, is archived/ineligible, lacks consent, or lacks a usable contact. Terminal and Sending rows are not reset.
- If both reminders are overdue while settings are enabled, the advance reminder is superseded and the 24-hour reminder remains pending. A lone overdue advance reminder remains pending. Disabled global SMS settings retain pending work and suppress due candidates; a later reconciliation after re-enabling applies catch-up rules.
- Reconciliation is hooked after appointment creation, edit/reschedule, status change, cancellation, archive, patient consent changes, and contact-number edits. A single startup reconciliation recovers pending work; there is no timer or background polling worker.
- Provider dispatch is implemented as a separate one-pass operation below and is not called by appointment workflows or startup polling.

Verification results:

- **Focused reminder scheduling/reconciliation tests:** 26 passed, 0 failed, and 0 skipped.
- **Full test suite:** 217 passed, 0 failed, and 0 skipped.
- **Solution build:** succeeded; 0 warnings and 0 errors.
- **Database and messaging:** tests used temporary SQLite databases; no production database was accessed or migrated, and no SMS or network request occurred.

## Completed appointment SMS reminder dispatch pipeline (Milestone 4B)

The application can now process due reminder candidates through an explicit one-pass dispatch operation:

- `AppointmentSmsReminderRepository.TryClaimPendingReminderAsync` conditionally changes an eligible due `Pending` row to `Sending` with its attempt timestamp using one atomic SQLite update. Separate contexts cannot both claim the same row. The statement completes before the provider request begins.
- **Accepted dispatch authorization boundary:** the final eligibility validation immediately before dispatch authorizes the reminder request. It checks appointment status, archive state, future schedule and revision, explicit SMS consent and consent generation, contact number, and both global SMS settings. If any checked condition has changed before this validation, the reminder is suppressed and its status is finalized using the existing `Skipped` or `Superseded` status conventions.
- Consent withdrawal and appointment detail changes continue to reconcile pending reminders through the existing workflow hooks. The atomic database claim is short-lived; external UniSMS HTTP requests run outside database transactions.
- The dedicated message builder uses the clinic name, appointment date, and appointment time only. It produces a generic reminder and excludes patient identity and clinical details.
- The service uses the Milestone 4A `IUniSmsClient` reminder-send contract. Provider acceptance becomes `ProviderAccepted`; explicit rejection or credential unavailability becomes `Failed`; ambiguous transport, response, or cancellation outcomes become `Unknown`. Provider references/statuses and sanitized outcome codes are persisted.
- Unknown and stale Sending rows are terminal for automatic processing; dispatch only queries Pending rows and performs no automatic retry. No new status or schema change was needed.
- This is not a background worker. No polling loop or application startup dispatch was added, and appointment create/edit/cancel workflows do not wait for UniSMS.
- **Known limitation:** eligibility validation and the external UniSMS request are not atomic. Consent, appointment details, or SMS settings can change after final validation but before UniSMS receives the request. An in-flight or provider-accepted SMS cannot reliably be recalled. The system therefore does not guarantee cancellation of an SMS after dispatch authorization has begun.

Verification results:

- **Focused reminder scheduling/dispatch and UniSMS tests:** 70 passed, 0 failed, and 0 skipped.
- **Full test suite:** 247 passed, 0 failed, and 0 skipped.
- **Solution build:** succeeded; 0 warnings and 0 errors.
- **Dispatch tests:** used fake HTTP handlers and temporary SQLite databases, including separate-context concurrent claims and SQLite-triggered last-second eligibility changes.
- **Production database, migrations, and messaging:** no production database was accessed, no migration was applied, and no real SMS was sent.

## Completed appointment SMS background reminder worker (Milestone 4C)

Appointment reminder dispatch now runs in a cancellable polling worker owned by the WPF application. Automatic appointment SMS reminders are processed only while the Golddie WPF application is running; there is no independent Windows Service or always-on background process.

- Startup reconciliation completes before the worker is allowed to run. The worker starts after the main window is shown and polls immediately, then waits one minute between sequential cycles. Cycles cannot overlap; a failed reminder does not prevent other candidates from being considered, and unexpected cycle errors are contained so later polling continues.
- WPF application exit cancels the worker and waits up to five seconds for termination. A provider request already in progress receives cancellation; the shutdown wait remains bounded.
- The UniSMS client signals the request-start boundary immediately before `HttpClient.SendAsync`. Cancellation before that boundary conditionally releases a claimed `Sending` reminder to `Pending`. Once the boundary is crossed, cancellation is persisted as `Unknown` using a non-cancelled token. If outcome persistence fails, the row remains `Sending`; neither `Unknown` nor stale `Sending` is automatically retried.
- The existing atomic claim, last-second eligibility checks, both SMS settings, consent-generation and schedule-revision checks, generic message content, and provider-accepted status semantics remain in force. A provider outage is isolated from appointment and patient workflows.
- `IUniSmsCredentialProvider` allows HTTP tests to use fake credentials without invoking Windows DPAPI. Production continues to use `UniSmsCredentialService` and its existing DPAPI-protected credential file.
- Tests use temporary SQLite databases and fake HTTP handlers. No production database was accessed, no migration was run, and no real SMS was sent.

Verification results:

- **Focused worker, dispatch, and UniSMS client tests:** 49 passed, 0 failed, and 0 skipped.
- **Reminder and UniSMS tests:** 87 passed, 0 failed, and 0 skipped under the loaded host Windows user profile.
- **UniSmsCredentialServiceTests:** 5 passed, 0 failed, and 0 skipped. The three DPAPI credential-storage tests that previously failed passed under the loaded host Windows user profile. Those earlier failures were caused by the sandbox identity lacking a loaded Windows user profile; no application regression was confirmed.
- **Full solution tests:** 257 passed, 0 failed, and 0 skipped under the loaded host Windows user profile.
- **Solution build:** succeeded with 0 errors and 0 warnings. The test build emitted 10 existing CS0108 warnings (five report-view `BorderBrush` warnings emitted for both WPF targets).
- **Diff check:** `git diff --check` passed; Git printed only line-ending normalization notices.
- **Limitations:** WPF shutdown can wait no longer than five seconds. If an operation outlives that bound, an unresolved attempt may remain `Sending`; ambiguous `Sending` and `Unknown` attempts are not automatically retried. Eligibility and provider request initiation still cannot be made atomic with changes by another staff action.

## Baseline verification

Baseline commands were run against the solution:

    dotnet build D:\Thesis\MaternityManagementSystem\MaternityManagementSystem.slnx
    dotnet test D:\Thesis\MaternityManagementSystem\MaternityManagementSystem.slnx

Results:

- **Build:** succeeded; 0 errors and 10 warnings.
- **Warnings:** five distinct CS0108 warnings about BorderBrush hiding Control.BorderBrush, each emitted for both the temporary WPF project and the main project. They occur in:
  - Views/Reports/AppointmentReportView.xaml.cs
  - Views/Reports/IndividualPatientRecordReportView.xaml.cs
  - Views/Reports/LaboratoryResultsReportView.xaml.cs
  - Views/Reports/PregnancySummaryReportView.xaml.cs
  - Views/Reports/PrenatalCareReportView.xaml.cs
- **Tests:** 123 passed, 0 failed, and 0 skipped.

No migrations or database updates were run during baseline verification.

## Pre-existing working-tree changes

At inspection, git status reported the following 13 paths as modified. These were pre-existing working-tree entries and are not changes from the documentation work:

- MaternityManagementSystem/DashboardWindow.xaml
- MaternityManagementSystem/Dialogs/StaffRegistrationDialog.xaml.cs
- MaternityManagementSystem/MainWindow.xaml
- MaternityManagementSystem/MaternityManagementSystem.csproj
- MaternityManagementSystem/Repositories/PatientRepository.cs
- MaternityManagementSystem/Services/ObstetricHistoryService.cs
- MaternityManagementSystem/Services/PregnancyValidator.cs
- MaternityManagementSystem/Services/StaffManagementService.cs
- MaternityManagementSystem/Services/VitalSignService.cs
- MaternityManagementSystem/Services/VitalSignValidator.cs
- MaternityManagementSystem/Views/DashboardView.xaml
- MaternityManagementSystem/Views/PatientListView.xaml
- MaternityManagementSystem/Views/PatientProfileView.xaml

Four paths had identical worktree and HEAD hashes during inspection despite being reported as modified by Git. This discrepancy is unexplained; it was not investigated or changed. No staged or untracked files were reported.

## Completed SMS reminder monitoring data layer (Milestone 4D.1)

Added a read-only monitoring projection and repository queries for appointment SMS reminders. The flat result contains
only the patient first and last name, patient number, appointment date/time snapshots, reminder type and status,
sanitized outcome code, provider status, and reminder lifecycle timestamps. It excludes patient contact/address data,
clinical details, message content, provider references, credentials, raw provider responses, and EF entities.

- Monitoring queries support status, reminder type, inclusive appointment-date range, and patient name/number filters,
  plus total count and bounded pagination. Queries use EF Core `AsNoTracking()` and database projections.
- Queue work (`Pending` and `Sending`) sorts by scheduled time; historical records sort by status-change time newest
  first. Reminder ID provides deterministic tie-breaking. Grouped counts always include all seven statuses, including
  zero-count statuses.
- Appointment date/time snapshots remain clinic-local. After SQLite materialization, lifecycle timestamps have their
  UTC `DateTimeKind` restored with a value-preserving operation; no timezone conversion occurs in the repository.
  Null lifecycle timestamps remain null, and regional formatting/conversion stays at the presentation boundary.
- No schema, scheduling, reconciliation, claiming, dispatch, worker, or provider lookup behavior changed. No production
  database was accessed and no real SMS was sent. Existing migration tests in the full suite used temporary SQLite
  databases only; no production migration was run.

Verification results:

- **Focused monitoring repository tests:** 12 passed, 0 failed, and 0 skipped, including UTC kind/value preservation,
  nullable timestamp, and clinic-local snapshot checks.
- **Existing reminder and UniSMS tests:** 99 passed, 0 failed, and 0 skipped under the loaded host Windows profile.
- **Full solution tests:** 269 passed, 0 failed, and 0 skipped under the loaded host Windows profile. The sandbox
  profile still cannot run the three DPAPI credential-storage tests because it has no loaded Windows user profile.
- **Solution build:** succeeded with 0 warnings and 0 errors.
- **Diff check:** `git diff --check` passed.

Remaining Milestone 4D work includes the Admin-only monitoring page and navigation, followed by any separately approved
provider delivery-status lookup and operational workflow for ambiguous outcomes. Provider acceptance continues to mean
acceptance by the provider, not confirmed delivery.

## Completed Admin SMS reminder monitoring service (Milestone 4D.2.1)

Added `IAppointmentSmsReminderMonitoringService` and `AppointmentSmsReminderMonitoringService` as the application
service boundary for read-only reminder monitoring:

- The service accepts `AppointmentSmsReminderRepository` and `AuthorizationService`. Both public data-returning
  operations call `AuthorizationService.EnsureAdminAsync` before accessing the repository. Authorization failures
  remain `UnauthorizedAccessException`.
- `GetMonitoringPageAsync` forwards the existing query and cancellation token and returns the existing paged monitoring
  DTO. `GetMonitoringStatusCountsAsync` forwards its cancellation token and returns the existing all-seven-status count
  DTOs. Repository filtering, projection, pagination, sorting, and timestamp behavior are unchanged.
- No ViewModel, WPF page, navigation, provider lookup, scheduling/dispatch/worker behavior, schema, or migration changed.
  Tests use temporary SQLite databases only; no production database was accessed and no SMS was sent.

Verification results:

- **Focused monitoring tests:** 15 passed, 0 failed, and 0 skipped (12 repository tests and 3 service tests).
- **Solution build:** succeeded with 0 errors and 10 existing CS0108 report-view `BorderBrush` warnings.

### Monitoring service authorization test follow-up

Strengthened the service tests to exercise both public operations independently with no session, a deactivated Admin,
an Admin whose database role changed, and an Admin whose security stamp changed. Added a throwing context-factory check
proving unauthorized calls do not reach the monitoring repository, and asserted that both cancellation exceptions
carry the exact caller token. No production service or authorization logic changed.

Verification results for this test-only follow-up:

- **Focused monitoring and authorization tests:** 30 passed, 0 failed, and 0 skipped.
- **Full solution tests:** 278 passed, 3 failed, and 0 skipped. The three failures were existing
  `UniSmsCredentialServiceTests` cases that threw `IOException` while securely storing the API key; no monitoring or
  authorization tests failed.
- **Solution build:** succeeded with 0 warnings and 0 errors.
- **Diff check:** `git diff --check` passed.

Remaining 4D.2 work is the monitoring ViewModel, followed by the Admin WPF page and navigation. Provider delivery-status
lookup and operational handling for ambiguous outcomes remain separate future work.

## Completed SMS reminder monitoring ViewModel (Milestone 4D.2.2)

Added `AppointmentSmsReminderMonitoringViewModel` using the existing monitoring service and DTO contracts:

- Exposes observable reminder records, all seven status counts, search/status/type/date filters, page state, busy state,
  and a user-facing error message. It does not transform appointment-local snapshots or UTC lifecycle timestamps.
- Supports load, refresh, apply/clear filters, and bounded previous/next page commands. Search and other editable filters
  are submitted only when applied; refresh and paging retain the last applied filter set. Invalid date ranges do not
  call the service, and overlapping operations are ignored while busy.
- Added deterministic fake-service tests for initial load, refresh, filter application/reset, pagination boundaries,
  explicit search application, invalid ranges, service errors, busy-state cleanup, and overlapping requests.
- No dashboard wiring, navigation, XAML, database, migration, SMS provider, scheduling, dispatch, or worker behavior
  changed.

Verification results:

- **Focused monitoring ViewModel, service, and repository tests:** 34 passed, 0 failed, and 0 skipped. The test build
  emitted 10 existing CS0108 report-view `BorderBrush` warnings (five for each WPF target).
- **Solution build:** succeeded with 0 warnings and 0 errors.
- **Diff check:** `git diff --check` passed.

## Completed Admin dashboard SMS reminder monitoring page (Milestone 4D.2.3)

Added the SMS Reminder Monitoring item to the Admin dashboard and routed it through the existing content host:

- The navigation item follows the existing sidebar style and Admin visibility rule. The navigation method also checks
  the current session role before constructing the page. The XAML owns the single Click hookup.
- Dashboard composition creates the existing `AuthorizationService`, monitoring repository, monitoring service, and
  `AppointmentSmsReminderMonitoringViewModel` manually. The new view receives that ViewModel and starts its existing
  `LoadCommand` when loaded. `NavigationService` and the monitoring service authorization boundary are unchanged.
- The initial page displays all seven status counts, patient first/last name and patient number, appointment-local
  date/time, reminder type/status, and lifecycle timestamps formatted through `RegionalSettingsService`. It includes
  search and status/type/date filters, apply/clear/refresh actions, pagination, and loading/error states. The lifecycle
  formatter converts for display only; the stored UTC values are untouched. ProviderAccepted is described as provider
  acceptance, not confirmed recipient delivery. The view exposes no phone, message body, provider reference/response,
  credentials, or clinical data.
- No reminder scheduling, dispatch, worker, UniSMS client, schema, or migration behavior changed. No production
  database was accessed and no SMS was sent.

Verification results:

- **Focused monitoring ViewModel, service, and repository tests:** 34 passed, 0 failed, and 0 skipped.
- **Solution build:** succeeded with 0 errors and 10 existing CS0108 report-view `BorderBrush` warnings.
- **Diff check:** `git diff --check` passed.

The next Milestone 4D work is review and visual verification of the monitoring page. Provider delivery-status lookup and
operational handling for ambiguous outcomes remain separate future work.

## Completed UI theme foundation (UI Redesign Stage 1)

Added application-wide `Light`, `Dark`, and `System` theme preferences while preserving the existing MaterialDesign 3
defaults and application shell:

- Added matching Light and Dark resource dictionaries with semantic colors for shell surfaces, content, text, borders,
  navigation, inputs, disabled text, validation, selection, and accent states. The active palette is replaced in the
  application merged dictionaries, so existing and future `DynamicResource` consumers update immediately.
- Added a theme service that applies explicit preferences or follows the Windows app theme. System mode reads the
  current-user `AppsUseLightTheme` value, falls back to `SystemUsesLightTheme`, and listens for Windows user preference
  change notifications. If Windows theme settings cannot be read, it falls back to Light.
- Theme preference files are stored separately as
  `%LocalAppData%\Golddie\Preferences\theme-{staffId}.json`. The store uses same-directory temporary files and
  atomic replacement, contains only a theme name, and falls back to System for missing, malformed, or inaccessible
  files. It does not use clinic SQLite or `SystemSettingRepository`.
- After the existing login flow starts the session, `MainWindow` loads that session's staff ID preference before showing
  the dashboard. A small Light/Dark/System selector in the existing dashboard top bar applies changes immediately and
  saves them for the current staff account. Authentication, authorization, navigation, and session creation logic are
  otherwise unchanged.
- Migrated the shell and primary dashboard surfaces/text/selection states to semantic `DynamicResource` keys for
  visual theme validation. Dashboard content, layout, navigation, bindings, commands, status meanings, report styling,
  and other views remain unchanged.
- No database schema, migration, production SQLite access, or SMS behavior changed.

Verification results:

- **Theme and authorization tests:** 15 passed, 0 failed, and 0 skipped (9 theme tests and 6 existing authorization
  tests). The test build emitted 10 existing CS0108 report-view `BorderBrush` warnings.
- **Solution build:** succeeded with 0 errors and 0 warnings on the final build.
- **Diff check:** `git diff --check` passed.
- **Manual WPF verification:** Light/Dark theme switching works in the running application without restarting.
  Per-account preference restoration and live Windows System-theme detection were not manually verified.

Remaining redesign work is the incremental migration of other workflow views and dialogs to shared semantic resources.
Report/print styling remains separate from the application theme unless a later stage explicitly changes that scope.

## Completed application shell redesign (UI Redesign Stage 2.2)

Updated the dashboard shell while retaining its existing navigation, authorization, theme, and page-content behavior:

- Reorganized the sidebar into Workspace and Administration groups, added consistent Material Design icons, made the
  menu scrollable, and retained the Golddie brand and bottom-pinned sign-out action. Existing Admin-only visibility
  conditions and every navigation click handler remain in place.
- Reworked the top bar to show the current page's friendly presentation title and clinic context while retaining the
  theme selector and signed-in staff information. Titles map existing `NavigationService.CurrentPage` type names in the
  window code-behind; `NavigationService`, route names, and navigation destinations are unchanged.
- Continued using the existing semantic theme resources and retained the `CurrentView` content host without adding
  wrapper padding to existing pages. Active navigation now covers the related patient, appointment, report, and Admin
  destinations.
- No individual feature page, dashboard card, ViewModel, business logic, authorization rule, or theme preference code
  changed.

Verification results:

- **Solution build:** succeeded with 0 errors. The build emitted 10 existing CS0108 warnings about report-view
  `BorderBrush` members hiding `Control.BorderBrush` (five warnings for each WPF target).
- **Full solution tests:** 297 passed, 3 failed, and 0 skipped (300 total). The three failures are the existing
  `UniSmsCredentialServiceTests` secure-storage cases, which throw `IOException` while storing the API key in this
  environment. No shell-specific tests failed.
- **XAML checks:** Material Design PackIcon references compiled. Each XAML navigation Click declaration occurs once.
  The pre-existing Audit Log handler is also subscribed in the constructor, so that existing duplicate subscription
  remains. Admin visibility assignments, theme selector, and `CurrentView` binding were preserved.
- **Manual WPF verification:** not performed in this checkpoint. Please verify Admin and Nurse/Midwife navigation,
  active states across nested pages, page titles/clinic context, and Light/Dark/System switching in the running app.

## Dark mode monochrome palette and Administration group visibility

Updated Dark Mode to use a grayscale palette and corrected the sidebar's empty Administration group for staff accounts:

- Replaced the Dark palette's purple Material Design primary/secondary colors and semantic accents with grayscale
  surfaces, text, borders, navigation states, inputs, selection, and validation colors. LightTheme.xaml was not changed.
- The dashboard's cards and plot areas use theme resources. Dashboard charts now rebuild their paints on effective theme
  changes: Dark uses grayscale series, labels, separators, and dark plot backgrounds; Light restores the prior chart
  colors. Dark dashboard appointment status badges, errors, selections, and sign-out text use neutral colors while the
  existing Light-mode literals and status colors remain in place.
- The Administration heading and links are contained in a group whose visibility is driven by the actual visibility of
  its four child buttons. Existing Admin role checks and service/handler authorization remain unchanged; when every
  child is collapsed, the entire group collapses without reserving space.
- No feature-page forms, database code, authentication, navigation destinations, or business rules changed.

Verification results:

- **Focused DashboardViewModel and theme tests:** 20 passed, 0 failed, and 0 skipped. Added coverage that Dark chart
  series, labels, and grid separators are grayscale and that switching back to Light restores the existing chart
  series color.
- **Solution build:** succeeded with 0 errors and 10 existing CS0108 warnings about report-view `BorderBrush` members
  hiding `Control.BorderBrush` (five warnings emitted for each WPF target).
- **Full solution tests:** 298 passed, 3 failed, and 0 skipped (301 total). The three existing
  `UniSmsCredentialServiceTests` secure-storage cases failed with `IOException` while storing the API key in this
  environment; no theme or dashboard ViewModel tests failed.
- **Light palette:** `Themes/LightTheme.xaml` is unchanged.
- **Diff check:** `git diff --check` passed.
- **Manual WPF verification:** still needed for actual Dark/System switching, grayscale appearance of charts and dashboard
  controls, and Administration group visibility for Admin and Nurse/Midwife accounts. There is no existing automated
  WPF navigation visibility test harness.

### Dark theme startup palette correction

Fixed Dark theme resource loading with the installed MaterialDesignInXamlToolkit 5.4.0 configuration:

- `SecondaryColor="Grey"` was not accepted by the toolkit's secondary-color converter. The Dark dictionary now uses
  the supported `DeepPurple` token already used successfully by the Light dictionary, then overrides all six
  Material Design secondary brush resources with grayscale brushes. The Dark semantic palette remains monochromatic.
- Added an STA regression test that switches a real `ThemeService` through `WpfThemeResourceApplier`, loads the actual
  Dark ResourceDictionary, and checks the semantic and Material Design secondary brushes are grayscale.
- `LightTheme.xaml` was not modified. Light/Dark/System selection and the monochrome dashboard/sidebar behavior remain
  unchanged.

Verification results:

- **Focused theme and dashboard tests:** 21 passed, 0 failed, and 0 skipped, including actual Dark ResourceDictionary
  loading and grayscale secondary-resource checks.
- **Solution build:** succeeded with 0 warnings and 0 errors.
- **Full solution tests:** 299 passed, 3 failed, and 0 skipped. The three failures are the existing
  `UniSmsCredentialServiceTests` secure-storage tests, which throw `IOException` while storing the API key in this
  environment.
- **Manual WPF verification:** the user confirmed the final dashboard shell, monochrome Dark Mode, Administration
  visibility behavior, and Dark theme startup fix work in the actual application.
- **Light palette:** `Themes/LightTheme.xaml` remains unchanged.
- **Diff check:** `git diff --check` passed.

## Remaining roadmap

All items below are **pending**. Clinical policies and clinic workflow decisions remain subject to confirmation.

- Standardize archive-reason validation.
- Review concurrency handling for last-admin protection.
- Validate UserSession constructor arguments.
- Confirm the +8-hour prenatal date migration assumption.
- Decide whether archive operations should create RecordVersion entries.
- Review the StaffId foreign-key policy for audit logs and record versions.
- Improve exception handling and internal logging.
- Review role canonicalization and repository role invariants.
- Review manual handling of `Unknown` SMS outcomes; automatic retries remain intentionally disabled.

## Goldi UI Refinement � Stage 2: Tables and Data Displays

Standardized the 20 DataGrid instances discovered across 15 XAML files with the shared Goldi table system. Stage 1's theme dropdown, ThemeService, and shared button variants remain intact. Existing search/filter, sorting, selection, commands, loading/error handling, and report visibility bindings were not changed.

### Shared resources and visual changes

- `Themes/ControlStyles.xaml`: the existing `GoldiDataGridStyle` now enables two-row alternation and the existing cell keyboard-focus trigger draws a visible theme-aware focus border. Shared header, row, and cell dimensions, typography, selected/hover states, and semantic palette brushes remain the common baseline.
- `Views/DashboardView.xaml`: the Upcoming Appointments grid now bases its local visibility style on `GoldiDataGridStyle`; its row/cell styles inherit the shared design and use the shared selected-state colors. Removed its conflicting transparent/no-gridline surface overrides; retained its compact container sizing and double-click behavior.
- `Views/Reports/IndividualPatientRecordReportView.xaml` and `Views/Reports/PrenatalVisitReportView.xaml`: report DataGrid surfaces and headers now use theme-aware table/surface resources while keeping surrounding report-preview paper surfaces and print presentation unchanged.
- `Views/Reports/PrenatalCareReportView.xaml`: standardized the visit grid's row height to the shared 44-pixel value and switched its local header/cell colors to semantic theme resources. The nested vital-sign grid uses the shared implicit DataGrid styles.
- Removed the Laboratory Results DataGrid's local 56-pixel row override so it uses the shared row height.

### Discovered DataGrid checklist

All 20 instances below use the shared table styles, directly or through the implicit DataGrid style; each is standardized.

- [x] `Views/AppointmentOverviewView.xaml` � AppointmentsDataGrid
- [x] `Views/AppointmentRegistrationView.xaml` � PatientDataGrid (patient selection)
- [x] `Views/AppointmentSmsReminderMonitoringView.xaml` � reminder records
- [x] `Views/AuditLogManagementView.xaml` � AuditDataGrid
- [x] `Views/DashboardView.xaml` � UpcomingAppointments
- [x] `Views/PatientListView.xaml` � patient list
- [x] `Views/PatientMasterListReportView.xaml` � patient report
- [x] `Views/StaffManagementView.xaml` � StaffDataGrid
- [x] `Views/Reports/AppointmentReportView.xaml` � appointment report
- [x] `Views/Reports/IndividualPatientRecordReportView.xaml` � pregnancy, prenatal visit, vital sign, and laboratory result grids (4)
- [x] `Views/Reports/IndividualPatientRecordSelectionView.xaml` � patient selection
- [x] `Views/Reports/LaboratoryResultsReportView.xaml` � laboratory result report
- [x] `Views/Reports/PregnancySummaryReportView.xaml` � pregnancy report
- [x] `Views/Reports/PrenatalCareReportView.xaml` � prenatal visits and nested vital signs (2)
- [x] `Views/Reports/PrenatalVisitReportView.xaml` � vital signs and laboratory result grids (2)

No DataGrid-based screens were discovered for standalone pregnancy records or vital-sign lists; those modules use existing record/card layouts. The patient profile, prenatal visit, vital signs, laboratory results, and record-history displays include card/list presentations rather than DataGrids. They were intentionally left as card/history layouts; dialogs and report cards were not redesigned. Dashboard analytics layout was not changed.

### Verification

- **Solution build:** succeeded with 0 errors and 10 existing CS0108 warnings (five report-view `BorderBrush` name-hiding warnings emitted for each WPF target).
- **Focused theme/dashboard tests:** 22 passed, 0 failed, 0 skipped.
- **Full test suite:** 304 passed, 3 failed, 0 skipped (307 total). The three existing `UniSmsCredentialServiceTests` failures throw `IOException` while securely storing the API key in this environment. The DPAPI CurrentUser implementation was not changed.
- **Diff check:** `git diff --check` passed.
- **Theme/button preservation:** Stage 1 theme dropdown and ThemeService/persistence code were not changed. Shared button variant resources were not changed.
- **Manual WPF verification:** not performed. Verify table appearance, keyboard focus, selected/hover states, and table readability after Light/Dark/System changes in the running application.
- Work remains unstaged and uncommitted. Stage 3 has not been started.

Structured non-DataGrid displays reviewed and left in their current form: `Views/PatientProfileView.xaml` (record history, laboratory results, and pregnancy records), `Views/PrenatalVisitView.xaml` (visit cards), `Views/VitalSignsView.xaml` (vital-sign records), `Dialogs/RecordHistoryDialog.xaml` (change history), `Dialogs/LaboratoryResultsDialog.xaml` (result records), and `Views/Reports/PrenatalCareReportView.xaml` (visit record cards around the nested vital-sign grid). These are existing history/card presentations and were not converted or redesigned. SMS monitoring status-count cards were also left unchanged.

## Goldi Stage 3.1 - Report Generation Investigation and Stability Audit

### Crash investigation status

- **Exact root cause: not established.** The reported application close was not reproduced in this environment, and no user-side crash log, exception text, or stack trace was available. No code fix was made because static inspection alone does not justify attributing the close to a specific failure.
- Static tracing found no `Window.Close`, `Application.Shutdown`, or replacement of the main window in any Generate Report command path. The application uses the dashboard's `CurrentView` content host for the report workflow. `NavigationService.NavigateToView` assigns a UserControl and page name; it does not close a window.
- Report ViewModel generation methods execute service/data work in `try/catch/finally` and publish results/errors. The Individual Patient Record selection ViewModel invokes `ReportGenerated` inside its `try`; the dashboard handler constructs `IndividualPatientRecordReportView` and navigates to it. Failures in that synchronous callback are therefore caught by the command's generic catch rather than closing a window directly.
- `FixedDocument` creation, `DocumentViewer`, print dialog, and PDF queue work are called from Print Preview/Print/PDF paths, not from the Generate Report commands, except Prenatal Visit's report query is auto-started on the report view's `Loaded` event. This narrows the code path, but does not prove the cause of the reported close.
- The application has no registered `DispatcherUnhandledException` diagnostic handler. An unhandled WPF dispatcher/native rendering failure remains possible, but there is no evidence tying one to this report action. There is also no application log or crash dump in the inspected project that identifies an exception.
- Do not launch the app as part of this static audit: `App.OnStartup` calls `InitializeDatabaseAsync`, which runs EF migrations. A safe live reproduction needs a controlled test database/startup path plus the exact report, filters, and data that trigger the close. No production migration or database operation was performed.

### Report audit checklist

All eight requested reports and the shared selection/navigation/render/print infrastructure were inspected. Each Generate entry is tracked below.

- [x] **Appointment Report** - `ReportsView.AppointmentReportButton_Click` creates `AppointmentReportView` with `AppointmentReportViewModel`; `GenerateReportCommand` calls `AppointmentReportService`, which delegates filtered dates/search/status to `AppointmentService.GetForReportAsync` and its repository query. Preview is a hand-built WPF `FixedDocument`/`ReportPageComposer`; print uses `PrintDialog`, PDF uses the Microsoft Print to PDF queue. ViewModel and preview have catches; print button callback itself does not wrap `ShowDialog`/`PrintDocument` in a local catch. Existing XAML report summary and results grid remain separate from the printed document.
- [x] **Clinic Activity Report** - `ReportsView.ClinicActivityReportButton_Click` supplies `ClinicActivityReportViewModel`; `GenerateReportCommand` calls `ClinicActivityReportService`, which sequentially combines patient, pregnancy, prenatal visit, laboratory, and appointment counts, record-date and patient-ID queries, and monthly totals through their services/repositories. The screen also refreshes dashboard-style chart data when `Report` changes. Preview constructs a WPF `FixedDocument` directly; print/PDF use WPF printing. Generation and outer preview have catches; PDF has a catch, while the print callback is a separate path. No service or repository migration/query changes were made.
- [x] **Individual Patient Record Report** - `ReportsView.IndividualPatientRecordButton_Click` opens `IndividualPatientRecordSelectionView`; its Generate command calls `IndividualPatientRecordReportService` -> `PatientService.GetIndividualPatientRecordReportAsync` -> `PatientRepository.GetIndividualPatientRecordReportAsync`, then calculates the existing obstetric summary. `ReportGenerated` is forwarded to `DashboardWindow.ShowIndividualPatientRecordPreview`, which creates the report UserControl and sets it as the dashboard content. The report UserControl displays the bound report; its Print Preview separately builds a WPF `FixedDocument`/composer. Generation, outer preview, and PDF paths catch exceptions; print callback is separate. Selection loading and report generation have ViewModel catches.
- [x] **Laboratory Results Report** - `ReportsView.LaboratoryResultsReportButton_Click` injects `LaboratoryResultsReportViewModel`; its Generate command calls `LaboratoryResultsReportService` -> `LaboratoryResultService.GetForReportAsync` -> repository query. Preview is a manually composed `FixedDocument`/`ReportPageComposer`; print and Microsoft Print to PDF use WPF printing. Generation and outer preview/PDF paths catch; print callback is separate. The XAML grid/summary and printable document are distinct renderings.
- [x] **Patient Master List Report** - `ReportsView.PatientMasterListButton_Click` reuses its `PatientMasterListViewModel`; Generate calls `PatientReportService` -> `PatientService.GetPatientMasterListAsync` -> patient repository query. The view has a bound XAML table and separately creates a paged `FixedDocument` for preview/print/PDF. Generation, outer preview, and PDF paths catch; print callback is separate. It is opened by navigation, not a new owner window.
- [x] **Pregnancy Summary Report** - `ReportsView.PregnancySummaryReportButton_Click` injects `PregnancySummaryReportViewModel`; Generate calls `PregnancySummaryReportService` -> `PregnancyService.GetForReportAsync` -> pregnancy repository query. Preview uses a manually composed WPF `FixedDocument`/`ReportPageComposer`; print and PDF use WPF printing. Generation, outer preview, and PDF paths catch; print callback is separate. The report view has an additional constructor/navigation catch at the Reports screen entry point.
- [x] **Prenatal Care Report** - `ReportsView.PrenatalCareReportButton_Click` injects `PrenatalCareReportViewModel`; Generate calls `PrenatalCareReportService` -> `PatientService.GetPrenatalCareReportAsync` -> patient repository query, returning visit/vital-sign related report data. Preview uses a manually composed WPF `FixedDocument`/`ReportPageComposer`; print/PDF use WPF printing. Generation, outer preview, and PDF paths catch; print callback is separate. XAML report table/card rendering and the printable document are separate.
- [x] **Prenatal Visit Report** - `DashboardWindow.ShowPrenatalVisitReport` creates its services/ViewModel, navigates to `PrenatalVisitReportView`, then executes Generate on `Loaded`. The service loads the selected visit with pregnancy/patient/vitals through `PrenatalVisitService` and linked lab results through `LaboratoryResultService`. The XAML report is bound to the resulting record; preview separately builds a portrait WPF `FixedDocument`; print/PDF use WPF printing. The command and outer preview/PDF paths catch; print callback is separate. This one is generated automatically at view load rather than by the report-catalog Generate button.

### Shared implementation findings and remaining risks

- No third-party report-generation package is used. All printable documents are constructed with WPF `FixedDocument`, `DocumentPage`, `DrawingVisual`/`DrawingContext`, and `DocumentViewer` code in report view code-behind.
- The Generate commands retrieve report models; they do not create or show a print-preview Window. Print preview creates an owned modal Window using `Window.GetWindow(this)` where available. No report-generation path sets the application main window or explicitly exits the app.
- Several reports duplicate `ReportPageComposer` implementations and pagination/drawing code. Clinic Activity and Patient Master List have separate custom page builders; Prenatal Visit uses portrait page geometry while the other reviewed print reports use landscape geometry. On-screen XAML report layouts and print layouts are independent and not guaranteed to match.
- Most ViewModels catch service exceptions, but several expose raw exception messages while others replace them with generic messages. This affects diagnosis quality and consistency; it is not evidence of the application-close cause.
- Print/PDF callbacks and document generation are separate from Generate Report. Uncaught synchronous printing failures may still surface as dispatcher exceptions. No proof connects those paths to the reported Generate click; do not conflate them.

### Recommended next sequence (pending review)

1. Capture the failing report name, selected filters/record, reproduction steps, and exact timestamp. Reproduce with a controlled copy of the database and an attached debugger; record the first-chance/dispatcher exception and full stack trace before changing code.
2. If the trace enters a Generate command/service/query, add a focused regression test at the service/ViewModel boundary and make the smallest root-cause correction. If it enters XAML rendering or print document code, reproduce that path independently and cover document construction without invoking a real printer.
3. Only after diagnosis and review, make report rendering/exception consistency changes in a separate Stage 3.2 scope. Preserve report calculations, clinical content, source queries, and workflow behavior.

### Existing test and verification status

- Existing report-focused tests found: `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`. They cover selected service/query behavior, not WPF navigation, Dispatcher failures, XAML realization, or FixedDocument creation for all reports.
- **Focused report tests:** 15 passed, 0 failed, 0 skipped.
- **Solution build:** succeeded with 0 errors and 5 CS0108 warnings for report-view `BorderBrush` fields hiding `Control.BorderBrush`.
- **Full solution tests:** 304 passed, 3 failed, 0 skipped (307 total). The three failures are the existing UniSMS secure-storage tests throwing `IOException` while saving the API key in this environment. The DPAPI CurrentUser implementation was not changed.
- **Manual reproduction:** not performed. The app was not launched because its startup path runs EF migrations. No root cause is claimed without a reproduction trace.
- **Diff check:** `git diff --check` passed. Only this progress document was changed for Stage 3.1; all accumulated source changes remain untouched and unstaged. Stage 3.2/report redesign has not started.

### Stage 3.1 follow-up - Foreground UnsetValue evidence

The user supplied a reproduced runtime exception: `InvalidOperationException: '{DependencyProperty.UnsetValue}' is not a valid value for property 'Foreground'`, with the stack in WPF TextBlock layout/rendering. Static inspection now identifies a matching unresolved resource in the generated Individual Patient Record view:

- `Views/Reports/IndividualPatientRecordReportView.xaml:26` sets `SectionTitleStyle`'s `TextBlock.Foreground` to `{StaticResource MainText}`.
- `Views/Reports/IndividualPatientRecordReportView.xaml:39` sets `FieldValueStyle`'s `TextBlock.Foreground` to the same key. The first section title target is the `TextBlock` "1. Patient Information" at line 147; multiple patient detail TextBlocks use `FieldValueStyle` starting at line 165.
- The Stage 1 XAML diff removed the view-local `MainText` brush at the top of this file. `rg` confirms there is no `MainText` resource definition anywhere under `MaternityManagementSystem`; `LightTheme.xaml` and `DarkTheme.xaml` define `PrimaryText`, `ReportPaperText`, and `ReportPaperSecondaryText`, but not `MainText`.
- The `SectionTitleStyle` is applied to the first section heading after the report header/actions, so the first likely render target is that heading. The stack supplied by the user has no XAML source line or visual identity, so the exact TextBlock instance that threw cannot be distinguished from other TextBlocks using the same broken setter. The unresolved Foreground source itself is identified.
- The same stale `MainText` foreground setters also occur in `Views/Reports/PrenatalVisitReportView.xaml:29` and `:42`; that report may have the same failure if shown. Both report XAMLs also reference a removed `CardBorder` key in a BorderBrush style setter (Individual Patient Record line 16, Prenatal Visit line 19), which is a separate missing-resource defect and does not explain the reported Foreground property.
- This was caused by deleting report-local legacy brushes during theme conversion while leaving two styles bound to the deleted `MainText` key. Other report pages use the new `ReportPaperText`/semantic resources and do not contain `MainText` references.

**Most likely root cause:** the deferred `MainText` StaticResource in the report's TextBlock styles resolves to `DependencyProperty.UnsetValue`, which WPF later rejects when TextBlock layout reads its Foreground. This directly matches the property and stack reported by the user. Runtime source attribution to one particular TextBlock remains unverified without a debugger/source line.

**Smallest safe proposed fix (not applied):** change the two report TextBlock style setters to the already defined `ReportPaperText` resource, which matches the report's white paper-style cards and existing report headings; replace the separate stale `CardBorder` reference with `ReportPaperBorder` or another established semantic border resource. Apply the equivalent key replacements to Prenatal Visit Report to prevent the same failure there. Do not add a second palette or alter report data/layout.

No temporary diagnostics, source/XAML changes, build, or tests were made for this follow-up. The earlier Stage 3.1 build/test results remain as recorded above. This finding supersedes the earlier "root cause not established" assessment for the reported Foreground exception, while the exact runtime TextBlock instance and any additional failures remain unverified.

### Stage 3.1.2 - Report resource-reference fix

Applied the confirmed missing-resource corrections without changing report data, layout, navigation, or behavior:

- `Views/Reports/IndividualPatientRecordReportView.xaml`: `SectionTitleStyle` and `FieldValueStyle` now use the defined `ReportPaperText` brush; `SectionCardStyle` now uses the defined `ReportPaperBorder` brush.
- `Views/Reports/PrenatalVisitReportView.xaml`: the corresponding `SectionTitleStyle` and `FieldValueStyle` use `ReportPaperText`; `SectionCardStyle` uses `ReportPaperBorder`.
- Both replacement keys are defined in both `Themes/LightTheme.xaml` and `Themes/DarkTheme.xaml`. `WpfThemeResourceApplier` switches between these dictionaries, and the report cards are white report-paper surfaces, making these existing report-specific resources appropriate in both modes.
- Confirmed no `MainText` or `CardBorder` references remain in either affected XAML file.

Verification:

- **Solution build:** succeeded with 0 errors and 10 existing CS0108 warnings for report-view `BorderBrush` fields hiding `Control.BorderBrush`.
- **Focused report tests:** 15 passed, 0 failed, 0 skipped (`ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`). These tests do not instantiate the affected report views.
- **Diff check:** `git diff --check` passed.
- **Manual WPF verification:** not performed. The application was not launched because startup runs EF migrations. Do not consider the runtime rendering issue confirmed resolved until the Individual Patient Record Report and Prenatal Visit Report are manually opened in Light and Dark themes.
- No schema changes or migrations were run. The existing UniSMS DPAPI CurrentUser implementation was not changed. All edits remain unstaged and uncommitted.
- **Theme resource tests:** `ThemeServiceTests` passed 11/11. Along with direct inspection confirming both active theme dictionaries define `ReportPaperText` and `ReportPaperBorder`, this verifies the Light and Dark palette dictionaries load through the existing theme applier; the app itself was not launched.

## Goldi Stage 3.3 - Report UI Standardization Audit (Audit Only)

### Audit scope and baseline

This is a source audit only; no report XAML, C#, styles, resources, or report behavior was changed. The branch is `master` at HEAD `2c9129f591e2dd97178211c726782a337a8eff40`. The existing staged diff is empty. The working tree contains the intentional accumulated prior-stage edits (70 modified tracked paths and 5 untracked files, including the existing theme/control resources); those changes were preserved. The user reports that the Stage 3.2 resource-reference fix was manually verified. This Stage 3.3 audit did not launch WPF or independently perform visual verification.

### Report-by-report comparison

The observations below come from the current XAML/code paths. They describe implementation, not a new visual test.

- [x] **Appointment Report** - Selection/configuration and preview share `AppointmentReportView`: start/end appointment dates, patient search, status selector, Clear Filters, Generate, loading/error feedback, summary metrics, no-match state, and a results DataGrid. The screen uses the report-paper palette and current shared DataGrid baseline. Print creates a landscape 1056x816 WPF `FixedDocument` with configured clinic name, date/status summary, appointment table, generated timestamp, and numbered footer. The private composer paginates and repeats section/table headings; its main table row height is 42. A separate 1100x750 owned preview window has Print and Microsoft Print to PDF actions.
- [x] **Clinic Activity Report** - The configuration offers start/end dates and Clear/Generate actions; the report screen also presents summary counts/charts and an unassigned-date explanation. There is loading/error feedback, but no separate empty-result state because the report is a count/series summary. Its printed landscape 1056x816 document is drawn directly with `FixedPage`: clinic/date header, activity summary/status breakdown, monthly activity table, and numbered header/footer. Pagination is explicit: 5 monthly rows on page one and 19 on subsequent pages. Its preview window is distinct (1150x850, minimum size, hardcoded pale background) and uses a different toolbar/layout; PDF lookup searches installed queues and reports when Print to PDF is missing.
- [x] **Individual Patient Record Report** - It has a separate patient-selection screen with search, a paged patient DataGrid, selection guidance/status/error text, and a Generate action; the report view itself has no data filters. The report preview XAML shows patient information, obstetric summary, pregnancy, prenatal visit, vital-sign, and laboratory sections. The separate landscape 1056x816 print document uses its own private composer, dynamic clinic name, repeated section/table headings, generated timestamp, and numbered footer; page breaks are based on content/table heights. It uses the usual 1100x750 preview-window pattern.
- [x] **Laboratory Results Report** - Configuration includes start/end record dates, patient search, and test-name search, with Clear/Generate, loading/error feedback, summary counts, and a no-matching-record state. The results grid and print document are separate presentations. Print uses a landscape 1056x816 fixed document with clinic identity, filter/summary metadata, laboratory result table, generated time, and page-number footer. The private composer adapts table row height for long cells (base 72) and repeats the table heading across pages. Preview uses the common 1100x750 shell pattern.
- [x] **Patient Master List Report** - Filters are on `PatientMasterListReportView`: registration-date range, sex, and patient search, with Clear/Generate, loading/error, summary, and a no-match message. The XAML view contains both configuration and result table. Print builds a separate landscape 1056x816 document with clinic name, generated/filter metadata, patient table, alternating rows, and page numbering. Pagination uses 12 records on the first page and 15 thereafter. Its preview follows the 1100x750 shell pattern.
- [x] **Pregnancy Summary Report** - Configuration includes start/end dates, patient search, and pregnancy status, with Clear/Generate, loading/error, summary, and an explicit no-pregnancy state. Print uses a landscape 1056x816 fixed document, clinic identity, summary/filter metadata, pregnancy table, generated timestamp, and numbered footer. Its private composer paginates and repeats table headings; its defined table row height is 76. Preview follows the common shell pattern.
- [x] **Prenatal Care Report** - Configuration includes start/end dates and patient search, with Clear/Generate, loading/error, report summary, and no-matching-visits state. XAML presents visit records and nested vital-sign information. The landscape 1056x816 print document uses a private composer, clinic identity, summary and visit tables, generated metadata, page breaks, repeated table headers, and numbered footer. Preview follows the common shell pattern.
- [x] **Prenatal Visit Report** - This report has no report-catalog filters. `DashboardWindow.ShowPrenatalVisitReport` supplies the selected visit and auto-runs generation when the view loads. The screen presents patient/pregnancy/visit details and vital-sign/laboratory tables, with loading/error and explicit no-vitals/no-lab states. Its separately drawn print document is portrait (816x1056), uses a fixed `GOLDDIE` identity and generated timestamp, and adds its `FixedPage` once to the document; unlike the other seven, the inspected builder has no page loop, numbered footer, or overflow/page-break handling for long vital-sign or laboratory lists. This is an implementation difference and pagination risk to validate before altering behavior. Its preview window uses 1100x750 but otherwise remains hand-built.

### Shared inconsistencies observed

- Configuration screens share a recognizable report-card pattern but do not form one consistent selector: six reports expose filters in their report view; Individual Patient Record uses a separate paged patient-selection view; Prenatal Visit is launched for a selected record and auto-generates. Filter combinations differ by report. Clinic Activity is chart/summary-oriented while the others are primarily tables/details.
- Print documents are separate hand-built renderings rather than exports of the on-screen XAML, so columns, summaries, empty states, and typography can diverge between the screen and printout.
- Seven documents use landscape 1056x816; Prenatal Visit is portrait 816x1056. Page-break policies differ: content-aware composer pagination in five documents, fixed row-capacity pagination in Clinic Activity and Patient Master List, and one fixed page in Prenatal Visit. Clinic Activity has 5/19 row capacity, Patient Master List 12/15, table row sizing differs (for example 42 appointment, 72 laboratory, 76 pregnancy), and only the Prenatal Visit builder lacks page numbering/footer.
- Header/footer construction, generated-time formatting, table drawing, alternate fills, borders, and typography are repeated in report-specific code. Clinic Activity has its own drawing routines; Patient Master List has a separate fixed-row paginator; Prenatal Visit draws a single page directly.
- Most preview windows use a 1100x750 layout and an owned modal window. Clinic Activity is 1150x850 with minimum dimensions and a pale hardcoded background. Preview toolbar construction and button padding/colors also differ; many report-screen buttons set primary theme brushes locally, while print-toolbar buttons are created in C# rather than using a shared report preview control.
- On-screen report pages mostly use `ReportPaperBackground`, `ReportPaperText`, `ReportPaperSecondaryText`, `ReportPaperBorder`, and semantic status brushes. White report-paper surfaces and dark text are intentionally preserved in both themes. Print documents use hardcoded white/black/gray brushes and Arial typography for paper output; Clinic Activity also hardcodes preview chrome colors. These choices are readable print conventions but mean print/preview chrome is not governed uniformly by theme resources.
- Empty/loading/error treatment varies: Appointment, Laboratory, Patient Master, Pregnancy Summary, and Prenatal Care each show report-specific no-match text; Prenatal Visit has per-section no-data text; Individual Patient Selection uses a status message for search/no-result feedback; Clinic Activity presents zero-count summaries rather than an empty report. Error messages vary between raw exception text and generic text across ViewModels.
- Screen-level DataGrids use the shared Goldi DataGrid resource baseline established in Stage 2. Printed tables are custom WPF elements and do not inherit those styles.

### Existing reusable components

- `Themes/ControlStyles.xaml` contains shared button variants, input styles, report label/text helpers, and `GoldiDataGridStyle` plus shared header/row/cell styles. `LightTheme.xaml` and `DarkTheme.xaml` both contain the report-paper semantic brushes and status colors.
- Report screen code already reuses `RegionalDateOnlyConverter`, `RegionalDateTimeConverter`, and `RegionalSettingsService` for regional date/time output. Report services/ViewModels and `NavigationService`/dashboard `CurrentView` are shared application architecture for data generation and view routing.
- Five code-behind files contain a **private nested** `ReportPageComposer` (`AppointmentReportView`, `IndividualPatientRecordReportView`, `LaboratoryResultsReportView`, `PregnancySummaryReportView`, and `PrenatalCareReportView`). They are similar in name and responsibility but are not a shared reusable component. Clinic Activity, Patient Master List, and Prenatal Visit each have their own separate page construction.
- No shared report header/footer/table/document builder or common preview-window component was found. `FixedDocument`, `FixedPage`, `DocumentViewer`, `PrintDialog`, and the Windows Microsoft Print to PDF queue are WPF/Windows facilities, not a reporting package.

### Recommended standardization priorities (recommendations, not implemented)

1. Keep report data/services and clinic workflow fixed. Standardize the visible report configuration hierarchy, filter spacing, and common actions against existing shared controls.
2. Define a small shared print-document foundation for page size/margins, typography, title/clinic metadata, section heading, table header/row/cell, and footer/page count. Reuse only after proving it fits the existing WPF `FixedDocument` patterns; keep report-specific sections and data mapping in their current views.
3. Align pagination and repeated header/footer behavior with explicit per-report content requirements. Review Prenatal Visit's single-page output and orientation with representative data before making any layout or pagination decision.
4. Align preview window sizing, owner behavior, toolbar actions, and PDF-unavailable/error feedback while keeping print pages paper-white and readable in both app themes.
5. Standardize empty/loading/error presentation without changing exception semantics or report calculations, then verify representative data volumes, Light/Dark mode, print preview, physical print, and PDF on a controlled copy.

### Proposed implementation sequence and likely files

1. **Checkpoint A - configuration screen inventory and shared chrome** (small XAML-only checkpoint): `Views/ReportsView.xaml`, `Views/Reports/AppointmentReportView.xaml`, `ClinicActivityReportView.xaml`, `IndividualPatientRecordSelectionView.xaml`, `LaboratoryResultsReportView.xaml`, `PatientMasterListReportView.xaml`, `PregnancySummaryReportView.xaml`, `PrenatalCareReportView.xaml`, and `PrenatalVisitReportView.xaml`. Preserve each report's filter set, bindings, states, and navigation. Use shared existing control resources before creating anything new.
2. **Checkpoint B - preview shell consistency** (separate checkpoint): report view code-behind files for Appointment, Clinic Activity, Individual Patient Record, Laboratory Results, Patient Master List, Pregnancy Summary, Prenatal Care, and Prenatal Visit. Consider a single small WPF preview-window/toolbar helper only if it removes meaningful duplication without coupling report data; preserve existing owner, print queue and cancellation behavior.
3. **Checkpoint C - document primitives and one pilot report**: add a narrowly scoped report-document helper under the existing Reports namespace, then adapt one representative composer first (Appointment or Laboratory Results) in its code-behind. Validate page geometry, table widths, repeated headers, footer numbering, and output against the current document before migrating another report.
4. **Checkpoint D - migrate the remaining landscape composers**: `AppointmentReportView.xaml.cs`, `IndividualPatientRecordReportView.xaml.cs`, `LaboratoryResultsReportView.xaml.cs`, `PregnancySummaryReportView.xaml.cs`, and `PrenatalCareReportView.xaml.cs`, followed by the custom `ClinicActivityReportView.xaml.cs` and `PatientMasterListReportView.xaml.cs` builders where shared primitives fit. Keep report-specific summary/table definitions local.
5. **Checkpoint E - Prenatal Visit pagination and final validation**: `PrenatalVisitReportView.xaml.cs` (and its XAML only if screen hierarchy requires it). Decide portrait/landscape with representative vitals/lab volume; add page-break/footer behavior only after expected report-length requirements are reviewed. Then manually compare each report screen/preview/print/PDF in Light and Dark modes.

### Risks and boundaries

- Report row heights, first/subsequent page capacities, portrait/landscape geometry, section order, repeated tables, and filter labels affect printed records and readability; changing them can omit or displace data. Do not change report data, calculations, query shape, or clinical interpretation as part of visual standardization.
- Reusing a page composer too aggressively could force report-specific page layouts into a lowest-common-denominator design. A pilot and output comparison are required before migrating all reports.
- The current app's startup path runs EF migrations. Any future manual WPF validation must use an explicitly controlled database/startup environment; do not use production data for page-volume testing.
- This stage contains no implementation changes. `git diff --check` is the only requested verification for this audit; no build or tests were run.

## Goldi Stage 3.3.1 - Shared Report Design Foundation (Individual Patient Record pilot)

### Implemented

- Added `Themes/ReportDesign.xaml`, a report-only resource dictionary with fixed paper colors, shared page-margin token, report card/title/subtitle/metadata/section/label/value/footer styles, and a neutral DataGrid/table baseline. Its brushes are literal paper values and do not follow the Light/Dark application dictionaries.
- Scoped the dictionary to `IndividualPatientRecordReportView.xaml`. The report canvas and content now use fixed white, dark-gray, gray and neutral-border colors, including table rows, labels, section cards and preview actions. The report still retains its existing section order, data bindings, fields, calculations, orientation, pagination and print/PDF workflow.
- Kept clinic identity dynamic through the existing clinic setting lookup; no clinic-specific value was added to the shared resources.
- Left the five private `ReportPageComposer` implementations intact. No other report was edited by this checkpoint.

### Files changed in this checkpoint

- `MaternityManagementSystem/Themes/ReportDesign.xaml` (new)
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordReportView.xaml`
- `DEVELOPMENT_PROGRESS.md`

The working tree also contains accumulated edits from earlier checkpoints; they remain unstaged and preserved.

### Verification

- **Solution build:** succeeded with 0 errors and 10 existing CS0108 warnings (report-view `BorderBrush` fields hiding `Control.BorderBrush`).
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (theme service plus existing report test groups).
- **Diff check:** `git diff --check` passed. WPF XAML compilation succeeded, including the new report dictionary and the report view resource references.
- Manual WPF Light/Dark selection-screen and report-preview verification was not performed. Application launch was avoided because startup applies EF migrations.
- PDF/physical print output was not manually inspected. The existing fixed-document renderer remains paper-oriented by its explicit white page and neutral print brushes; actual printer/PDF rendering still requires manual verification.

### Remaining issues and manual checks

- Confirm the report selection screen remains theme-aware in Light and Dark, and that Individual Patient Record preview remains white in both modes.
- Inspect long records, table clipping, PDF output and physical print output on a controlled, non-production database copy before accepting the visual checkpoint.
- The metadata style and page-margin token are available for later pilots; report-specific layout may continue to vary. Other seven reports are out of scope.

## Goldi Stage 3.3.2 - Shared Print Components

### Review and scope

Compared the five private `ReportPageComposer` implementations in Appointment, Individual Patient Record, Laboratory Results, Pregnancy Summary, and Prenatal Care. Their shared presentation was genuinely identical for landscape page size and margins, white page creation, header placement and typography, footer rule and page numbering, Arial text placement, section heading construction, and table-cell rendering. Their report titles/metadata values, metadata font size in Individual Patient Record, table schemas and widths, row heights, cell body font sizes (7.5 or 8), report content, empty states, data formatting, and pagination decisions remain report-specific.

### Implemented

- Added `Views/Reports/ReportPrintComponents.cs` as a small WPF-only set of fixed-paper primitives. It owns common landscape geometry, neutral paper brushes, page creation, clinic/report header rendering, section-heading visuals, table-cell visuals, text placement, and page footers with page numbers.
- Migrated all five landscape `ReportPageComposer` implementations to the shared primitives. Each nested composer remains in its report module as the report-specific content/layout orchestrator; filtering, source data, calculations, content order, table columns, row sizing, and `EnsureSpace`/page-break decisions remain local.
- Kept the existing per-report captions and metadata strings, including the Individual Patient Record patient metadata, passed into the shared header renderer. Preserved the different header metadata font sizes and table body font sizes.
- Consolidated the duplicated page geometry and neutral print brush declarations through shared constants and brushes. The shared primary text brush is `#202020`, aligned to `ReportDesign.xaml` (the five prior view-local brushes were `#262626`). No application theme resource is used by the fixed-document primitives.
- Prenatal Visit, Clinic Activity, Patient Master List, all report XAML selection/preview screens, and preview/export workflows are unchanged by this checkpoint. Prenatal Visit pagination was not changed.

### Files changed in this checkpoint

- `MaternityManagementSystem/Views/Reports/ReportPrintComponents.cs` (new)
- `MaternityManagementSystem/Views/Reports/AppointmentReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/LaboratoryResultsReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/PregnancySummaryReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/PrenatalCareReportView.xaml.cs`
- `DEVELOPMENT_PROGRESS.md`

The worktree contains accumulated earlier changes; all remain unstaged and preserved.

### Composition comparison and verification

- **Source comparison:** all five still create landscape 1056x816 pages with 40-point margins, header content start at 110, footer at page height minus 42, and content bottom 18 points above the footer. The shared primary-text color is now `#202020` per the Stage 3.3.1 design reference (previous local value `#262626`); remaining print geometry and structure are unchanged. Existing report title strings, metadata content/font sizes, section/content ordering, table widths and report-specific row heights/font sizes were retained. Each existing footer call still supplies the same clinic name, page index, and page count. Pagination checks remain in each report composer unchanged.
- **Solution build:** succeeded, 0 warnings and 0 errors.
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (`ThemeServiceTests`, `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, `PrenatalVisitReportLaboratoryTests`). These tests cover report data/services and theme behavior; they do not instantiate or visually compare the five FixedDocuments.
- **Resource/XAML check:** no XAML resources were changed for this checkpoint. The application and test assemblies compiled successfully with the new WPF print component references.
- **Diff check:** `git diff --check` passed.
- **Manual visual verification:** not performed. PDF and physical printer output were not opened or inspected. The app was not launched because startup runs EF migrations.

### Remaining work

- Manually compare representative multi-page output and PDF/physical printing for the five affected reports in a controlled, non-production environment. Verify page breaks, header/footer positions, table clipping, and fixed Light/paper appearance.
- Existing report-specific layouts remain intentionally separate. Preview/export standardization and the remaining report implementations belong to later checkpoints.

## Goldi Stage 3.3.3 - Report Preview and PDF Export Standardization

### Implemented

- Added `Views/Reports/ReportPreviewWindow.xaml` and `.xaml.cs` as the common preview shell for all eight reports. It uses fixed paper resources from `Themes/ReportDesign.xaml`, a near-white toolbar, explicit neutral action-button templates, a white `DocumentViewer`, and its built-in page navigation and zoom controls. The shell does not consume application theme brushes.
- Added `Views/Reports/ReportPdfExportService.cs` to centralize the Microsoft Print to PDF queue, North America Letter ticket setup, per-report orientation, job-name submission, cancellation behavior, and common PDF error dialog.
- Migrated each report's preview workflow to the shared window and exporter while leaving report-specific `FixedDocument` creation, data, and pagination in place.
- Preserved Clinic Activity's installed-queue name search, missing-queue warning, and default print-ticket behavior through the shared exporter's specific options. Its clinic-specific PDF error message remains.
- Preserved each report's title, print job name, owner, initial window size, minimum size where present, page orientation, and pre-preview report-availability checks. Prenatal Visit remains portrait. Report generation loading, empty, and error states remain in each report screen; no data-generation behavior was changed.
- Froze the shared `SolidColorBrush` instances in `ReportPrintComponents.cs`. Their colors and use remain unchanged; freezing prevents mutation of these shared paper brushes.
- Kept report selection/configuration screens theme-aware and did not change any report selection XAML, queries, document content builders, page sizes, or pagination.

### Files changed in this checkpoint

- `MaternityManagementSystem/Themes/ReportDesign.xaml`
- `MaternityManagementSystem/Views/Reports/ReportPrintComponents.cs`
- `MaternityManagementSystem/Views/Reports/ReportPreviewWindow.xaml` (new)
- `MaternityManagementSystem/Views/Reports/ReportPreviewWindow.xaml.cs` (new)
- `MaternityManagementSystem/Views/Reports/ReportPdfExportService.cs` (new)
- `MaternityManagementSystem/Views/Reports/AppointmentReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/ClinicActivityReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/LaboratoryResultsReportView.xaml.cs`
- `MaternityManagementSystem/Views/PatientMasterListReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/PregnancySummaryReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/PrenatalCareReportView.xaml.cs`
- `MaternityManagementSystem/Views/Reports/PrenatalVisitReportView.xaml.cs`
- `DEVELOPMENT_PROGRESS.md`

The worktree contains earlier accumulated changes; all changes remain unstaged and uncommitted.

### Verification

- **Solution build:** succeeded with 0 warnings and 0 errors. WPF compilation resolved the new preview window XAML and its report resource references.
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (`ThemeServiceTests`, `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`). Existing tests do not exercise WPF preview windows or a printer queue; no test harness for interactive print dialogs is present, so no duplicate implementation-detail tests were added.
- **Resource/source check:** all eight report views reference `ReportPreviewWindow`; the shared window and styles use fixed paper resources and contain no app-theme DynamicResource references. Seven reports use the common letter-size PDF ticket with their existing orientation; Clinic Activity retains queue search and does not override its default ticket.
- **Diff check:** `git diff --check` passed.
- **Database/application:** no database/schema changes or migrations were run. Goldi was not launched because startup can apply migrations.

### Manual verification still required

- Open all eight previews while Goldi is set to Light, Dark, and System. Confirm the report pages and preview toolbar stay paper-light while report selection/configuration screens follow the selected app theme.
- Check DocumentViewer page alignment, zoom/navigation, and readability for representative short and multi-page records.
- Exercise Save as PDF for each report, including Microsoft Print to PDF unavailable/cancel paths and Clinic Activity's queue lookup. Inspect PDF page size, orientation, page breaks, paper colors, typography, and filenames.
- Print representative reports to a physical printer and compare against the preview/PDF. These checks were not performed in this checkpoint.

### Boundary

Stage 3.3.3 is complete. Preview/export work for later report stages has not started.

### Stage 3.3.3 PDF export regression follow-up

- **Observed regression:** after a successful PDF export from Individual Patient Record, Save as PDF on another report opened the Windows printer-selection dialog.
- **Confirmed root cause:** `ReportPdfExportService.Export` explicitly called `PrintDialog.ShowDialog()` on every PDF export. That is the same printer-selection UI used by the Print action. The preview windows are constructed per report and retain only their own readonly document and export settings; inspection found no shared preview instance, stale callback, duplicate event subscription, or fallback from PDF into Print.
- **Why the first export appeared to work:** the first operation still followed the PDF queue path and could complete after the printer dialog was accepted, but it included the wrong printer-selection step. The same dialog was opened again for later report exports; the issue was repeatable behavior in the common service, not a stale report document.
- **Fix:** PDF export now sends the document directly through a `PrintDialog` configured with the Microsoft Print to PDF queue, without calling `ShowDialog()`. This avoids printer selection and lets the PDF driver present its Save Output As dialog. The Print button continues to call `ShowDialog()` on its own separate path. Orientation, Letter ticket setup, print job names, Clinic Activity queue lookup/default ticket behavior, and existing error feedback are retained.
- **Files changed:** `MaternityManagementSystem/Views/Reports/ReportPdfExportService.cs` and this progress document.
- **Automated verification:** solution build succeeded with 0 warnings and 0 errors; focused report/theme tests passed (26 passed, 0 failed); `git diff --check` passed. WPF compilation resolved the preview/export code and XAML. No preview UI, print queue, PDF driver, database, or production data was launched or accessed.
- **Regression test limitation:** current tests do not instantiate the WPF preview window or a Windows print queue. The two click paths are visibly separate in the shared window code-behind, but the Microsoft PDF driver's Save Output As interaction requires manual verification on Windows.
- **Manual verification required:** reproduce by exporting Individual Patient Record, then a different report, then several reports consecutively and after closing/reopening preview windows. Confirm Save as PDF goes directly to the Microsoft Print to PDF Save Output As dialog each time, Print opens printer selection, and Clinic Activity retains its queue behavior. Inspect the resulting files and verify report page size/orientation and pagination.

## Goldi Stage 3.3.4 - Report Selection Screen Refinement

### Audit and implementation

- Audited the filter/configuration screens for Appointment, Clinic Activity, Laboratory Results, Patient Master List, Pregnancy Summary, Prenatal Care, and Individual Patient Record patient selection. Several filter headers, labels, and cards referenced fixed `ReportPaper*` colors, which kept those application controls paper-white in Dark mode.
- Updated the filter and patient-selection regions to use the active theme palette (`ContentBackground`, `SurfaceBackground`, `PrimaryText`, `SecondaryText`, and `Border`). Generated-result preview panels below each `Report Preview` boundary retain fixed paper resources, consistent with the report Light-mode policy.
- Reused shared `GoldiPageTitleStyle`, `GoldiCardStyle`, `GoldiPrimaryButtonStyle`, and `GoldiSecondaryButtonStyle` in the selection/configuration regions. Added `GoldiFormLabelStyle` to `Themes/ControlStyles.xaml` and applied it to filter labels across the report forms.
- Appointment, Clinic Activity, Laboratory Results, Patient Master List, Pregnancy Summary, and Prenatal Care retain their distinct existing filters and defaults. Individual Patient Record retains patient search, single-row selection, paging/status display, and its existing Generate Report command. Prenatal Visit remains generated automatically for the selected visit; no new filter form or generation behavior was introduced.
- No report queries, data sources, calculations, filters, field ordering, navigation handlers, view-model commands, report document composition, PDF export, or database code changed. Report result and document-content layouts remain report-specific.

### Files changed

- `MaternityManagementSystem/Themes/ControlStyles.xaml`
- `MaternityManagementSystem/Views/Reports/AppointmentReportView.xaml`
- `MaternityManagementSystem/Views/Reports/ClinicActivityReportView.xaml`
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordSelectionView.xaml`
- `MaternityManagementSystem/Views/Reports/LaboratoryResultsReportView.xaml`
- `MaternityManagementSystem/Views/PatientMasterListReportView.xaml`
- `MaternityManagementSystem/Views/Reports/PregnancySummaryReportView.xaml`
- `MaternityManagementSystem/Views/Reports/PrenatalCareReportView.xaml`
- `DEVELOPMENT_PROGRESS.md`

### Verification

- **Solution build:** succeeded with 0 warnings and 0 errors. WPF compiled all changed report XAML and shared style resources.
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (`ThemeServiceTests`, `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`).
- **Resource check:** changed selection views reference shared styles present in `ControlStyles.xaml`, which is merged by `App.xaml`; their filter regions use theme-aware palette keys. Fixed `ReportPaper*` keys remain in generated-result previews.
- **Diff check:** `git diff --check` passed. Git emitted only existing line-ending normalization notices.
- Goldi was not launched because startup may apply EF migrations. No database or schema changes were made.

### Manual verification still required

- Inspect each filter/selection screen in Light and Dark mode; verify contrast, focus/disabled button states, date pickers, and table selection colors.
- Confirm each report's filters/default values and Generate Report action behave as before, including Individual Patient Record paging/selection and automatic Prenatal Visit generation.
- Check that the embedded generated-result panels remain paper-light while surrounding configuration controls follow the application theme.

### Boundary

Stage 3.3.4 is complete. Stage 3.3.5 has not started.
## Reporting Design Direction Change - Theme-Aware Report UI

The approved reporting direction now uses Goldi's active Light, Dark, or System theme throughout report selection and in-app result views. This supersedes earlier requirements that report UI previews remain fixed Light Mode. PDF and physical print documents retain their printer-friendly page composition.

### Implemented

- Replaced `ReportPaper*` references throughout all eight report workflows' selection, result, table, and chart views with Goldi's existing dynamic palette resources. These resolve through the currently active Light/Dark dictionaries and follow System mode through the existing `ThemeService` dictionary switch.
- Reused existing `GoldiCardStyle`, title, form-label, button, and DataGrid styles. Individual Patient Record and Prenatal Visit result tables now use the Goldi DataGrid palette. Existing Clinic Activity chart colors continue using `AccentColorCatalog`; its view model applies the effective theme when the theme service raises `ThemeChanged`.
- Updated the shared `ReportPreviewWindow` chrome, actions, and viewer background/foreground to use Goldi's dynamic theme resources and existing Goldi button styles. Its displayed `FixedDocument` pages remain printer-oriented to match the PDF/physical print document; report content, pagination, orientation, PDF export, and physical printing were not changed.
- Removed the unused fixed-paper `ReportDesign.xaml` XAML dictionary and the obsolete `ReportPaper*` brush entries from both theme dictionaries. The print-oriented C# `ReportPrintComponents` remain in place and continue to own fixed document colors and geometry.
- No report queries, calculations, filters, bindings, view-model commands, selection/paging behavior, navigation handlers, PDF workflow, or print document builders were changed.

### Files changed

- `MaternityManagementSystem/Themes/LightTheme.xaml`
- `MaternityManagementSystem/Themes/DarkTheme.xaml`
- `MaternityManagementSystem/Themes/ReportDesign.xaml` (removed after confirming no remaining consumers)
- `MaternityManagementSystem/Views/Reports/ReportPreviewWindow.xaml`
- `MaternityManagementSystem/Views/Reports/AppointmentReportView.xaml`
- `MaternityManagementSystem/Views/Reports/ClinicActivityReportView.xaml`
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordReportView.xaml`
- `MaternityManagementSystem/Views/Reports/IndividualPatientRecordSelectionView.xaml`
- `MaternityManagementSystem/Views/Reports/LaboratoryResultsReportView.xaml`
- `MaternityManagementSystem/Views/PatientMasterListReportView.xaml`
- `MaternityManagementSystem/Views/Reports/PregnancySummaryReportView.xaml`
- `MaternityManagementSystem/Views/Reports/PrenatalCareReportView.xaml`
- `MaternityManagementSystem/Views/Reports/PrenatalVisitReportView.xaml`
- `DEVELOPMENT_PROGRESS.md`

### Verification

- **WPF solution build:** succeeded with 0 warnings and 0 errors. The changed report views and preview XAML compiled.
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (`ThemeServiceTests`, `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`).
- **XAML/resource scan:** all 10 affected report/preview XAML files parsed; all 13 referenced dynamic resource keys were found in the application theme/style dictionaries. No `ReportPaper*` or `ReportDesign.xaml` references remain.
- **Diff check:** `git diff --check` passed. Git emitted only existing line-ending normalization notices.
- Goldi was not launched; no database/migrations, SMS, or credentials were accessed.

### Manual verification still required

- Open all eight report workflows under Light and Dark preferences; switch between preferences while views are open and verify the System preference follows Windows through the existing theme service.
- Check selection tables, generated-result tables, status colors, Clinic Activity chart labels/grid, date-picker popup, button focus/disabled states, and preview-window chrome for contrast.
- Confirm the FixedDocument page remains readable and paper-oriented inside the themed preview window, and confirm PDF/physical print output remains unchanged.
- Exercise each report's existing filters and generation action, Individual Patient Record paging/selection, and Prenatal Visit automatic generation on a controlled non-production database.

### Boundary

This reporting design-direction update is complete. Stage 3.3.5 has not started.
## Stage 3.3.4 - Final Reporting UI Refinement

The approved direction distinguishes theme-aware application UI and preview surroundings from the actual report page. Selection screens, result tables/charts, and preview window controls follow the active Goldi Light/Dark/System theme. A generated report page remains white with dark document colors in both application themes so the preview page continues to match PDF and physical printing. No separate paper palette or dictionary is used.

### Implemented

- Added a 10-pixel horizontal gap between Save as PDF and Print in `ReportPreviewWindow.xaml`. Existing button styles, event handlers, alignment, export behavior, and print behavior remain unchanged.
- Expanded the shared DatePicker style in `ControlStyles.xaml`: the editable date text and popup calendar use existing Goldi palette resources. Calendar day cells, month/year navigation controls, and surrounding surfaces receive theme-aware foreground/background/border colors, with selected, today, hover, focused, inactive, and disabled states styled for contrast. The shared style applies to the six report workflows that currently have date-range pickers: Appointment, Clinic Activity, Laboratory Results, Patient Master List, Pregnancy Summary, and Prenatal Care. No date bindings, filter logic, or selection behavior changed.
- Preserved theme-aware Goldi selection/result UI for all eight reports. Individual Patient Record selection remains its existing patient workflow; Prenatal Visit retains its existing automatic generation workflow. Clinic Activity chart palette behavior remains tied to the existing theme-aware accent catalog.
- The preview window surroundings remain theme-aware while FixedDocument pages retain the existing white, printer-friendly composition shared with PDF/physical output. No report composers, page geometry, orientation, pagination, export service, queries, calculations, or report content were changed.

### Files changed for final refinements

- `MaternityManagementSystem/Themes/ControlStyles.xaml`
- `MaternityManagementSystem/Views/Reports/ReportPreviewWindow.xaml`
- `DEVELOPMENT_PROGRESS.md`

The earlier reporting design-direction changes and their affected report views/theme dictionaries are documented in the preceding section.

### Verification

- **WPF solution build:** succeeded with 0 warnings and 0 errors.
- **Focused report/theme tests:** 26 passed, 0 failed, 0 skipped (`ThemeServiceTests`, `ClinicActivityLaboratoryTests`, `LaboratoryResultsReportTests`, and `PrenatalVisitReportLaboratoryTests`).
- **XAML/resource checks:** WPF build compiled the shared DatePicker/calendar styles and preview window; final parsing/resource scan and `git diff --check` are recorded below after this implementation.
- Goldi was not launched because startup may apply EF migrations. No database/schema changes, SMS, or credential access were performed.

### Manual verification still required

- Open the preview at supported window sizes and confirm the actions have clear separation and remain aligned.
- Check report date inputs and popups in Light and Dark modes, including selected date, today, hover, keyboard focus, inactive/disabled dates, month/year labels, and navigation buttons.
- Verify the preview surroundings change with Light/Dark/System while the actual page stays white and readable; then confirm PDF and physical print output remain unchanged.
- Exercise all eight workflows and their existing filters/generation actions; manual visual verification has not been performed in this checkpoint.

### Boundary

Stage 3.3.4 final implementation refinements are complete and ready for independent audit. Stage 3.3.5 has not started.
### Final verification addendum

- **XAML parsing:** all 51 project XAML files parsed successfully as XML.
- **Report resource scan:** all DynamicResource references in the nine report selection/result views and shared preview window resolved against the theme/style dictionaries; the palette/style scan covered 93 defined keys.
- **Obsolete resource scan:** no `ReportPaper` or `ReportDesign.xaml` references remain in the application.
- **Diff check:** `git diff --check` passed. Git emitted line-ending normalization notices only.
## Stage 3.3.5.1 - Reporting Pagination and Reliability Audit (Audit Only)

**Assessment: PASS WITH CONCERNS.** Source review and automated checks found no broad data/query regression, but identified concrete overflow and context risks that should be addressed before pagination is considered reliable for unrestricted record sizes. This entry records findings and recommendations only; no application code or XAML was changed and no pagination implementation is marked complete.

### Findings by report

- **Appointment Report:** Letter landscape (1056 x 816 at WPF 96-DPI units), shared 40-unit margin/content/footer geometry. Summary and appointment table rows move to new pages; appointment continuation pages repeat the report header, continuation section title and table headings. Footer page/total count is added after page count is final. Zero appointments has an explicit message. Appointment rows are fixed at 42 units and summary rows at 30; wrapping is constrained by fixed cells with character ellipsis, so long patient names, purpose, search text, or status can be abbreviated/clipped. Section headings and the following table header are space-checked separately and can be stranded across a page break.
- **Clinic Activity Report:** Letter landscape with 45-unit side/bottom margins. Page count is calculated from five monthly rows on page one and 19 on subsequent pages; the table heading and page/total numbering repeat. Empty monthly activity has an explicit message. The fixed summary/cards and first-page table positions fit the intended row capacities by inspection; monthly rows are fixed-height and very long labels are not measured. Page numbering is printed in both the upper header and footer. No data-volume scenario was generated during this audit.
- **Individual Patient Record Report:** Letter landscape, shared page geometry, per-row page breaks, repeated column headings, and final page/total footer. Empty list sections show a generic no-records row. Table rows are fixed at 38 units; prenatal notes and long patient fields can wrap beyond that height and are ellipsized. Page breaks protect rows, but do not size a row from its content. A section heading can be left at the bottom of one page while its table begins on the next.
- **Laboratory Results Report:** Letter landscape with repeated headings and final page/total footers. Empty result sets have an explicit report-level message. Result rows use an estimated height based on average character width and line count; this is more resilient than fixed-height rows but is an approximation. A single very long note/result can still exceed a fresh page's usable height, and the row is not split. Long text or font measurement differences may therefore clip. Summary rows remain fixed-height.
- **Patient Master List Report:** Letter landscape, explicit 12-row first-page and 15-row continuation capacities, repeated report heading/table heading and page/total footer. The page-count calculation and decrementing remaining-row count account for empty, one-row, and multi-page cases; empty data has an explicit message. Fixed 42-unit rows can ellipsize long names, addresses, contact fields, and other values. Page capacities assume those row heights.
- **Pregnancy Summary Report:** Letter landscape, shared geometry, fixed 76-unit pregnancy rows, continued section/table headings, and final page/total footers. Empty pregnancies have an explicit message. Clinical Details combines gestational age, infant count, complications, and notes in a fixed-height row; lengthy notes or complications may be clipped. Rows move whole to the next page and cannot split. Heading and table space checks are separate, so an orphan section title is possible.
- **Prenatal Care Report:** Letter landscape, shared geometry and final page/total footer. Vital-sign rows paginate and repeat their column headings. Empty vital-sign lists show a message; with no prenatal visits the document contains the summary and end marker but no explicit no-visits message. Visit clinical notes are emitted in a fixed-height text block and can be ellipsized. If a visit's vital-sign table continues on a new page, the continuation repeats the table headings but not the visit date, patient, or pregnancy context; detached readings can be ambiguous. The visit title is placed before the separate space check, so it can be orphaned at a page bottom.
- **Prenatal Visit Report:** Letter portrait (816 x 1056), 45-unit side margins, and one `FixedPage` added to the document. There is no page-break or continuation logic and no page/total numbering. Vital-sign rows (32-unit header plus 34-unit rows) and laboratory rows (32-unit header plus 44-unit rows) are appended without checking the available body height. Long lists can extend beneath the fixed footer or beyond the page; the end marker is clamped to a fixed position and can overlap table content. Clinical notes use a 28-unit field and can be truncated. Empty vital-sign and laboratory sections do show messages. This is the highest-priority pagination risk.

### Shared architecture and export

`ReportPrintComponents.cs` shares landscape page dimensions/margins, white page background, header, section heading, text/table-cell presentation, and landscape footer. It does not own a paginator, dynamic row measurement, row splitting, or report content. Each composer retains its own content and page-break decisions; Prenatal Visit and Clinic Activity retain their distinct page setup/composition. The preview and print actions use the same generated `FixedDocument`; PDF export sends that document's paginator to the PDF queue. Therefore page omissions/clipping in composition affect preview, PDF, and physical output alike. Clinic Activity retains its queue-search and page-ticket behavior. No printer, PDF queue, or physical output was exercised.

### Empty, large-data, and text limits

Zero-result messages are present in Appointment, Clinic Activity monthly activity, Individual Patient Record list sections, Laboratory Results, Patient Master List, Pregnancy Summary, and Prenatal Visit's vital/laboratory sections. Prenatal Care still renders a summary and end marker for an empty visit list, without a dedicated empty-state message. One-record and large-record outputs were not executed. Across fixed-cell composers, `TextWrapping` plus fixed cell heights and `TextTrimming.CharacterEllipsis` make long text incomplete in the document; wrapping alone does not guarantee the full value is visible. There is no row splitting.

### Recommended incremental implementation order

1. **Prenatal Visit pagination first:** preserve the existing portrait page size and report fields; introduce report-local multi-page composition with a bounded content area, row continuation, repeated report/header context, and page/total footer. Keep each visit's notes and observations attached to that visit; split tables only between complete records. Define behavior for a single unusually long note/row so it cannot loop or overflow. The same `FixedDocument` must feed preview, PDF, and print.
2. **Prenatal Care continuation context:** include the visit date/patient/pregnancy context on every page that continues that visit's vitals; reserve space for a section title plus table heading/first row together; size or explicitly constrain long clinical notes.
3. **Long-text row handling in remaining fixed-height composers:** prioritize Individual Patient Record, Pregnancy Summary, Appointment, and Patient Master List; retain Laboratory Results' dynamic sizing but bound it and verify actual measured text. Keep report-specific schemas, ordering, and calculations unchanged.
4. **Validate Clinic Activity and shared boundaries:** use synthetic large monthly series and verify the current 5/19 capacity assumptions, page counts, repeated headers, footer clearance, and page numbering. Add shared helper behavior only if multiple composers demonstrably need the same safe operation; otherwise keep pagination report-specific.

Expected implementation files are the affected report composers (`PrenatalVisitReportView.xaml.cs`, `PrenatalCareReportView.xaml.cs`, then only the additional composers whose synthetic cases demonstrate clipping), with `ReportPrintComponents.cs` changed only for a proven common primitive. Add focused pagination/composition tests in `MaternityManagementSystem.Tests` if page composition can be exercised without launching the application or accessing a clinic database. Update `DEVELOPMENT_PROGRESS.md` with implementation results after approval. Avoid broad report-framework consolidation.

### Regression risks and required verification for implementation

Preserve source record order, all fields and optional-value formatting, patient/visit association, existing filters/calculations, per-report page size/orientation, PDF ticket behavior, print job name, Clinic Activity queue behavior, and the single shared document path. Test synthetic empty, one-record, page-boundary, multi-page, long-name, long-note, and oversized-row cases. Assert no records are skipped/duplicated, continuation pages retain context, footers do not overlap content, and final page counts are correct. Inspect preview and generated PDF pages; physical print verification is still required for representative page sizes and printer margins. Tests in this audit did not generate real reports or large-data documents.

### Verification and boundary

- Solution build succeeded with 0 warnings and 0 errors.
- Focused report/theme tests: 26 passed, 0 failed, 0 skipped. Existing tests cover report data/service scenarios but do not exercise FixedDocument pagination or long-record rendering.
- `git diff --check` passed with line-ending normalization notices only.
- The audit did not launch Goldi, access the database, run migrations, or create patient records. No application code or XAML was modified. Stage 3.3.5.1 implementation has not started; this audit entry is not an implementation completion claim.
## Stage 3.3.5.2 - Prenatal Visit Report Multi-page Pagination

Implemented report-local multi-page composition for the Prenatal Visit Report. This entry covers only that report and its focused automated tests; the other seven report composers and the remaining Stage 3.3.5 audit items are unchanged.

### Implementation

- Added `PrenatalVisitReportDocumentComposer.cs` and routed the existing Prenatal Visit document-generation entry point through it. The report remains portrait at 816 x 1056 WPF units and continues to produce one `FixedDocument` consumed by preview, PDF export, and physical printing.
- Reserved a bounded content area above a consistent footer. Every generated page repeats the report title, patient name/number, visit date, and generated date; continuation pages are marked, and each footer receives the final page number and total page count after composition completes.
- Preserved existing patient, pregnancy, visit, vital-sign, and laboratory sections, labels, order, values, formatting helpers, empty-state messages, and column widths. Tables repeat their section and column headings after page breaks. Normal rows move as complete rows to a continuation page.
- Measured wrapped text and table cell heights before placement. Clinical notes and field values are split into labeled continuation chunks. A row too tall for a page is displayed as identified record segments across pages; its text columns are split at measured boundaries and continued with repeated table headings. No text trimming/ellipsis is used in the new document composition.
- The end marker is placed after the final report content, with space reserved before the footer. Shared report components and all other report composers were left unchanged.

### Automated tests

Added `PrenatalVisitPaginationTests.cs` using synthetic in-memory report models (no database access). It covers a normal one-page visit, empty optional sections, long notes, a long patient name, 70 vital-sign and 70 laboratory rows, multi-page numbering/total count, footer clearance, and one oversized laboratory row with preserved text and record identification.

- **WPF solution build:** passed; 0 warnings and 0 errors.
- **Focused pagination/report/theme tests:** 32 passed, 0 failed, 0 skipped. Included `PrenatalVisitPaginationTests`, `PrenatalVisitReportLaboratoryTests`, `LaboratoryResultsReportTests`, `ClinicActivityLaboratoryTests`, and `ThemeServiceTests`.
- **`git diff --check`:** passed; Git reported line-ending normalization notices for existing working-tree files only.
- No application launch, database operation, migration, SMS action, or credential access was performed.

### Remaining concerns and manual verification

- Automated composition tests inspect the generated FixedPage elements, text coverage, page totals, and reserved footer bounds. They do not verify PDF rendering differences, physical printer drivers, or actual printed output.
- Manually preview a synthetic long visit with several pages, a very long clinical note, many vital-sign/laboratory rows, and one unusually long laboratory record. Confirm legibility, repeated context and headings, and end-marker/footer placement; then check PDF export and physical print using the same document.
- The broader pagination risks documented in Stage 3.3.5.1 remain outstanding for the other reports, including Prenatal Care continuation context and fixed-height rows in several composers. No such work is included here.

### Boundary

Stage 3.3.5.2 implementation is ready for user review. Stage 3.3.5 is not complete; do not proceed to another reporting task until this checkpoint is reviewed and approved.
## Stage 3.3.5.3 - Prenatal Care Report Pagination Audit (Audit Only)

### Current behavior and findings

- The report catalog creates `PrenatalCareReportViewModel`; Generate calls `PrenatalCareReportService` -> `PatientService.GetPrenatalCareReportAsync` -> `PatientRepository.GetPrenatalCareReportAsync`. Visits are ordered by visit date then ID; archived vital signs are excluded by the query. The FixedDocument composer orders each visit's vital signs by recorded UTC time. The interactive XAML preview is a separate scrollable view from the printable document.
- Print Preview composes one landscape Letter `FixedDocument`. The shared `ReportPreviewWindow` displays that document, sends that same document paginator to the selected physical printer, and sends it to Microsoft Print to PDF. PDF configures Letter landscape; physical printing uses the selected printer's settings. There is no separate content-generation path among those outputs, though rendering/margins may differ by printer driver. The clinic name and generated timestamp repeat in every page header; page numbers and total count are added after all pages are composed.
- **Continuation context - high risk:** When a vital-sign table crosses a page boundary, the next page has the generic report header and repeated vital-sign column headings only. It does not repeat visit date, patient identity, pregnancy status, or a visit continuation label. The preceding page's visit title and context can therefore be detached from later readings. `VITAL SIGNS` is not repeated alongside the column headings. At the start of a visit, the visit heading is added before a separate `EnsureSpace(90)`; a page break can leave that title at the bottom of the prior page, with patient/visit content on the next page. Context lines can also split individually because each `AddText` ensures its own space.
- **Long notes and cells - high risk:** The printable clinical note uses a fixed 28-unit text block; `ReportPrintComponents.AddText` sets `TextTrimming.CharacterEllipsis` and does not measure or grow the block. Table cells wrap but have fixed row heights (34 units for readings) and also use character ellipsis. Long values may be clipped or ellipsized. There is no note/table-row continuation logic, so long notes cannot safely flow onto another page with retained visit identity. In the interactive visit grid, clinical notes are no-wrap and ellipsized, with the full value available by tooltip; vital-sign detail grids have bounded heights and scroll independently. Prenatal Visit's new composer measures wrapped text and splits oversized records into labeled segments, but it is a report-specific portrait composer and must not be assumed reusable as a whole; measured text placement/continuation helpers may be evaluated as primitives after confirming landscape needs.
- **Empty state - medium risk:** The interactive view displays �No prenatal care records found for the selected filters.� and disables Print Preview only before a report has been generated; after an empty result, preview remains enabled. The printable composer still emits a report summary and end marker, with valid repeated headers/footer/page count, but no explicit no-visits message. With the initialized empty visit list, composition has a valid single page and no obvious empty-list exception path. No generated empty report was executed in this audit; export/print success is inferred from the shared code path, not verified.
- **Other reliability:** Summary/end-marker and section/table placement use fixed measurements. `AddSectionTitle` ensures space for the title alone, so it can be stranded before its associated content. A repeated table header can be stranded: `AddTableHeader` reserves 40 units, while a later row check may move the first row to a new page. The end marker is placed with normal space checking and the shared footer is reserved at the bottom; no obvious footer overlap was found by source inspection, but no rendered page was measured. Normal 34-unit rows fit a fresh page, and rows are not duplicated or skipped by the loop; their content can still clip. Source ordering is explicit, but equal recorded timestamps have no secondary order. Page numbers use final composed page count. The screen preview and print document differ by design: the screen has cards, bounded nested grids, and its own empty state; printed output has hand-composed summary/tables.

### Severity and recommended minimal implementation sequence

1. Make each visit a coherent printable unit: reserve visit heading plus patient/pregnancy context together; repeat visit date, patient number/name, and pregnancy context plus a �continued� indication on pages that continue its readings; repeat the `VITAL SIGNS` label and table headings on continuation pages. Preserve the current query/order and fields.
2. Replace fixed-height/ellipsis behavior for clinical notes with measured, wrapping landscape content that can continue safely across pages. Add dynamic row sizing or identified row segmentation only for fields whose realistic content can exceed a page; preserve all source values. Define a documented oversized-content policy and test page-boundary behavior.
3. Add a printable no-visits message while retaining the summary and normal header/footer. Cover empty, one-page, boundary, and multi-page synthetic reports with composer tests that inspect text coverage, context, headings, page totals, and footer bounds.
4. Review section-title/table-header orphaning and equal-time row ordering while composing the tests; change only demonstrated failures. Then manually inspect preview and exported PDF, and verify representative physical printer output before calling the stage complete.

Likely implementation files: `Views/Reports/PrenatalCareReportView.xaml.cs` (or a focused report-local composer extracted from it), `Views/Reports/ReportPrintComponents.cs` only if measured text primitives are demonstrably shared, `Views/Reports/PrenatalCareReportView.xaml` only if interactive note presentation needs an approved adjustment, and new focused tests under `MaternityManagementSystem.Tests`. Data retrieval files are not currently implicated.

### Verification and boundary

- Solution build: passed, 0 warnings and 0 errors (`dotnet build ...slnx --no-restore`).
- Focused report/theme tests: 30 passed, 0 failed, 0 skipped (`PrenatalVisitPaginationTests`, `PrenatalVisitReportLaboratoryTests`, `LaboratoryResultsReportTests`, `ThemeServiceTests`). No existing Prenatal Care composer pagination tests were found.
- `git diff --check`: passed; Git emitted line-ending normalization notices for existing working-tree files.
- No application launch, preview, PDF export, physical print, database access, migration, credential access, or SMS operation was performed. Only this progress log was changed by this audit. Stage 3.3.5 remains incomplete; this is not implementation approval or a completion claim.

## Stage 3.3.5.3 - Prenatal Care Report Pagination and Reliability

### Implementation

- Extracted the landscape FixedDocument composition into `PrenatalCareReportDocumentComposer.cs`. `PrenatalCareReportView.CreatePrintDocument` delegates to it; Print Preview continues to pass that single document to the existing shared preview, PDF, and physical print workflow. Page dimensions, orientation, margins, header/footer presentation, report title, summary, visit order, vital-sign fields, and existing table columns are retained.
- Section headings reserve space for their required following content. Normal vital-sign rows stay together; a table page break adds the visit/section continuation title and repeats the column headings. Continuation pages repeat patient name/number, visit date, and pregnancy status so each continued reading remains associated with its visit. Vital-sign ordering remains by recorded time, preserving source order for equal timestamps.
- Clinical notes are measured using wrapped WPF text and split into labeled page chunks without trimming. Each page created while a visit is active repeats its identity/date/pregnancy context. Table rows are measured to their wrapped cell content and rendered without character ellipsis. Footer space remains reserved at the shared landscape content boundary; final page number and total count are added after composition.
- Empty visit lists now produce a readable printable no-visits message after the report summary. The generated document still includes its normal report header, footer, end marker, and valid one-page numbering. Screen-level empty-state behavior was not changed.
- Added synthetic STA composer tests for empty output, normal one-page output, multiple visits and order, multi-page vital tables with repeated context/headings and unique ordered records, long notes, an unusually long note, final page numbering, and content/footer bounds.

### Verification

- Full solution build: passed, 0 warnings and 0 errors (`dotnet build ...slnx --no-restore`).
- Focused Prenatal Care composer tests: 7 passed, 0 failed, 0 skipped.
- Related report/theme regression tests: 39 passed, 0 failed, 0 skipped across Prenatal Care pagination, Prenatal Visit pagination and laboratory report tests, Laboratory Results, Clinic Activity laboratory behavior, and ThemeService.
- `git diff --check`: passed; Git emitted only line-ending normalization notices for existing working-tree files.
- No application launch, database access or migration, SMS, credential access, PDF export, or physical print was performed. Tests use in-memory models and inspect composed FixedPage structure; they do not render through a printer driver.

### Remaining risks and manual verification

- Inspect the generated report in the existing preview and exported PDF for text legibility, wrapping, row alignment, and page transitions. Verify a representative landscape physical print and printer margins. The implementation tests assert composed element bounds and content coverage, but cannot establish driver-specific rendering.
- Long clinical notes intentionally continue with repeated context and a `Clinical Notes (continued)` label. Extremely long patient identity fields are measured in the repeated context block, but should be visually checked against the clinic's actual field-length limits.
- Other report composers retain their previously documented pagination risks. Stage 3.3.5 is not complete.

### Boundary

Changed for this implementation: `PrenatalCareReportView.xaml.cs`, new `PrenatalCareReportDocumentComposer.cs`, new `PrenatalCareReportPaginationTests.cs`, and this progress log. No other report composer, report query, model, global theme, preview/PDF/print service, or database was changed.

## Stage 3.3.5.4 - Five-Report Pagination Reliability Audit (Audit Only)

**Assessment: PASS WITH CONCERNS.** The five reports retain their current report-specific data flow and page builders. Source inspection found repeated fixed-height and ellipsis risks in all five, plus an unbounded oversized-row overflow risk in Laboratory Results. This entry records the audit only; no report implementation is marked complete and no code or tests were changed.

### Common generation and output path

- `ReportsView.xaml.cs` constructs the report services/ViewModels for Patient Master List, Pregnancy Summary, Appointment, and Laboratory Results. Individual Patient Record is entered from the patient-selection workflow (`DashboardWindow.ShowIndividualPatientRecordSelection` -> `IndividualPatientRecordSelectionViewModel.Generate...` -> `IndividualPatientRecordReportService`).
- The report ViewModels call their report services, which call the underlying Patient, Pregnancy, Appointment, or Laboratory Result service/repository methods. Data retrieval returns ordered lists and report models calculate summary values from those lists. Individual Patient Record additionally calculates obstetric history in `IndividualPatientRecordReportService`.
- Each report's code-behind `CreatePrintDocument` creates a landscape `FixedDocument`. All five use the same `ReportPreviewWindow`; its DocumentViewer, selected physical print queue, and Microsoft Print to PDF consume that same document paginator. PDF receives a Letter landscape ticket. Printer-driver rendering and margins can differ; no rendered output was produced in this audit.
- Four composers use shared paper primitives in `ReportPrintComponents.cs` (landscape page, report header, section heading, footer, and fixed table-cell/text placement). Patient Master List keeps equivalent local page/cell/text/footer helpers and a fixed-capacity page loop. The shared table-cell helper wraps but uses `TextTrimming.CharacterEllipsis`; its text helper has a fixed caller-supplied height and also uses ellipsis. These helpers do not measure wrapped content.

### Individual Patient Record Report - HIGH risk

- **Data path/order:** `IndividualPatientRecordSelectionViewModel.Generate...` -> `IndividualPatientRecordReportService.GenerateIndividualPatientRecordAsync` -> `PatientService.GetIndividualPatientRecordReportAsync` -> `PatientRepository.GetIndividualPatientRecordReportAsync`. The repository loads one patient, ordered pregnancies, ordered visits, ordered non-archived vital signs, and ordered non-archived laboratory results. `ObstetricHistoryService.Calculate` supplies the G/T/P/A/L summary.
- **Affected layout:** `Views/Reports/IndividualPatientRecordReportView.xaml.cs`: `CreatePrintDocument` (119) composes sections; `ReportPageComposer.AddPatientInformation` (331) writes personal/contact fields; `AddFieldPair` (301) uses fixed 14-unit label and 20-unit value blocks; the five history methods (pregnancies, visits, vitals, labs) build variable text rows; `AddTable` (506) gives all data rows a fixed 38 units and `AddTableRow` places them. Notes, result, unit, reference range, patient name/address/email, and other values go through `ReportPrintComponents.AddTableCell`, which wraps but ellipsizes. Patient header metadata and field pairs use `ReportPrintComponents.AddText`, which has fixed height and ellipsizes. No actual wrapped-text measurement or row-height calculation occurs.
- Normal rows move whole to the next page and the table column headings repeat. There is no oversized-row splitting. Continuation pages repeat clinic/report title and patient name in the generic header, but omit patient number and a continued-section title; table headings identify columns but not the originating section. Section titles call `EnsureSpace(42)` before the table header separately calls `EnsureSpace(40)`, so a title can be left behind when the table header moves to another page. The patient-information section writes its fixed field grid without per-row page checks; it fits the normal first page by its current fixed layout, but long values are still clipped.
- Empty pregnancy/visit/vital/laboratory lists each get a `No records available.` table row. Patient identity and the obstetric summary remain, with the common final page/total footer and end marker. No obvious empty-list exception path was found.
- Loop-based row placement preserves input order and does not itself skip or duplicate records. Fixed rows can lose meaningful content. Footer space is consistently represented by the shared `ContentBottom`; no source-level footer overlap was found for normal 38-unit rows.

### Pregnancy Summary Report - HIGH risk

- **Data path/calculations:** `PregnancySummaryReportViewModel.Generate...` -> `PregnancySummaryReportService.GeneratePregnancySummaryReportAsync` -> `PregnancyService.GetForReportAsync` -> `PregnancyRepository.GetForReportAsync`. The query includes Patient, filters by LMP/search/status, and orders by descending LMP then patient last name. Model summary values are pregnancy count and distinct patient count.
- **Affected layout:** `Views/Reports/PregnancySummaryReportView.xaml.cs`: `CreatePrintDocument` (104), `ReportPageComposer.AddReportSummary` (302), and `AddPregnancies` (344). Summary filter/metric rows use fixed 30-unit cells. Pregnancy rows use `TableRowHeight = 76` (217). `AddPregnancies` places patient number/name/status/dates plus a multiline `Clinical Details` value containing gestational age, infant counts, complications, and pregnancy notes (395-424). `AddTableRow` (529) always places that row at 76 units through shared `ReportPrintComponents.AddTableCell`; wrapping is constrained and ellipsized, without measurement.
- Rows move whole to a fresh page, with a continued pregnancy section heading and repeated table headings. The patient number/name remain in each row, so the row carries patient identity, but generic continuation headers repeat only clinic/report/generated metadata. A row too tall for 76 units is clipped and cannot continue. `AddSectionTitle` checks only 42 units, separately from the 36-unit table-header check; an initial section heading can be stranded. Continuation heading/header are placed on a fresh page and normal 76-unit rows fit.
- Empty data prints `NO PREGNANCY RECORDS FOUND`, with summary, report header, footer and page count. `AddText` ensures room for the 35-unit message, though its fixed-height ellipsis applies. No empty-list failure was apparent.
- The foreach loop preserves list order and does not split or duplicate a record. Fixed clinical details can omit notes/complications from the printed page.

### Appointment Report - HIGH risk

- **Data path/calculations:** `AppointmentReportViewModel.Generate...` -> `AppointmentReportService.GenerateAppointmentReportAsync` -> `AppointmentService.GetForReportAsync` -> `AppointmentRepository.GetForReportAsync`. The repository includes Patient/Pregnancy, filters non-archived rows by date/search/status, and orders by date, start time, then patient last name. Model summary values are appointment count and distinct patient count.
- **Affected layout:** `Views/Reports/AppointmentReportView.xaml.cs`: `CreatePrintDocument` (104), `ReportPageComposer.AddReportSummary` (274), `AddAppointments` (316), `TableRowHeight = 42` (195), and `AddTableRow` (475). Variable patient name and appointment purpose, along with status and identifiers, are laid into fixed 42-unit cells by `ReportPrintComponents.AddTableCell`; cells wrap but ellipsize. Summary filters use fixed 30-unit rows. There is no measured row sizing.
- Normal appointment rows move intact to a new page. Continuation pages add `APPOINTMENT RECORDS - CONTINUED` and repeat column headings. Each appointment row itself contains the patient's number/name and purpose, so row context is present. `AddSectionTitle` (267) checks only 42 units and the table header separately checks 36, leaving an orphan-heading possibility if page position changes. The current fixed summary normally keeps the first section near the top. Oversized rows cannot split and clip within 42 units.
- Empty data prints `NO APPOINTMENTS FOUND`, with summary, report header, footer/page totals, and end marker. `AddText` has fixed-height ellipsis; no empty-list exception was apparent.
- The foreach loop preserves repository order and does not skip/duplicate rows. Patient identity and purpose can be truncated, so this is a report-data risk even though the entire appointment row stays together.

### Patient Master List Report - HIGH risk

- **Data path/calculations:** Reports view -> `PatientMasterListViewModel.Generate...` -> `PatientReportService.GeneratePatientMasterListAsync` -> `PatientService.GetPatientMasterListAsync` -> `PatientRepository.GetPatientMasterListAsync`. The service converts inclusive local registration dates to UTC bounds; the repository applies date/sex/search filters and orders by last name, first name, then ID. Total is the returned patient count.
- **Affected layout:** `Views/PatientMasterListReportView.xaml.cs`: `CreatePrintDocument` (145) calculates pages with a fixed 12-row first-page capacity and 15 rows thereafter (158-168), places 42-unit rows (197), and tracks a single `patientIndex`/`remaining` counter (163-218). `AddPatientRow` (436) contains patient number, full name, birth date, sex, civil status, contact, and address. `AddCell` (490) wraps but uses `CharacterEllipsis`; `AddText` (533) also uses fixed heights and ellipsis, including first-page filter metadata.
- Capacity arithmetic is internally consistent for current geometry: page one ends its 12th row at y=758; continuation pages end their 15th at y=769; the local footer rule starts at y=781. This leaves narrow but positive clearance. Rows do not grow for wrapped values, so long names, contact details, and addresses are cut off rather than moving to another page. Continuation pages repeat clinic/report title and table headings but omit filters and have no explicit continued label.
- Empty data prints `No matching patient records found.` on the single generated page with header/table headings/footer. Page count is one for empty data. The page formula and decrementing loop match the fixed capacities; no skip/duplicate issue was identified by source inspection.

### Laboratory Results Report - HIGH risk

- **Data path/calculations:** `LaboratoryResultsReportViewModel.Generate...` -> `LaboratoryResultsReportService.GenerateLaboratoryResultsReportAsync` -> `LaboratoryResultService.GetForReportAsync` -> `LaboratoryResultRepository.GetForReportAsync`. The repository includes Patient, excludes archived records, applies date/search/test filters, and orders descending by the date appropriate to status then patient last name. The model calculates totals and status counts from the result list.
- **Affected layout:** `Views/Reports/LaboratoryResultsReportView.xaml.cs`: `CreatePrintDocument` (106), `AddReportSummary` (304), `AddLaboratoryResults` (364), `CalculateRowHeight` (442), and `AddTableRow` (570). Result rows combine status/dates, patient number/name/test, and result/unit/reference range/notes (386-423). Row height is estimated from an average 4.3-unit character width, estimated line height 10.5, and newline-separated text. Actual WPF text width/font measurement is not used. Shared `AddTableCell` wraps and ellipsizes within that estimated fixed height.
- Normal estimated rows move whole to a new page and the report adds `LABORATORY RESULTS - CONTINUED` plus repeated column headings. Patient identity and test are kept in each unsplit row. An unusually long result/note can estimate to taller than a page: the boundary branch creates a page, adds its continued heading/header, then places the row without recalculating, segmenting, or checking fresh-page capacity. This can cross the reserved footer or page boundary and still ellipsize content. Even shorter rows may clip if actual wrapping exceeds the approximate estimate. The summary uses fixed 30-unit rows and can truncate filter text.
- Empty data prints `NO LABORATORY RECORDS FOUND` after the summary and before the end marker; header/footer/page totals remain. No empty-list exception path was apparent.
- The row loop preserves query order and does not duplicate records. For oversized content, overflow/clipping is possible rather than safe continuation.

### Shared versus report-specific implementation opportunities

- All five are landscape, but only four currently use `ReportPrintComponents`; Patient Master List owns a custom fixed-capacity page scheme and locally duplicated text/cell/footer methods. The four private nested `ReportPageComposer` implementations separately own schemas and page decisions. Pregnancy, Appointment, and Individual use fixed row heights; Laboratory Results estimates height; Patient Master List derives page counts from fixed row capacities.
- The approved Prenatal Visit and Prenatal Care composers use actual `TextBlock.Measure` wrapped-height estimates and prefix splitting, but use different report layouts, context rules, row segmentation and table semantics. They are not whole-composer templates for these five.
- A small tested text-layout primitive for wrapped WPF measurement and safe text chunk boundaries may be reusable between the two approved composers and later report fixes. Keep row schemas, record association/context, section ordering, page capacities, summary content, and overflow policy report-specific. A general pagination framework is not justified by the current code. The shared `ReportPrintComponents` table-cell primitive currently bakes in fixed-height ellipsis, so it cannot by itself solve the variable-row problem.

### Risk and recommended minimal implementation sequence

1. **Laboratory Results:** replace estimated height with actual wrapped measurement; preserve the complete result record and patient context when a very long note/result must continue; reserve footer space after every segment and repeat section/table headings. This is the clearest potential out-of-bounds failure.
2. **Individual Patient Record and Pregnancy Summary:** measure text-heavy rows/fields, especially clinical notes, complications, addresses, results and notes; move normal records intact and define labeled row continuation for oversized records. Keep patient identity and section context associated on continuation pages.
3. **Appointment and Patient Master List:** use content-driven row heights for purpose, names, addresses and contact fields; recalculate page transitions/capacities from measured rows. Retain Appointment's existing per-row context and add sufficient continuation identification to Patient Master List.
4. For each report, add synthetic composer tests for empty, one-page, boundary and multi-page cases, oversized text, record coverage/order, repeated headings, page totals, and footer bounds. Adjust heading reservation with the associated first row/table header so section headings cannot be stranded.

### Verification and boundary

- Standard solution build was attempted but MSBuild could not overwrite the existing application `.exe` because another process holds it (10 MSB3026 retry warnings, then MSB3027/MSB3021 errors). The same lock applied to the application DLL with `UseAppHost=false`. A solution build into a temporary output directory then succeeded with 0 warnings and 0 errors; no project configuration or repository output paths were changed.
- Focused existing report/theme tests: 39 passed, 0 failed, 0 skipped (`LaboratoryResultsReportTests`, `ClinicActivityLaboratoryTests`, `PrenatalCareReportPaginationTests`, `PrenatalVisitPaginationTests`, `PrenatalVisitReportLaboratoryTests`, `ThemeServiceTests`). These do not compose any of the five audited FixedDocuments; no composer pagination tests for these five were found.
- `git diff --check`: passed; Git emitted only existing line-ending normalization notices.
- No application launch, live patient data, database access/migration, PDF export, physical print, SMS, or credential access was performed. Visual/driver verification remains required after any approved implementation. Stage 3.3.5 is not complete.

## Stage 3.3.5.4A - Clinical and Laboratory Report Pagination Reliability

### Implementation

- Added small WPF text-layout primitives to `ReportPrintComponents`: wrapped Arial measurement using the report font size/weight and a measured safe-prefix operation that avoids splitting surrogate pairs or CRLF boundaries. The shared table-cell and text placement helpers were left unchanged because they are used by out-of-scope reports.
- Laboratory Results now measures each result cell at its actual column width, derives row height from the tallest cell, renders cells with wrapping and no trimming, and splits oversized records into page-sized measured chunks. Continuation pages repeat the laboratory section/table headings and patient number/name plus a continued-record indicator. The summary rows also use measured heights and can continue. Empty output still includes its existing message.
- Individual Patient Record now measures field values and table rows, renders variable content without ellipsis, moves normal rows intact, and splits oversized rows into measured chunks. Pages repeat patient number/name and a continuation label; table headings and the active section title repeat when a row continues. Empty history messages and source section/order remain. Address/contact field pairs now grow to their measured height.
- Pregnancy Summary now measures summary and pregnancy table rows, removes ellipsis from report-local cells, preserves normal row order, and splits oversized pregnancy rows into measured chunks. Continued pages repeat patient number/name, a pregnancy continuation label, section and column headings. Empty results retain the printable no-pregnancy message.
- No report query, calculation, model, shared preview/PDF/print workflow, unrelated composer, or database behavior was changed.

### Tests and verification

- Added synthetic STA composer tests for the three report entry points. Coverage includes empty states, normal one-page laboratory/pregnancy output, patient record empty histories, long laboratory values/results/remarks, long clinical notes, long pregnancy complications/notes, multipage output, ordering, continuation text/headings, page totals, and usable-page/footer bounds.
- Focused composer tests: 4 passed, 0 failed.
- Relevant report and theme regression tests: 43 passed, 0 failed, 0 skipped. Included the new composer tests, Laboratory Results repository/report tests, Clinic Activity laboratory tests, approved Prenatal Visit and Prenatal Care pagination regressions, and ThemeService tests.
- Full solution build: passed, 0 warnings and 0 errors. Build/test outputs were directed to a temporary directory with `UseAppHost=false`; no application process was terminated.
- `git diff --check`: passed. Git emitted only line-ending normalization notices for existing working-tree files.
- Tests inspect the composed WPF FixedDocument structure, content strings, pagination, and direct page-child bounds. They do not render PDFs or verify printer-driver behavior.

### Remaining risks and manual verification

- Verify visual wrapping, row alignment, continuation context, landscape margins, and readable type size in Print Preview and an exported PDF. Check one representative physical printer for driver-specific scaling/margins.
- Long patient identity and field values are measured; extreme values beyond the usable page height still need rendered/manual confirmation, especially in patient-information field pairs and repeated page headers.
- Page geometry tests assert the outer cell/text element bounds and footer clearance, not glyph-level clipping inside WPF/printer rendering.
- No application launch, PDF export, physical printing, production database access/migration, SMS, or credential access occurred. Stage 3.3.5 remains incomplete; the other report batches retain their separate scope and risks.

## Stage 3.3.5.4B - Appointment and Patient Master List Pagination Reliability

### Implementation

- Appointment Report rows now measure each rendered cell at its actual column width, derive a shared row height from the tallest cell, wrap without ellipsis, and keep ordinary rows together when they fit. Oversized rows are split into measured chunks; continuation pages repeat the report header, appointment section/table headings, appointment date/time, and patient number context. The section heading and table header are reserved with space for an associated row. Empty output remains `NO APPOINTMENTS FOUND`.
- Patient Master List no longer calculates page counts from fixed row capacities. It measures all seven patient cells, moves ordinary records intact, and splits oversized values across pages with patient-number context and repeated report/table headings. Footer page totals are added after composing all pages. The original column labels, ordering, first-page report metadata, colors and empty message remain.
- Both composers reuse `ReportPrintComponents.MeasureWrappedTextHeight` and `TakeFittingTextPrefix`; no shared helpers were changed. The shared fixed-height/ellipsis table-cell helper remains untouched for other reports.
- No report queries, calculations, filters, navigation, preview/PDF/print workflow, Batch A composers, database, or unrelated reports were changed by Batch B.

### Tests and verification

- Added `AppointmentPatientReportPaginationTests` with synthetic data for empty states, ordered normal records, multi-page and oversized content, long patient names, appointment purpose, patient contact and address, continuation context, repeated table headings, page totals, and content/footer/page bounds.
- Focused Batch B composer tests: 2 passed, 0 failed.
- Batch B and relevant report/theme regressions: 45 passed, 0 failed, 0 skipped. This run included Batch A composer tests, laboratory/report regressions, prenatal report pagination regressions, Clinic Activity laboratory tests, and ThemeService tests.
- Full solution build: passed, 0 warnings and 0 errors (`UseAppHost=false`).
- PDF rendering, printer-driver behavior, and physical printing were not manually verified. Automated geometry checks cover fixed-page child bounds and footer clearance, not glyph-level rendering.

### Remaining manual checks and boundary

- Review long names and oversized continuation rows in Print Preview and an exported PDF, including readability, context, and landscape margins. Verify one representative printer's scaling and margins before relying on physical output.
- No production database was accessed or migrated; no SMS or credential operation occurred. Batch B is complete; Stage 3.3.5.5 and all other report composers remain out of scope.

## Stage 3.3.5.5 - Final Reports Reliability Verification

### Audit findings

- Audited all eight fixed-document report composers and the shared report preview, PDF export, print, and theme resources. The report implementations retain their report-specific schemas and pagination; this stage made no report layout or page-size redesign.
- **Approved paper standard:** the user confirmed US Letter for all eight reports. Appointment, Clinic Activity, Individual Patient Record, Laboratory Results, Patient Master List, Pregnancy Summary, and Prenatal Care remain landscape `1056 x 816` WPF units (11 x 8.5 inches at 96 DPI). Prenatal Visit remains portrait `816 x 1056` WPF units (8.5 x 11 inches at 96 DPI). The prior A4 discrepancy was raised before this decision and is not a defect. Page dimensions and geometry remain unchanged.
- Margins: Appointment, Individual Patient Record, Laboratory Results, Patient Master List, Pregnancy Summary, and Prenatal Care use 40-unit side margins; their shared landscape footer/content bounds keep report content above the footer. Clinic Activity uses 45-unit side margins and 40-unit top/bottom margins. Prenatal Visit uses 45-unit margins, with content ending above its footer region.
- **Pagination/content:** measured wrapping and continuation logic is present in the reports with potentially long clinical or identity fields. Appointment and Patient Master List tests cover long values, order, continuation context, empty output, page totals, and geometric bounds. Laboratory Results, Individual Patient Record, Pregnancy Summary, Prenatal Care, and Prenatal Visit have corresponding long-content, continuation, empty-state/context, ordering or page-bound regression coverage. Clinic Activity uses fixed-height rows for bounded month/count data, a deterministic `Skip`/`Take` page partition, repeated table headings, and calculated page totals. No tested report case duplicated or omitted records; Clinic Activity composer pagination has static/code-path review rather than a dedicated document-composer regression test.
- Shared `ReportPrintComponents` measurement and text-prefix helpers use no-trim measurement for continuation content. Its legacy fixed-height table/text helpers retain ellipsis but are not used for report data rows. Clinic Activity's remaining ellipsis is on fixed metric-card labels; its monthly row values are bounded month/count values. Preview headers/footers use fixed-height clinic-name slots, so unusually long clinic names may be shortened.
- All eight report actions construct one `FixedDocument` and pass that same document to the shared `ReportPreviewWindow`; the document pages are white. Preview surroundings and toolbar surfaces use Goldi dynamic theme resources, with shared secondary/primary button styles and consistent toolbar spacing. Save as PDF submits directly to the PDF queue without opening the printer-selection dialog; Print separately opens `PrintDialog`. Clinic Activity preserves its special queue-name search and does not set a PDF media ticket. Standard PDF export explicitly selects US Letter and the report orientation. The user manually verified all eight report workflows: Appointment Report, Clinic Activity Report, Individual Patient Record, Laboratory Results, Patient Master List, Pregnancy Summary, Prenatal Care, and Prenatal Visit. The user checked Light and Dark presentation, report preview, PDF export, the print workflow, and date pickers/calendars. These are user-reported checks; this Codex final audit did not independently launch Goldi or perform PDF rendering/export or physical printing. Physical printer-specific scaling, media settings, and output differences remain unverified.
- Shared brushes are frozen except the Prenatal Care alternate-row brush, which was changed in this audit to a frozen brush to avoid a mutable shared WPF resource. Compiled WPF XAML/resource validation succeeded as part of the solution build. Static resource keys referenced by the shared preview resolve through the Goldi theme dictionaries.

### Verification

- Solution build: passed, 0 warnings and 0 errors.
- Focused report pagination/composer plus laboratory, Clinic Activity, Prenatal Visit laboratory, and theme regression selection: 45 passed, 0 failed, 0 skipped.
- Full solution tests: 323 passed, 3 failed, 0 skipped (326 total). The failures are `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`; each throws `IOException` while storing the API key in `UniSmsCredentialService.SaveApiKeyAsync`. This matches the previously documented environment-specific UniSMS secure-storage failure category; report work did not touch those tests or credential code.
- `git diff --check`: passed. WPF XAML/resources compiled successfully in the solution build.
- During this Codex report audit, no application launch, PDF rendering/export, or physical printing was performed; this is separate from the user-reported manual verification above. No production database was accessed or migrated and no real SMS, secret, or network operation occurred. The three failing UniSMS tests use temporary credential paths and mock test keys only.

### Remaining limitations

- **Final audit verdict: PASS WITH CONCERNS.** US Letter is the approved and implemented standard. Automated/static report checks and build passed; physical printer-specific behavior remains outstanding.
- Physical printer-specific behavior remains outstanding: verify scaling, margins, media settings, and output differences across actual printers on the target Windows environment. The user-reported checks cover the print workflow but do not establish successful output on each physical printer. Automated tests inspect WPF document structure and element bounds, not printer-driver behavior.
- Clinic Activity document pagination and pathological long clinic names do not have dedicated composer coverage.

## Authentication Entry UI/UX Milestone - Login Form and First-Run Admin Setup Wizard (Audit Only)

### Scope and repository state

- Audited the existing login/setup views, code-behind, LoginViewModel, startup path, authentication/session/theme services, StaffRepository setup guard, and related repository tests. Reviewed current diffs for the login/setup XAML and login host; the accumulated working tree remains intentional and must be preserved.
- This is an audit and implementation proposal only. No application code or XAML was changed. No database connection, migration, setup/login execution, credential operation, or secret access was performed. No test/build command was run for this audit.

### Existing startup and authentication flow

- `App.OnStartup` creates ThemeService first, then initializes the SQLite database and migrations, initializes system settings, refreshes regional settings, and performs reminder reconciliation. Only then it calls `StaffRepository.HasAnyStaffAsync()`.
- If there are no staff rows, startup opens `AdminSetupWindow` modally. Setup must return `DialogResult == true` to continue. Closing/canceling it, or failing startup, shuts down the application; Login is not opened as a bypass. On success, startup opens `MainWindow` (Login) and starts the reminder worker.
- If any staff row exists, startup skips setup and opens Login. The gate currently checks for any staff account, not for an administrator or active administrator.
- `AdminSetupWindow` creates a Staff model with Admin role, normalizes the username, hashes the password, and calls `StaffRepository.TryCreateFirstAdminAsync`. That repository method opens an immediate SQLite write transaction, checks that the staff table is still empty, and inserts one active Admin. It returns false if any staff row already exists; database username uniqueness and the transactional check prevent duplicate/racing first-admin creation.
- After successful setup, the setup window shows a success message and returns true; it does not auto-login. Login authenticates through `AuthenticationService`, which normalizes username lookup, rejects missing/inactive users and invalid passwords, then `LoginViewModel` starts the session and raises `LoginSucceeded`. `MainWindow` loads the staff theme preference, opens `DashboardWindow`, and closes Login.
- `AuthenticationService`, `LoginViewModel`, `SessionService`, `ThemeService`, `PasswordHasher`, `UsernameNormalizer`, and the dedicated repository first-admin method are existing components. `StaffManagementService.CreateStaffAsync` is not a suitable first-run replacement: it requires an authenticated Admin and writes staff-creation audit records. Preserve the dedicated transactional first-admin path.

### Current UI structure and confirmed limitations

- Login is a centered 360-unit card in a 520 × 560 host window, with Goldi wordmark, welcome text, username TextBox, PasswordBox, status Message TextBlock, and one Sign In button. There is no promotional panel or illustration. Palette and primary button use existing dynamic Goldi resources; the password remains in the PasswordBox and is passed by code-behind rather than bound to the view model.
- Login supports the current effective application theme through dynamic resources. ThemeService starts with the System preference/effective Windows theme, but staff-specific Light/Dark preference is loaded only after successful authentication. There is no theme selector on the pre-authentication screen, so saved staff preference cannot style Login before the staff identity is known.
- Login validation and behavior live in LoginViewModel: username/password required messages, generic invalid-credentials message, inactive-account rejection via AuthenticationService, generic service-failure message, and existing session transition. The status text uses the same neutral foreground for instructional, progress, and error messages. The view has no explicit loading indicator or visibly disabled submit state.
- Admin Setup is a single-page modal form, not a guided wizard: username, password, confirmation, one message area, and Create Administrator button. It uses Goldi surfaces and a Goldi primary button. There is no progress indicator, staged review, or field-specific validation presentation.
- Setup validates trimmed username required/max 100, password length 12–1024, and confirmation equality. The submit button is disabled during the async operation, then re-enabled in `finally`; repository transaction/empty-table check remains the decisive duplicate/race guard. Reopening setup after an existing staff/Admin row is not available through normal startup, and direct repository attempts are refused when any staff row exists.
- Confirmed edge case: if a database contains staff rows but no administrator (for example, imported or inconsistent data), startup treats setup as complete and allows Login, while `TryCreateFirstAdminAsync` also refuses setup because the table is non-empty. There may then be no usable Admin. The normal supported first-run sequence does not create staff before its first Admin, so this is an inconsistent/pre-seeded database case. Whether setup should depend on any account, any Admin, or an active Admin is a policy/technical decision to confirm before changing the gate; changing only the startup check would conflict with the current atomic repository invariant.
- Confirmed feedback limitation: `AdminSetupWindow` catches all creation exceptions and shows one generic database/retry message. This hides the specific duplicate-username error that `StaffRepository.TryCreateFirstAdminAsync` can raise. The view has no dedicated username field feedback. The 12-character minimum and 1,024-character maximum match `StaffManagementService.CreateStaffAsync`, but these rules are duplicated in setup code.
- There are repository tests for first-admin creation, existing-account refusal, and concurrent creation. No dedicated LoginViewModel or AuthenticationService test class was found by repository search. Existing first-admin tests use test databases; none were run in this audit.

### Recommended wizard and implementation boundaries

1. **Welcome / readiness:** explain that this is the first clinic administrator setup and that it is required before login. Show concise progress and a Continue action.
2. **Administrator details:** collect username, password, and confirmation with inline validation and password requirements. Preserve password hashing and username normalization.
3. **Review and create:** summarize the account identity (never show the password), then create through the existing atomic `TryCreateFirstAdminAsync` path. On success, show a clear completion state and continue to the existing Login screen; do not introduce automatic login.

Keep Login compact and focused. Improve status severity/loading feedback with existing Goldi semantic resources and balanced modern button styles. Any pre-login theme control should be temporary or explicitly defined as an application-wide preference; do not silently persist a staff theme before the user is authenticated. Preserve the existing username normalization, active-account check, password hashing/verification, session creation, setup modal shutdown behavior, and Dashboard transition.

### Likely files and incremental sequence

- Likely UI: `Views/LoginView.xaml`, `Views/LoginView.xaml.cs`, `MainWindow.xaml`, `Views/AdminSetupWindow.xaml`, and `Views/AdminSetupWindow.xaml.cs`.
- Likely presentation logic: existing `ViewModels/LoginViewModel.cs`; add `ViewModels/AdminSetupViewModel.cs` only if the approved wizard flow benefits from moving setup validation/state out of code-behind. Keep the password in PasswordBox/code-behind unless an explicitly reviewed secure handling pattern is chosen.
- Startup/security boundary only if the setup-completion policy is approved: `App.xaml.cs` and `Repositories/StaffRepository.cs`. Preserve the repository transaction and add an atomic condition appropriate to the confirmed policy. Existing support services are `AuthenticationService`, `SessionService`, `ThemeService`, `PasswordHasher`, and `UsernameNormalizer`; avoid changing authentication semantics as part of UI work.
- Theme/style changes should use existing `Themes/ControlStyles.xaml`, `Themes/LightTheme.xaml`, and `Themes/DarkTheme.xaml` resources. Avoid global theme changes for this focused milestone.
- Increment 1: add/extend unit coverage for LoginViewModel validation, invalid credentials, successful session/event transition, service errors, and Admin Setup validation/state. Keep existing StaffRepository first-admin/concurrency tests passing.
- Increment 2: implement the compact Login presentation and status/busy feedback without changing AuthenticationService or session behavior; verify Light, Dark, and System resource states and keyboard submission/focus.
- Increment 3: implement the staged setup UI and validation feedback while routing final creation through `TryCreateFirstAdminAsync`; preserve no-auto-login behavior and block repeated submissions.
- Increment 4: only after confirming the setup-completion policy, adjust startup/repository admin-presence checks if needed and add tests for empty DB, existing Admin, non-Admin-only rows, inactive Admin, repeated launch, and concurrent setup. Avoid migrations/schema changes.
- Increment 5: build the solution, run focused login/setup/repository tests and the full suite, inspect diffs, then manually review the modal wizard and Login in Light/Dark/System on an isolated test setup. Do not launch the app against production data because startup applies migrations.

### Audit boundary

- No source implementation was changed and no setup/login execution or database connection was performed. Wait for user approval before implementation; confirm the intended definition of “setup complete” (any staff row versus an active Admin) before changing the startup/repository gate.

## Authentication UI/UX Milestone - Stage 1: Login Form Refinement

### Implementation

- Refined the existing Login form into a compact, centered Goldi card with a clear brand/title hierarchy, visible Username and Password labels, restrained spacing, neutral theme surfaces, and the existing blue `GoldiPrimaryButtonStyle`. No promotional panel or illustration was added.
- Retained the existing `PasswordBox` and code-behind handoff to `LoginViewModel.SignInCommand`; the password is not bound into the view model and is cleared after submission. Added Enter/default-button behavior and accessible names for the form, fields, button, status message, and theme selector.
- Added view-model state for signing in, credential editability, submit-button text, and error severity. The Username/Password fields and submit button disable while authentication is in progress; the button changes to “Signing in...”. Existing missing-field, invalid-credentials, service-failure, and successful-login messages remain unchanged. Error messages now use the semantic `StatusErrorAccent` resource; informational and progress messages use `SecondaryText`.
- Added a compact System/Light/Dark appearance selector to Login, using existing `GoldiThemeSelectorStyle`, Light/Dark theme dictionaries, and `ThemeService`. System follows the existing Windows theme monitor. Light and Dark are explicit overrides. Login choices are temporary and do not overwrite a saved preference for the previously authenticated staff member; successful authentication still loads the signed-in staff member's saved preference through the existing MainWindow flow.
- AuthenticationService, password verification/hashing, username normalization, session creation, successful navigation, role resolution, first-run setup routing, Admin Setup, staff registration, database schema, and persistence behavior were not changed. The Admin Setup wizard/gate remains untouched.

### Files changed

- `MaternityManagementSystem/Views/LoginView.xaml`
- `MaternityManagementSystem/Views/LoginView.xaml.cs`
- `MaternityManagementSystem/ViewModels/LoginViewModel.cs`
- `MaternityManagementSystem/Themes/ThemeService.cs` (temporary pre-auth theme application)
- `MaternityManagementSystem.Tests/LoginViewModelTests.cs` (new focused command/session/loading/error tests)
- `MaternityManagementSystem.Tests/ThemeServiceTests.cs` (temporary preference and Light/Dark/System resource coverage)
- `DEVELOPMENT_PROGRESS.md`

### Verification

- Full solution build: passed, 0 warnings and 0 errors.
- Focused authentication, theme, dashboard, and staff repository tests: 30 passed, 0 failed, 0 skipped. This includes required-field feedback, successful authentication/session/navigation event, invalid credentials, service failure, loading/disabled state notifications, existing first-admin repository tests, theme palette resources, and System theme behavior.
- `git diff --check`: passed. Git reported line-ending normalization notices for existing working-tree files.
- No database connection or migration was run, no application was launched, and no credentials, secrets, or SMS operations were performed.

### Remaining manual review

- Inspect the Login card sizing and visual hierarchy at the default window size, theme selector, focused/disabled input states, error contrast, and button loading state in Light, Dark, and System modes.
- Verify keyboard focus and Enter submission, password entry/clearing, and layout scaling on the target Windows display. The app was not launched because startup applies database migrations; automated checks cover view-model behavior, theme resources, and compiled XAML but not runtime visual rendering.
- Stage 1 is implemented. Stop for manual review and approval before beginning the Admin Setup Wizard stage.

### Stage 1 Login Form visual refinement (follow-up)

- Following manual rejection of the earlier Login appearance, removed the System/Light/Dark selector and all selector-specific ThemeService subscriptions and event handlers from Login. Login now uses the application's already-active theme through the existing dynamic resources. No theme preference is changed or persisted by Login, and ThemeService, saved staff preferences, and the post-authentication theme flow were not changed. This supersedes the prior Stage 1 notes above that describe a Login appearance selector.
- Added keyed Login-only TextBox and PasswordBox styles in `Themes/ControlStyles.xaml`. Both use Segoe UI, consistent 44-unit minimum height and padding, 9-unit rounded corners, neutral theme-aware surfaces and borders, a visible focus border, and disabled styling. The standard shared TextBox/PasswordBox styles used elsewhere were not changed. Password entry remains a masked `PasswordBox`.
- Kept the existing Goldi card, visible field labels, blue primary button, and semantic status message. Required-field and authentication errors continue to use the existing messages and are displayed using `StatusErrorAccent`; sign-in busy/disabled behavior, default-button Enter behavior, password handoff/clearing, and all authentication/session/navigation logic remain unchanged.
- Extended the Light/Dark theme resource test to assert that the input background, border, focus, disabled-text, and disabled-surface resources are present in both palettes.

#### Refinement files and verification

- Changed for this follow-up: `MaternityManagementSystem/Views/LoginView.xaml`, `MaternityManagementSystem/Views/LoginView.xaml.cs`, `MaternityManagementSystem/Themes/ControlStyles.xaml`, `MaternityManagementSystem.Tests/ThemeServiceTests.cs`, and this progress log. Other accumulated working-tree changes were preserved.
- Full solution build: passed, 0 warnings and 0 errors. Compiled WPF XAML/resources successfully.
- Focused Login, theme, and authorization tests: 24 passed, 0 failed, 0 skipped. This includes LoginViewModel required-field, successful/unsuccessful authentication, error/loading state coverage and Light/Dark/System theme resource/service coverage.
- Full solution tests: 328 passed, 3 failed, 0 skipped (331 total). The failures are the same previously documented `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`; each fails with `IOException` from secure API-key storage in `UniSmsCredentialService.SaveApiKeyAsync`. This matches the documented environment-specific baseline and is unrelated to Login UI work.
- `git diff --check`: passed. No database migration, production-data access, application launch, SMS operation, or credential/secret change was performed.

#### Remaining manual review

- Review the refined Login form in Light and Dark themes on the target Windows display, including focused and disabled field appearance, error contrast, keyboard tab/Enter behavior, password masking/clearing, and layout scaling. The app was not launched because startup applies database migrations; build and tests validate compiled XAML/resources and ViewModel behavior but do not establish runtime visual rendering. Stop for user review before any further milestone work.

## Authentication UI/UX Milestone - Stage 2: Admin Setup Wizard Audit

### Preflight and audit boundary

- Read `AGENTS.md` and this progress log, checked the relevant source/test diffs, and confirmed the accumulated worktree matches the prior report: branch `master`, HEAD `2c9129f591e2dd97178211c726782a337a8eff40`, 0 staged paths, 73 modified tracked paths, and 16 untracked paths. The existing dirty changes were preserved.
- This is an audit only. No application code or XAML was changed, and no build or tests were run. No application launch, database access/migration, production record access, credential operation, or SMS operation occurred.
- The earlier audit entry above described the setup-completion policy as awaiting confirmation. The policy is now approved: setup is permitted only while the staff table is empty. Inspection confirms the current `HasAnyStaffAsync()` gate already follows that policy, independent of role or active status.

### Existing startup and setup behavior

- `App.OnStartup` initializes `ThemeService`, then runs database migrations, initializes system-setting defaults, refreshes regional settings, and runs local reminder reconciliation before querying staff. It calls `StaffRepository.HasAnyStaffAsync()`, which is an `AnyAsync()` over all staff rows.
- With zero rows, startup shows `AdminSetupWindow` modally. A result of `true` continues into `MainWindow` (the existing Login path); closing/canceling setup or returning any other result shuts the application down. With one or more rows, startup skips setup and opens Login. No setup-window caller other than startup was found.
- Because the gate counts all rows, an inactive Admin, inactive non-Admin, or a table containing only inactive staff still routes to Login. Authentication separately rejects inactive staff. Setup does not become available again because an Admin is deactivated or unavailable. This matches the approved zero-staff policy. It also means an inconsistent/pre-seeded database with staff but no usable Admin is intentionally not repaired by reopening first-run setup; recovery for that case must be handled separately.
- The gate is evaluated once per application process. If a second process passed the zero-row check before another process completed setup, its already-open setup window can remain visible. Its final repository call still refuses creation; the current window displays “A staff account already exists. Setup is unavailable.” and remains open until closed, after which this process exits. A subsequent launch routes to Login. This is a stale-window UX edge case, not a duplicate-account bypass; consider routing that conflict directly back to Login in the wizard implementation.

### Registration safety and reusable behavior

- `AdminSetupWindow` currently owns its form, validation, service construction, and save handler in code-behind; there is no setup ViewModel. It trims and requires username (maximum 100 characters), requires password length 12–1,024 characters, and checks confirmation. During save it disables the button and re-enables it in `finally`.
- It reuses `UsernameNormalizer.Normalize` and `PasswordHasher.HashPassword` (PBKDF2-HMAC-SHA256, 600,000 iterations). It creates a `Staff` and calls the dedicated `StaffRepository.TryCreateFirstAdminAsync`; `StaffManagementService.CreateStaffAsync` is not suitable because it requires an already authenticated Admin and uses the normal staff-management/audit flow.
- The repository prepares/normalizes the username, requires a password hash, forces `Role = Admin` and `IsActive = true`, opens SQLite, and starts a non-deferred write transaction before checking whether any staff row exists. It inserts and commits only if the table is still empty. This serializes concurrent first-run writers; the normalized-username unique constraint is also enforced by the database. On a losing concurrent attempt, the repository returns `false`; database or other exceptions roll back and propagate to the window. A process interruption before commit leaves no partial account; after commit, a later launch sees a staff row and goes to Login.
- The window shows a success message and returns `DialogResult = true` only after the repository operation succeeds; it does not auto-login. Any thrown exception is currently caught without logging or distinguishing a duplicate username from another storage failure, and displayed as a generic database/retry message. The repository's specific duplicate-username exception is therefore hidden by the UI. Password hashing currently runs synchronously in the UI event handler before the first await; retain the same hashing format, and check responsiveness during manual review.
- The `Staff` model defaults active, but the repository explicitly forces Admin role and active status; `StaffRepositoryTests.TryCreateFirstAdminAsync_WhenNoAccountsExist_CreatesActiveAdmin` verifies the saved role, active flag, normalized username, and security stamp. `AuthenticationService` independently checks active status and verifies the hash.

### Clinic Information feasibility

- No clinic-specific relational entity is needed for the proposed identity/contact fields: existing `SystemSettingKeys.Clinic` entries cover Name, Address, ContactNumber, and Email, with a LogoPath key also present. `SystemSettingDefaults` seeds these keys (name defaults to “My Maternity Clinic”; the contact values are empty) before the setup gate. `SystemSettingInitializer` and `SystemSettingRepository` already support them, and `SystemSettingService` recognizes these keys without schema changes.
- The normal `SystemSettingService.SaveBatchAsync` path requires an authenticated Admin and creates audit records. The first-run window has no session and current setup intentionally does not auto-login, so calling that service during setup is not directly compatible. Saving settings as a separate unprotected write after creating the Admin would also leave a partially completed clinic setup if that second write failed.
- Feasible no-schema approach if the Clinic Information step is approved: collect the existing keys, apply explicit clinic-field validation, and persist the settings and initial Admin within one atomic first-run database transaction. Create audit entries tied to the newly inserted Admin in that same transaction, following the existing settings/audit transaction pattern. Existing defaults mean the UI must make clear which values are defaults versus clinic-entered values. Whether clinic name/address/contact are required, their field-specific validation, and whether the step can be skipped remain product/clinic decisions; no policy is inferred in this audit. Logo/file import can remain outside the first wizard unless separately scoped.

### Proposed wizard and implementation batches

1. **Welcome:** explain that first-run setup is required only when no staff accounts exist; show progress and Continue. Keep close/cancel behavior consistent with startup shutdown.
2. **Clinic Information (feasible, policy details to confirm):** edit existing clinic Name, Address, ContactNumber, and Email settings; do not add schema or invent requiredness/validation rules. Make any pre-populated defaults explicit.
3. **Administrator Account:** retain username normalization, existing length rules, password confirmation, masked entry, and existing PBKDF2 hash service. Never display a password in review.
4. **Review:** summarize clinic values and administrator username before saving. Disable repeated submit while the operation is active and show actionable, non-secret error feedback.
5. **Complete:** report that setup committed successfully and continue into the existing Login window; do not create a session or change role/navigation behavior.

Recommended incremental work after approval:

- Batch 1: add focused tests for empty/non-empty and inactive staff gate cases, setup cancellation/continuation routing, concurrent attempts, and registration conflict/error outcomes. Keep `HasAnyStaffAsync` as the authoritative zero-row policy and `TryCreateFirstAdminAsync` as the atomic uniqueness boundary.
- Batch 2: implement wizard step/state navigation and validation while preserving modal startup behavior, Light/Dark dynamic resources, password masking, and current Admin role/active assignment. Reuse Goldi card, label, button, palette, and rounded-input resources where practical; do not modify the Login behavior already approved.
- Batch 3: if clinic information is approved, add its existing settings values to the same atomic first-admin commit with audit records. Do not call the authenticated settings service before a session exists and do not split Admin creation from settings persistence.
- Batch 4: implement review, busy/error handling, completion, and a clear stale concurrent-setup outcome that routes to Login on the next safe path without allowing a second initial Admin.
- Batch 5: build; run focused setup/repository/settings/authentication/theme tests and the full suite; run `git diff --check`; manually review the wizard in Light and Dark and exercise cancel, validation, successful setup, failed save, restart routing, and two-process setup contention using an isolated test database. Do not launch against production data because startup applies migrations.

### Files likely to change and verification coverage

- Likely UI/state files: `Views/AdminSetupWindow.xaml`, `Views/AdminSetupWindow.xaml.cs`, and likely a new setup ViewModel only if the staged state warrants moving logic out of code-behind. Startup routing in `App.xaml.cs` should change only if tests or the race-result UX require it; the approved zero-row condition is already implemented.
- Likely persistence/test files if clinic values are included: `Repositories/StaffRepository.cs` for one atomic setup transaction, with supporting settings/audit model use already available; `MaternityManagementSystem.Tests/StaffRepositoryTests.cs`, a focused setup-window/ViewModel test seam, and `SystemSettingServiceTests.cs` or a dedicated first-run settings transaction test. No schema/migration change is indicated by the current model.
- Existing coverage: three `StaffRepositoryTests` cover first Admin creation, refusal after an existing account, and concurrent attempts yielding exactly one created Admin. `SystemSettingServiceTests` cover known/unknown settings, validation, Admin authorization, audit persistence, and rollback. No test was found for `App.OnStartup` setup-versus-Login routing, inactive-account gate cases, or AdminSetupWindow validation and error handling. LoginViewModel tests cover Login, not setup. No build or tests were executed during this static audit.
- Manual checks remain necessary for actual wizard visuals and keyboard navigation, error/disabled/busy states, modal cancel/close behavior, theme rendering, and runtime restart/concurrent-instance flow. Run those only with an isolated test database; do not trigger migrations or inspect production records.

**Audit result:** current first-run gate and repository operation satisfy the approved zero-staff policy and protect the initial Admin against sequential and concurrent duplicates. The proposed multi-step wizard is feasible without schema changes. Clinic settings are modeled already but must be included in the same atomic setup commit (with audit) to avoid partial configuration. No implementation was started; wait for user approval before modifying application code or XAML.

## Authentication UI/UX Milestone - Stage 2.1: Secure First-Run Setup Reservation

### Reservation architecture and behavior

- Added `FirstAdminSetupService` as a small coordinator over the existing `StaffRepository`. It generates a random GUID owner token and returns explicit statuses for acquired, acquired after expiry, already owned by another process, renewed, released, expired, lost/invalid, setup already completed, Admin created, and persistence failure. Persistence failures carry the exception for diagnostics while the existing setup UI continues to show a safe generic message.
- The durable lease is stored as one internal `SystemSettings` row (`Internal.FirstAdminSetup.Reservation`) using the existing unique `SystemSetting.Key` index. The value contains the owner token and UTC expiration in Unix milliseconds. No schema, migration, or new table was required. Existing settings initialization only inserts known defaults, and the settings view model filters unknown keys, so the internal reservation is not presented as a clinic setting.
- The lease lasts 15 minutes and the open setup window renews it every 5 minutes. The interval permits three missed renewals before expiration; after a process crash, another launch can recover after at most 15 minutes. On renewal failure/expiry the current window disables account creation and requires closing/relaunching. Repository time is sampled only after the immediate SQLite lock is acquired, so time spent waiting for the database cannot let a stale owner renew or complete using a pre-expiration timestamp. Expiration uses system UTC, so large operating-system clock changes can alter the recovery interval.
- Startup retains `HasAnyStaffAsync()` as the first authoritative gate: accounts found means Login, regardless of role or active status. If the table was empty at that check, the service performs a second zero-staff check while acquiring the lease under an immediate SQLite write transaction. An active lease produces a clear competing-process message and shuts down this process; if another process completed setup in the gap, this process proceeds to Login instead of showing setup.
- `AdminSetupWindow` receives the acquired reservation. A dispatcher timer renews while it is open, and `App.OnStartup` releases the owner token in a `finally` block after the modal window closes or cancels. Release compares the stored owner token under an immediate transaction. If release cannot persist, the lease remains bounded by its expiration and can be recovered later.
- `TryCreateFirstAdminAsync` now requires the reservation owner token. Under the same immediate transaction it validates the current owner and unexpired lease, rechecks that the staff table is empty, forces the new account to `Admin` and active, inserts the account, deletes the reservation row, and commits. The staff row permanently consumes setup. A missing, stale, expired, or competing owner cannot create an Admin. Failed writes roll back both the staff insert and reservation deletion, leaving the valid lease available for retry. The existing normalized-username unique constraint remains in place.
- The existing username/password validation, normalization, PBKDF2 hashing, Login behavior, first-run modal routing, and no-auto-login behavior remain in place. No wizard UI or Clinic Information screen was implemented.

### Files changed

- `MaternityManagementSystem/Services/FirstAdminSetupService.cs` (new reservation API, owner record, statuses, and lease policy)
- `MaternityManagementSystem/Repositories/StaffRepository.cs` (atomic acquire/renew/release/complete operations using the existing SQLite database and settings key; injectable `TimeProvider` sampled inside each locked transaction)
- `MaternityManagementSystem/App.xaml.cs` (startup acquisition, conflict/completed handling, and release after the modal window)
- `MaternityManagementSystem/Views/AdminSetupWindow.xaml.cs` (reservation ownership, lease renewal, safe completion outcomes; no XAML/UI redesign)
- `MaternityManagementSystem.Tests/FirstAdminSetupServiceTests.cs` (new isolated database and deterministic-clock coverage)
- `MaternityManagementSystem.Tests/StaffRepositoryTests.cs` (first-admin and concurrent completion tests now require an owner reservation)
- `DEVELOPMENT_PROGRESS.md`

### Verification

- Full solution build: passed, 0 warnings and 0 errors.
- Focused first-admin setup, staff repository, LoginViewModel/authentication-path, theme, and system-settings regression tests: 43 passed, 0 failed, 0 skipped. The new tests cover sequential and concurrent reservation acquisition/conflict, correct and incorrect release, reacquisition, deterministic expiration/recovery, stale-owner release/completion rejection, inactive staff blocking setup, owner-only active Admin creation, concurrent creation, persistence failure, and rollback/retry without consuming the reservation.
- Full solution tests: 336 passed, 3 failed, 0 skipped (339 total). The same three existing environment-specific failures remain: `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`; each throws `IOException` from `UniSmsCredentialService.SaveApiKeyAsync` while storing a test API key. This matches the previously documented baseline and is unrelated to setup reservation changes.
- `git diff --check`: passed. WPF project and XAML compiled as part of the solution build. No database migration, production-data access, application launch, or real SMS operation occurred. Tests used isolated temporary SQLite databases; no production database file was opened.

### Remaining limitations and next-stage manual checks

- The 15-minute lease assumes the local system UTC clock remains reasonably stable. A suspended or clock-adjusted process can lose its lease; owner checks prevent that stale process from saving. If normal release fails because persistence is unavailable, recovery waits until lease expiry.
- No manual WPF launch or visual/process test was performed. In the next stage, use an isolated test database to review normal close/cancel release, competing Goldi process messaging, active-window renewal, crash/expiry recovery, stale-window disabling, successful setup into Login, and Light/Dark appearance. Do not launch against production data because application startup runs migrations.
- This batch changes only first-run reservation and persistence coordination. Stop here; wait for review before implementing the staged Admin Setup Wizard UI.

## Authentication UI/UX Milestone - Stage 2.2: Admin Setup Wizard Shell

### Implemented shell

- Replaced the single-page setup form with a compact, theme-aware Welcome shell using Segoe UI, Goldi's neutral surfaces and borders, and existing balanced button styles. The active Light, Dark, or System palette continues to come from the existing application `ThemeService` through dynamic resources; no new theme selector or palette was introduced.
- Added a five-step progress indicator: Welcome, Clinic Info, Admin Account, Review, and Complete. Welcome is the only implemented step. Next and Back navigate the shell state; the remaining steps show one generic “not available yet” preview. No clinic fields, Admin registration, Review screen, Completion screen, save action, or temporary account is present.
- Moved step state and navigation commands into `AdminSetupWizardViewModel`. Navigation disables while reservation verification is in progress, and the async command prevents concurrent Next execution. Each Next renews/verifies the same owner reservation before advancing; it never acquires a second reservation. The existing window timer continues renewing while the modal shell is open.
- Cancel closes with a false dialog result. Closing via the window close button follows the existing modal shutdown path. In both cases `App.OnStartup` releases the owner reservation in its existing `finally` block. If verification finds expiry, loss, or persistence failure, the shell presents a clear unavailable message and closes without continuing. If another process completed setup, it closes with a true dialog result so startup proceeds to Login.
- The shell does not bypass Stage 2.1's immediate SQLite first-admin transaction. No changes were made to the reservation service, repository, startup routing, Login, database schema, or theme infrastructure in this stage.

### Files changed

- `MaternityManagementSystem/Views/AdminSetupWindow.xaml` (Welcome shell, progress indicator, placeholders, navigation controls)
- `MaternityManagementSystem/Views/AdminSetupWindow.xaml.cs` (ViewModel binding, renewal timer, close/result handling)
- `MaternityManagementSystem/ViewModels/AdminSetupWizardViewModel.cs` (new progress/navigation/reservation state)
- `MaternityManagementSystem.Tests/AdminSetupWizardViewModelTests.cs` (new navigation, cancellation, expiry, and completed-setup routing tests)
- `DEVELOPMENT_PROGRESS.md`

### Verification

- Full solution build: passed, 0 warnings and 0 errors; WPF XAML/resources compiled.
- Focused wizard, reservation, staff repository, Login/authentication-path, theme, and settings tests: 48 passed, 0 failed, 0 skipped.
- Full solution tests: 341 passed, 3 failed, 0 skipped (344 total). The same three previously documented environment-specific failures remain: `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`, each failing with `IOException` from `UniSmsCredentialService.SaveApiKeyAsync` while storing a test API key. No new failures were reported.
- `git diff --check`: passed. Tests use isolated temporary SQLite databases. No migration, production database access, application launch, or real SMS operation occurred.

### Limitations and manual review

- This batch is a navigation shell only; setup cannot yet be completed from the Welcome shell. Clinic Information, Administrator Account, Review, and Completion functionality remain for later batches.
- No manual WPF rendering or input test was performed. Review window sizing and progress clarity in Light, Dark, and System themes; keyboard/Enter/Tab behavior; Back/Next/Cancel and close behavior; conflict/loss/expiry messages; and routing to Login after another process completes setup. Verify normal close releases the reservation and a stale window cannot advance.
- Cross-process runtime verification is deferred until published testing on a separate device with an isolated database. Do not use production clinic data; application startup applies migrations.

**Stage boundary:** Stage 2.2 shell is implemented and awaits manual review. Stop before adding Clinic Information, Admin registration, Review, or Completion functionality.

## Authentication UI/UX Milestone - Stages 2.3–2.5: Complete Admin Setup Wizard

### Implementation and transaction guarantees

- Completed the five-step first-run flow: Welcome, Clinic Information, Administrator Account, Review, and Completion. The existing theme service and Light/Dark/System resource dictionaries remain the theme source. The wizard uses the shared rounded input and Goldi button styles, Segoe UI typography, and the existing progress indicator.
- Clinic Information reads the existing `Clinic.Name`, `Clinic.Address`, `Clinic.ContactNumber`, and `Clinic.Email` values, falling back to the existing defaults. It retains edits while navigating, trims values, and applies the existing 2,000-character setting limit. No clinic values are persisted by Next/Back. Existing clinic-field conventions do not require a non-empty value or impose additional email/phone syntax rules, so this wizard does not invent those rules. No LogoPath or new setting key is added.
- The administrator form retains the established username rules (trimmed, required, at most 100 characters) and password rules (12–1,024 characters plus exact confirmation). It uses the existing username normalizer and `PasswordHasher` PBKDF2 implementation. Plaintext password values are read from masked PasswordBoxes and are not stored in the ViewModel or shown in Review. The draft contains a hash only. The repository still forces the initial account to active Admin.
- The Review step displays clinic values and administrator username only. The account is not created before confirmation. Final confirmation creates the Admin, updates the four existing clinic settings, creates the corresponding settings audit entries attributed to that Admin, removes the setup reservation, and commits all of these changes in the existing SQLite immediate write transaction. The transaction validates reservation ownership and expiry, rechecks that there are no staff rows, and validates the exact clinic setting set before inserting. Any persistence error rolls the entire transaction back; a failed audit-trigger test confirms that the Admin, settings, and reservation state all roll back and the same owner can retry.
- Successful commit advances to Completion and offers Continue to Login. Closing the completion window also routes startup to Login. A competing process that completes setup causes the open wizard to close toward Login; an expired/lost owner cannot proceed. `HasAnyStaffAsync()` remains the startup gate, and Stage 2.1's 15-minute lease, five-minute renewal, owner checks, immediate transaction, and crash recovery mechanism are preserved.
- The final submission is guarded against duplicate activation. Cancel is disabled and the close-button path is deferred while a setup operation is active, preventing reservation release from racing the atomic commit.

### Files changed in this stage

- `MaternityManagementSystem/Views/AdminSetupWindow.xaml` and `.xaml.cs` — Clinic, Admin, Review, and Completion UI, password handoff, completion routing, and shared styling.
- `MaternityManagementSystem/ViewModels/AdminSetupWizardViewModel.cs` — field retention, step validation/navigation, draft hashing, single final submission, unavailable/completed state.
- `MaternityManagementSystem/App.xaml.cs` — load existing clinic values after reservation acquisition and continue to Login if the modal is closed after successful completion.
- `MaternityManagementSystem/Repositories/SystemSettingRepository.cs` — read the four existing clinic values with existing defaults as fallback.
- `MaternityManagementSystem/Services/SystemSettingService.cs` — shared validation for the exact existing first-run clinic setting set, without adding new validation policy.
- `MaternityManagementSystem/Repositories/StaffRepository.cs` and `Services/FirstAdminSetupService.cs` — persist Admin, clinic values, audit entries, and reservation consumption under the existing immediate transaction.
- `MaternityManagementSystem.Tests/AdminSetupWizardViewModelTests.cs`, `FirstAdminSetupServiceTests.cs`, and `SystemSettingServiceTests.cs` — navigation/state, account validation, final routing/hash verification, clinic profile defaults, atomic writes, audit attribution, and rollback coverage.
- `DEVELOPMENT_PROGRESS.md`.

### Verification

- Checkpoint A full solution build: passed with 0 warnings and 0 errors; focused wizard/settings tests passed (25/25).
- Final full solution build: passed with 0 warnings and 0 errors. WPF XAML and resource references compiled.
- Focused wizard, first-admin reservation, staff repository, settings, authentication, Login, and theme tests: passed (55/55).
- Full solution tests: 348 passed, 3 failed, 0 skipped (351 total). The same three previously documented environment-specific UniSMS secure-storage tests failed: `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`. All fail with `IOException: The UniSMS API key could not be securely stored` from `UniSmsCredentialService.SaveApiKeyAsync`; the existing Stage 2.2 baseline was 341 passed and those same 3 failed (344 total). No new test failures were observed.
- `git diff --check`: passed. The persistence tests use isolated temporary SQLite databases. No app launch, migration, production database access, SMS operation, or credential/secret change occurred.

### Remaining manual verification and limitations

- No WPF app launch or manual UI test was performed because startup applies database migrations. Review the five-step layout, clipping/scrolling at target display scaling, Light/Dark/System themes, focus order and Enter behavior, masked password fields, validation/error feedback, Back/Next/Cancel/window-close behavior, and completion into Login using an isolated test database.
- Cross-process runtime validation remains deferred until published application testing on a separate device with an isolated database. Verify lease renewal, crash expiry/recovery, and a second process observing completion. Do not use production clinic data.

**Stage boundary:** Stages 2.3–2.5 are implemented and automated verification is complete. Await user review; do not start another stage without approval.

## Backup & Restore — Stage 1 Audit Only

### Preflight

- Read `AGENTS.md` and this progress log. The repository is at branch `master`, HEAD `2c9129f591e2dd97178211c726782a337a8eff40`; staged paths: 0; modified tracked paths: 80; untracked paths: 20. This matches the previous checkpoint's intentionally dirty worktree. All accumulated changes were preserved.
- This was a static audit and documentation update only. No application code or XAML was changed, no backup/restore operation was invoked, and no production database was opened. No build or tests were run for this audit.

### Existing backup path and verified behavior

- `DashboardWindow.ShowSystemSettings()` checks `AuthorizationService.CanManageSystemSettings` before creating the settings view. It supplies `DatabaseBackupService` to `SystemSettingsViewModel`. The service independently calls `EnsureAdminAsync()`, which revalidates the authenticated staff record, active state, role, and security stamp. The service is therefore not relying only on hiding the UI from non-Admins.
- `SystemSettingsView` opens a folder picker, then calls `SystemSettingsViewModel.CreateDatabaseBackupAsync()`. The ViewModel prevents duplicate requests, shows progress/success/failure/cancel text, and resets its busy flag in `finally`. The current button path does not pass a cancellation token, so cancellation is available to callers of the service/ViewModel API but is not offered in this UI.
- `DatabaseBackupService` opens the configured `ClinicDbContext` and calls `SqliteConnection.BackupDatabase`; it does not copy the live `.db` file. The default database path is `%LOCALAPPDATA%\Golddie\clinic.db`. No explicit SQLite `journal_mode` setting was found. Using SQLite's backup API is the right live-database mechanism and avoids manually omitting a WAL file; however, this audit did not exercise a WAL database or concurrent writes, so those runtime conditions remain unverified.
- The service creates a uniquely named hidden temporary `.tmp` file in the selected destination folder, checks that the result exists and is non-empty, runs `PRAGMA integrity_check` and `PRAGMA foreign_key_check`, and only then moves it to `Golddie_Backup_<UTC timestamp>_<GUID>.db`. Normal exceptions attempt to remove the temporary file; a process or machine crash can still leave a hidden temporary file. The generated final name is unique and the service does not replace an existing user file.
- SQLite backup copies the database as a whole, including its schema, migration history, and rows for patients, pregnancies, prenatal visits, vital signs, laboratory results, appointments, staff, audit logs, system settings, reminders, and record versions. Separate files such as the DPAPI-protected UniSMS credential are outside the database backup. The database backup is not encrypted by this service; the UI only advises Admins to select an approved secure folder.
- The timestamp identifies a UTC time and the GUID distinguishes files. No app/schema version manifest or backup catalog is created. The success UI reports the filename only. Backup creation is not recorded in the application audit log. The service converts ordinary failures to a generic `IOException` without retaining/logging the underlying exception, which protects details in the UI but limits diagnosis. `BackupDatabase` is synchronous inside the async service call, so it can occupy the WPF dispatcher while copying; responsiveness and SQLite writer contention were not measured.
- Backup validation establishes SQLite page integrity and no reported foreign-key violations. It does not verify that a source or selected file has the expected Goldi schema, required tables, or a migration history compatible with the running application. No explicit precondition verifies the source database file/schema before opening it. A structurally valid SQLite file is therefore not, by these two PRAGMAs alone, proven to be a usable Goldi backup.

### Restore audit and risks

- No restore service, ViewModel command, dialog, or UI was found. Restore is not implemented, so there is currently no restore-specific authorization, path handling, selected-file validation, safety backup, audit entry, connection shutdown, sidecar cleanup, recovery, or post-restore routing to assess as working behavior.
- Goldi applies EF Core migrations during `App.OnStartup` before showing Login. Startup also has a special staged username-normalization/backfill path before it applies remaining migrations. Consequently, a future restore cannot safely replace the database from the live settings view and assume the current process will seamlessly reload it. It must coordinate application shutdown and active reminder/database work, restore from a fully closed state, then account for startup migrations and recover the safety copy if migration or post-restore validation fails.
- No explicit WAL mode is configured in the inspected connection setup, but restore still needs to handle `clinic.db-wal` and `clinic.db-shm` safely in case journal mode or another connection has created them. They must never be removed or left paired with a replaced database while any connection can still use them. Existing contexts are short-lived, while the reminder worker uses the database during the application lifetime; no restore lifecycle currently stops and drains it.
- Backup files contain sensitive maternity and patient information plus staff identity/password hashes and audit history. Admin authorization protects creation inside Goldi, not later access to an exported file. File encryption, ACL enforcement, retention, and secure transfer are not provided by the current backup service. The UI warning is advisory. Because Restore does not exist, arbitrary-file selection/replacement is not an existing behavior; a future picker must still validate the file contents and canonical path rather than trusting a `.db` extension.
- Audit records are not written for backup. There are no restore audit records because restore is absent. Decide whether future audit entries should record actor, timestamp, operation result, source filename, and safety-backup location without storing patient details or exposing full paths unnecessarily.

### Existing test/documentation evidence

- `DatabaseBackupServiceTests` contains three tests: Admin creates a timestamped backup containing test data and passing integrity/foreign-key checks; a Nurse is rejected without creating a file; and a missing destination returns a generic failure without leaving a final file. These use isolated temporary SQLite databases/directories.
- No test covers WAL or concurrent writes, uncommitted transactions, missing/incorrect source schema, cancellation, crash-left temporary files, settings ViewModel state, an attempted restore, incompatible migration history, replacement/rollback, or startup after restore. No restore tests exist because there is no restore implementation.
- The prior progress entry records that the Admin backup workflow was manually verified in the WPF application. That is historical project documentation; this audit did not launch Goldi or repeat that check.

### Recommended implementation batches after approval

1. **Backup hardening and characterization:** add isolated tests for a missing/invalid source database, concurrent reads/writes and WAL mode, cancellation/cleanup behavior, and UI busy/error feedback. Consider moving the synchronous SQLite backup work off the dispatcher and preserving internal diagnostic details in a safe logging channel. Verify the source has the expected Goldi schema before declaring success.
2. **Read-only restore inspection:** add a restore candidate model/service that opens the selected file read-only, validates `integrity_check`, `foreign_key_check`, required Goldi tables, and recognized `__EFMigrationsHistory` state; reject unknown/newer/incompatible schemas before touching the active database. Show path/name, file size, backup timestamp when known, and schema/migration compatibility. Do not infer compatibility from filename alone.
3. **Confirmation and safety copy:** keep the operation Admin-only; show a clear irreversible replacement warning; require explicit confirmation; create and validate a safety backup of the current live database before replacement. Make both selected backup and safety-copy paths visible enough for recovery, and document that separate DPAPI credentials are not restored with the database.
4. **Quiesced restore and recovery:** stop accepting work, stop/drain the reminder worker, close windows and database contexts, and perform replacement only after the application exits or through a small controlled maintenance/restart process. Stage the validated candidate beside the live database, handle WAL/SHM only after all connections are closed, use a recoverable replacement sequence, and retain the safety copy until the restored database passes integrity/schema checks. On any interruption or failed check, restore the safety copy and report recovery status.
5. **Startup, migration, and audit verification:** restart through the existing startup migration path only after the file replacement is durable. Confirm migration compatibility and successful post-migration integrity before showing Login; on migration failure, recover the safety backup before normal startup. Record authorized restore outcomes in the audit log without logging clinical payloads. Add isolated tests for every failure point and manual restart/recovery checks against disposable data.

### Relevant files and verification plan

- Existing backup: `Services/DatabaseBackupService.cs`, `ViewModels/SystemSettingsViewModel.cs`, `Views/SystemSettingsView.xaml`, `Views/SystemSettingsView.xaml.cs`, `DashboardWindow.xaml.cs`, `Services/AuthorizationService.cs`, `Data/ClinicDbContext.cs`, `Data/ClinicDbContextFactory.cs`, and `MaternityManagementSystem.Tests/DatabaseBackupServiceTests.cs`.
- Startup/migrations and shutdown coordination: `App.xaml.cs`, `Services/AppointmentSmsReminderWorker.cs`, plus the context factory and any future restore-specific coordinator. No restore files currently exist.
- After implementation approval, run focused backup/restore and authorization tests, full solution build/test, and `git diff --check`. Use temporary isolated databases only. Manually verify backup file placement and permissions, user warning/confirmation, restore success and recovery after injected failure, record counts across clinical/staff/audit tables, restart and migrations, and non-Admin denial. Never point manual checks at production data.

**Audit verdict: FAIL for end-to-end Backup & Restore.** Backup creation uses SQLite's supported backup API and has basic integrity/foreign-key validation and Admin authorization, but restore functionality is absent. Backup security at rest, schema compatibility validation, runtime WAL/concurrency behavior, and UI responsiveness also need verification or follow-up. Stop at this audit and wait for approval before implementation.

## Backup & Restore Stage 1 — Backup Hardening

### Implemented

- Preserved the existing Admin-only settings workflow, folder selection, SQLite `BackupDatabase` mechanism, destination folder choice, timestamp/GUID `.db` filename format, temporary-file approach, integrity check, foreign-key check, and generic failure feedback.
- Moved the synchronous SQLite connection, backup, validation, migration inspection, and file finalization work onto a worker thread. SQLite connections are created, used, and disposed on that worker. Existing progress text and busy/disabled button behavior remain; there is no invented percentage. The ViewModel duplicate-call guard remains, and the service also rejects a second request on the same service instance.
- Added a Goldi schema check against the current EF model's mapped tables and require a populated `__EFMigrationsHistory` table before a backup is accepted. `integrity_check` alone is no longer treated as proof that the file is a usable Goldi database.
- Kept the raw `.db` artifact backward-compatible and added a separate `<backup-file>.manifest.json` sidecar. Manifest format version 1 records product (`Goldi`), provider (`SQLite`), backup filename and UTC time, assembly informational version (with assembly version fallback), and the migration IDs/ProductVersion values read from the completed SQLite snapshot. Future restore logic must independently validate the embedded database/history and compare it with the manifest and installed migrations; the JSON sidecar is not a signed trust boundary.
- The JSON manifest is written to a unique temporary file and finalized beside the `.db`. Normal failure/cancellation paths clean temporary files. If the valid database file is finalized but the sidecar cannot be finalized, Goldi preserves the usable `.db`, writes an audit outcome warning when possible, and tells the Admin that the compatibility metadata is unavailable. A process crash in the narrow interval between the two final moves can leave a valid `.db` without a sidecar; future restore validation can inspect its embedded migration history.
- After final file creation and validation, the service writes an audit row using the existing audit table and authenticated Admin session: action `BackupCreated`, entity type `DatabaseBackup`, actor staff ID/username, timestamp, generated filename, and success or metadata-warning outcome. It does not include patient data, full destination paths, or secrets. Audit and filesystem operations cannot share one transaction: if audit persistence fails, Goldi preserves the validated backup and reports that it exists but could not be audited. The underlying exception remains available to diagnostic callers. No new logging framework was added.
- Updated the settings card to state explicitly that Goldi backup files are not encrypted and must be stored in an encrypted, access-controlled clinic-approved location.
- Encryption was deliberately deferred. The existing UniSMS DPAPI `CurrentUser` storage is a credential-specific, Windows-user-bound mechanism and is not a safe portable encryption key for database backups. Choosing portable recovery, device/user binding, key custody, and loss recovery requires a clinic key-management decision. No key, password prompt, encryption dependency, or false recovery promise was introduced; existing plaintext `.db` backups remain readable.

### Files changed

- `MaternityManagementSystem/Services/DatabaseBackupService.cs` — background backup execution, per-instance duplicate guard, Goldi schema/migration checks, JSON manifest, finalization and audit handling.
- `MaternityManagementSystem/Models/DatabaseBackupManifest.cs` — manifest and migration metadata records.
- `MaternityManagementSystem/Services/AuthorizationService.cs` — read-only access to the current session principal for audit attribution; authorization rules are unchanged.
- `MaternityManagementSystem/ViewModels/SystemSettingsViewModel.cs` — user-facing status for concurrent request, metadata warning, and audit failure while preserving existing generic failure handling.
- `MaternityManagementSystem/Views/SystemSettingsView.xaml` — explicit unencrypted-backup warning.
- `MaternityManagementSystem.Tests/DatabaseBackupServiceTests.cs` — WAL snapshot, manifest/migration values, unique names, invalid Goldi schema, foreign-key rejection, cancellation cleanup, and audit success/failure coverage.
- `MaternityManagementSystem.Tests/SystemSettingsViewModelTests.cs` — duplicate request guard and busy-state coverage using a temporary database/destination.
- `DEVELOPMENT_PROGRESS.md`.

No EF migration, model/schema change, restore capability, production database operation, or credential/SMS operation was added.

### Verification results

- Full solution build: passed, 0 warnings and 0 errors. WPF XAML compiled.
- Focused backup, settings ViewModel, and authorization tests: 29 passed, 0 failed, 0 skipped. The backup tests use isolated temporary SQLite databases and synthetic records. The WAL test confirms committed data in a WAL-mode database appears in the backup; concurrent live writes were not exercised.
- Full solution tests: 353 passed, 3 failed, 0 skipped (356 total). The same existing environment-specific UniSMS secure-storage tests failed: `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`. They each throw `IOException: The UniSMS API key could not be securely stored` from `UniSmsCredentialService.SaveApiKeyAsync`. The preceding baseline was 348 passed with the same 3 failures (351 total); this stage added five passing tests and no new failures.
- `git diff --check`: passed (line-ending normalization notices only).
- No WPF application launch or manual backup operation was performed in this stage. The progress log's previous manual verification entry applies only to the earlier backup implementation.

### Remaining concerns and manual verification

- Backup files remain plaintext. The Admin-selected folder's access controls and encryption are outside Goldi's enforcement. Obtain an explicit key-management decision before implementing backup encryption.
- The manifest and `.db` are two filesystem artifacts and cannot be atomically committed together. Normal sidecar failures are surfaced and audited as warnings where possible; crash recovery may leave a `.db` without a sidecar. The embedded EF migration history is the fallback source for future inspection.
- The backup API call is synchronous but now runs off the WPF dispatcher. Cancellation is checked before work, after SQLite copy, and before finalization; SQLite's synchronous copy itself cannot be interrupted mid-call. The current UI has no Cancel button. Temporary cleanup is verified for ordinary failure and pre-copy cancellation; a process/power failure may leave hidden temporary files.
- WAL-mode committed-state behavior is automated-tested. Concurrent writes, long-running backup responsiveness under a large clinic-sized database, and filesystem permission behavior still need manual verification with disposable data.
- For manual verification, use an isolated test database and a non-production destination: check the busy indicator/responsive UI, create two uniquely named backups and sidecars, inspect version/migration metadata, confirm the unencrypted warning, verify Admin attribution in the audit log, and exercise an injected failure. Do not use production clinic data or perform restore.
- Future Restore work must validate the actual SQLite file and migration history against the sidecar and installed migration set, create a safety backup, quiesce/close Goldi and reminder/database connections, handle WAL/SHM only after closure, recover safely from replacement or startup migration failure, and audit the outcome. Restore remains unimplemented and requires separate approval.

**Stage boundary:** Backup hardening is implemented and automated verification is complete. Encryption key management and manual runtime checks remain open. Do not implement Restore until explicitly approved.

## Backup & Restore Stage 2.1 — Restore Validation Engine

### Implemented behavior

- Added `DatabaseBackupValidationService` and `DatabaseBackupValidationResult`. Validation returns a status, a concise non-clinical diagnostic, and safe package metadata (file name, backup timestamp, application version, and applied migration count); callers do not receive patient rows or database entities.
- The service preserves the existing Admin authorization boundary by calling `AuthorizationService.EnsureAdminAsync()` before inspecting the selection. No UI integration, restore command, replacement, safety copy, restore audit, or schema/migration change was added.
- The selected path is canonicalized and must have a `.db` extension. The service locates only the sidecar at `<selected full path>.manifest.json`; it does not accept a path from manifest content. The manifest filename must exactly match the selected database's base filename.
- Manifest format `1`, product `Goldi`, provider `SQLite`, UTC backup time, application-version metadata, migration-history flag, and a nonempty, well-formed migration list are required. Missing required metadata is `IncompleteBackupPackage`; malformed JSON, invalid metadata, and a manifest/database history mismatch have distinct outcomes. Unsupported manifest formats and incompatible product/provider values are rejected.
- The database opens with SQLite `ReadOnly` mode and connection pooling disabled. Validation runs `PRAGMA integrity_check` and `PRAGMA foreign_key_check`, reads the migration history, and checks expected tables, columns, and named indexes against the EF target model for the last recorded installed migration. It does not call EF migration or update APIs and does not write to the selected `.db` or manifest.
- Compatibility uses the installed EF migration set as the authority. An older database is eligible only when its nonempty history is an exact prefix of installed Goldi migrations, its migration identifiers and product versions are well formed, its manifest history exactly matches the embedded history, and its recorded target-model structures are present. Unknown, gapped, malformed, duplicate, or future migration states are rejected. Application version is descriptive metadata; it is not used as a substitute for schema compatibility. The existing startup-specific username-normalization migration flow remains outside validation and is not run against the candidate.
- Result statuses distinguish eligible, missing/empty/wrong-type file, missing/malformed/incomplete/mismatched manifest, unsupported package format, incompatible product/provider version, invalid SQLite, integrity failure, foreign-key failure, missing/malformed Goldi structures, incompatible migration state, and access/I/O failure.

### Files changed

- `MaternityManagementSystem/Models/DatabaseBackupValidationResult.cs` (new result and status types)
- `MaternityManagementSystem/Services/DatabaseBackupValidationService.cs` (new Admin-authorized, read-only validation service)
- `MaternityManagementSystem.Tests/DatabaseBackupValidationServiceTests.cs` (new isolated synthetic-package coverage)
- `DEVELOPMENT_PROGRESS.md`

The existing accumulated changes in the backup service, manifest, tests, and other files were preserved. No restore operation or production database access occurred.

### Verification

- Focused backup creation and restore-validation tests: **30 passed, 0 failed, 0 skipped** (7 existing backup tests and 23 new validation tests). Test databases and package files were created in unique temporary directories and cleaned by the fixtures.
- Solution build: **passed, 0 warnings, 0 errors**.
- Full solution tests: **376 passed, 3 failed, 0 skipped** (379 total). The three failures are the previously documented `UniSmsCredentialServiceTests` secure-storage cases; each throws `IOException` while storing the API key in `UniSmsCredentialService.SaveApiKeyAsync`. No new failures were observed; the previous full-suite checkpoint had the same three environment-specific failures.
- `git diff --check`: passed. Git emitted line-ending normalization notices only.
- Automated tests cover eligible current and older-prefix packages; missing/empty/wrong-extension files and manifest; malformed, incomplete, mismatched, and unsupported manifests; invalid SQLite; a corrupt database page; foreign-key violations; missing migration history, tables, columns, and indexes; future and malformed migration identifiers; file access failure; and unchanged SHA-256 hashes for the selected database and manifest. Valid synthetic packages also exercise expected migration-target foreign-key definitions.
- The older-prefix test applies the initial EF migration only to a disposable temporary database. No migration was run against the selected candidate by the validation service, and no production database was opened.
- Manual WPF, filesystem ACL, large-file performance, and real backup-device checks were not performed. No application launch, PDF/SMS/credential action, or actual restore was performed.

### Limitations and Stage 2.2 dependencies

- The existing JSON sidecar is not signed or authenticated. Validation detects internal mismatch with the embedded database but cannot prove who created either file or detect a coordinated rewrite of both. Backup encryption/key custody remains unresolved from Stage 1.
- Eligibility means the candidate's recorded schema is an installed migration prefix with the expected target-model tables, columns, and indexes. It does not apply migrations, prove migration code will complete successfully on clinic data, or verify a post-migration database. Restore must still stage/recover safely and perform its own post-operation checks.
- No maximum package size or validation time limit is imposed. SQLite integrity checks on a very large selected file may take noticeable time. SQLite's synchronous PRAGMA calls run on a worker thread but are not interrupted mid-query by cancellation.
- Stage 2.2 may add an Admin-facing file picker and display these result statuses/messages. It must not treat `Eligible` as authorization to replace the active database; replacement, safety backup, connection shutdown, WAL/SHM handling, restart, migration recovery, and restore audit remain later separately scoped work.

**Stage 2.1 verdict: PASS WITH CONCERNS.** Automated validation and solution build passed; manifest authenticity, scale limits, and manual runtime behavior remain unverified. Stop here and await explicit approval before Stage 2.2.

## Goldi — Stage 2.2: Database Maintenance Coordination

### Architecture investigation and production access inventory

- The active database path is `%LOCALAPPDATA%\\Golddie\\clinic.db`, configured by `ClinicDbContext.OnConfiguring`. The context now disables SQLite connection pooling (`Pooling=false`). No production `journal_mode` is explicitly set; SQLite's configured/default mode is inspected while a maintenance lease is held rather than changed.
- `ClinicDbContextFactory.CreateDbContext[Async]` and all repository/service fallback calls to `new ClinicDbContext()` pass through the context's public parameterless constructor. The constructor now acquires a lease from the single static `DatabaseMaintenanceCoordinator.Shared`; the options constructors are internal and exist for isolated tests. The inspected direct construction sites are `App.InitializeDatabaseAsync`, the fallback constructors in `PatientRepository`, `VitalSignRepository`, `SystemSettingRepository`, `StaffRepository`, `RecordVersionRepository`, `PrenatalVisitRepository`, `PregnancyRepository`, `LaboratoryResultRepository`, `AuditLogRepository`, `AppointmentSmsReminderRepository`, and `AppointmentRepository`, plus `SystemSettingInitializer` and `DatabaseBackupService` (snapshot and audit contexts). Their context lifetime holds the lease until EF disposes its connection.
- The `AppointmentSmsReminderWorker` runs each dispatch cycle under a root operation lease; its contexts take nested leases. It waits during maintenance, retries after release, and stops on shutdown or a stale recovery marker. This holds the worker out for its full dispatch cycle, including provider work; tests use a synthetic dispatch callback and send no SMS.
- `DatabaseBackupValidationService` opens the selected backup through a raw read-only SQLite connection. It now holds the shared operation lease for the full validation. `DatabaseBackupService`'s raw destination SQLite connection is scoped inside a leased source `ClinicDbContext`; its later audit write uses a separately leased context. The coordinator's raw WAL inspection connection is available only under an acquired maintenance lease. No other production `SqliteConnection` construction was found.
- Startup calls `EnsureStartupAllowed` before database initialization and migrations. Context construction also rechecks admission, closing the race between the startup check and migration context creation. Shutdown marks the coordinator closed to new operations, cancels/stops the reminder worker, waits up to 30 seconds for maintenance and operation drain, and clears SQLite pools only if the coordinator reports a complete drain. It does not assume the existing five-second worker wait proves closure.

### Implemented coordinator and lifecycle

- Added one `DatabaseMaintenanceCoordinator.Shared` for production, with an operation registry (operation name, start time, process ID), an in-process admission gate, and a cross-process lock/marker pair in the Goldi local-data directory. The lock is shared while operations are active. Maintenance creates a unique marker first to stop new admissions, drains local leases, and then waits to open the lock exclusively so participating Goldi processes have drained too. Timeout/cancellation before acquisition removes the request marker and reopens admission; failure to remove it fails closed and requires operator review.
- A maintenance lease has an owner ID and single-release guard. Maintenance cannot be acquired from inside the caller's active operation. `GetDiagnostics`, drain waits, and maintenance-release waits expose current state and outstanding operation metadata. Simultaneous maintenance requests are rejected by the marker's `CreateNew` operation.
- Context disposal closes the EF context/connection before releasing its lease. Production pooling is disabled, and `SqliteConnection.ClearAllPools()` is called after successful exclusive acquisition and after a confirmed application shutdown drain. There is no guarantee that an unrelated process or an older Goldi build that does not participate in this protocol has closed its SQLite connection.
- The configured database journal mode is not changed. Under maintenance, the coordinator can inspect the mode and, only for WAL, issue `PRAGMA wal_checkpoint(TRUNCATE)`. It reports whether `-wal` and `-shm` remain and never deletes them. WAL checkpoint/sidecar behavior was exercised on a synthetic WAL database. A future replacement procedure must still verify all connections are closed and handle any sidecars; this stage does not replace database files.
- A stale `clinic.db.maintenance.pending` marker blocks startup and new database work. Automatic marker recovery is intentionally absent because Stage 2.2 has no restore/recovery implementation. Stage 2.3 must define durable replacement phases, recovery/operator instructions, and when a marker can be removed safely.

### Files changed for Stage 2.2

- `MaternityManagementSystem/Data/DatabaseMaintenanceCoordinator.cs` (new coordinator, leases, diagnostics, cross-process marker/lock, shutdown gate, and WAL inspection/checkpoint helper)
- `MaternityManagementSystem/Data/ClinicDbContext.cs` (coordinated production construction/disposal; pooling disabled)
- `MaternityManagementSystem/Services/AppointmentSmsReminderWorker.cs` (pause, drain, resume, and shutdown behavior)
- `MaternityManagementSystem/Services/DatabaseBackupValidationService.cs` (coordinated read-only candidate validation)
- `MaternityManagementSystem/App.xaml.cs` (startup marker gate and shutdown drain)
- `MaternityManagementSystem.Tests/DatabaseMaintenanceCoordinatorTests.cs` (isolated coordinator, context, WAL, worker, and shutdown tests)
- `MaternityManagementSystem.Tests/AppointmentSmsReminderWorkerTests.cs` (temporary coordinator fixtures; tests never use the production coordination directory)
- `MaternityManagementSystem.Tests/DatabaseBackupValidationServiceTests.cs` (temporary coordinator injected for validation)
- `MaternityManagementSystem.Tests/TestClinicDbContextFactory.cs` (explicitly disables pooling for test connections)
- `MaternityManagementSystem/Properties/AssemblyInfo.cs` (limits test-only context construction through `InternalsVisibleTo`)
- `DEVELOPMENT_PROGRESS.md`

### Verification and limitations

- **Build:** `dotnet build MaternityManagementSystem.slnx --no-restore` passed with 0 warnings and 0 errors.
- **Focused tests:** coordinator, reminder worker, and backup-validation tests passed: 43 passed, 0 failed, 0 skipped. Coordinator/worker/validation fixtures used unique temporary directories and synthetic SQLite files. No test invoked a database restore or sent SMS.
- **Full tests:** `dotnet test MaternityManagementSystem.slnx --no-build --no-restore` completed with 390 passed, 3 failed, and 0 skipped (393 total). The same three previously documented `UniSmsCredentialServiceTests` failed with `IOException` while storing test API keys in this environment. No other failures were reported.
- **Diff check:** `git diff --check` passed (no whitespace errors).
- Automated tests verify simultaneous operation tracking, maintenance drain and admission closure, cancellation/timeout cleanup, competing maintenance, lease ownership/double release, exceptions, context close-before-release, disabled pooling, WAL checkpoint behavior without sidecar deletion, worker pause/resume, shutdown drain, stale-marker startup rejection, and separate coordinator instances.
- No manual WPF shutdown, multi-process contention, filesystem ACL/locking behavior, abrupt process termination, or clinic-sized workload was verified. Coordinator tests exercise the Windows file-sharing protocol in temporary directories only. The full suite's three UniSMS failures remain environment-specific and unrelated.
- The coordination boundary covers inspected Goldi database paths in this build. Code that opens SQLite directly outside these entry points, external SQLite tools, and an older/nonparticipating Goldi process can bypass the in-process protocol; Stage 2.3 must require a single participating Goldi instance and verify exclusive lock acquisition before any replacement. The coordinator does not provide restore recovery or startup migration recovery.

**Stage 2.2 verdict: PASS WITH CONCERNS.** The current Goldi access paths are coordinated, with pooling disabled and startup/shutdown gates in place. Stage 2.3 may begin against this prerequisite, but must keep replacement disabled unless exclusive cross-process acquisition and full drain are verified, and must implement the missing recovery protocol. Do not implement restore UI or replacement in this stage.

## Backup & Restore Stage 2.3-A — Hard-Bounded SQLite Validation

### Original limitation and selected interruption mechanism

- Stage 2.1 and the first Stage 2.3 implementation ran synchronous SQLite integrity and structure checks on a worker thread. A cancellation token alone could not stop an already-running synchronous SQLite command; `SqliteCommand.Cancel()` is documented by Microsoft.Data.Sqlite as a no-op. A caller-side timeout therefore did not prove that SQLite had stopped or released its file handle.
- Kept the in-process validation architecture. The installed Microsoft.Data.Sqlite 10.0.14 provider exposes its underlying `SqliteConnection.Handle`, and the installed SQLitePCLRaw 2.1.13 binding exposes `SQLitePCL.raw.sqlite3_interrupt(sqlite3)`. SQLite's documented `sqlite3_interrupt` API interrupts statements currently executing on that same connection. The validator now registers the linked timeout/caller cancellation token against the exact native handle used by integrity, foreign-key, migration-history and structure checks.
- A timeout is now an actual cancellation request into SQLite, not merely a deadline on the awaiting task. The validator awaits the synchronous SQLite work until it unwinds with SQLite's `SQLITE_INTERRUPT` result, translates that to `ValidationTimedOut` for an internal deadline, and disposes the registration, connection, and worker task before returning. Caller cancellation remains cancellation. Restore uses the same validation methods for initial candidate preflight, immediate candidate revalidation, safety-backup validation, prepared candidate verification, and post-activation verification; a non-eligible timeout result prevents replacement or causes the existing rollback path after activation.
- No child validation executable was added. Consequently worker start/crash/response protocol tests do not apply to this selected mechanism. It does not rely on an independently deployed executable and is available with the app's existing SQLite provider packages.

### Automated evidence and limits

- Added a deterministic active-statement test. A synthetic in-memory SQLite query signals from SQLite's progress handler while it is executing; the test cancels the registered token, then confirms the operation exits with SQLite error code 9 (`SQLITE_INTERRUPT`) within the test deadline.
- Added a package timeout test using a one-tick configured deadline. It confirms the distinct `ValidationTimedOut` result and obtains exclusive access to the backup file immediately after the validator returns, demonstrating connection/file-handle release. The database and manifest hashes are not changed by validation.
- Added a restore preflight timeout test confirming restore is rejected before maintenance/replacement and synthetic target data remains unchanged. The same bounded validator call is used for safety-backup and later-stage database checks.
- This mechanism bounds active SQLite virtual-machine work by SQLite's interrupt mechanism; it cannot preempt an operating-system filesystem call that itself is stalled, process termination, or machine failure. No arbitrary filesystem-stall behavior was simulated. File size and manifest limits remain the separate guard against excessive input.

### Files changed for Stage 2.3-A

- `MaternityManagementSystem/Services/DatabaseBackupValidationService.cs` — register native interruption on the exact SQLite handle and translate interruption into timeout/cancellation outcomes.
- `MaternityManagementSystem.Tests/DatabaseBackupValidationServiceTests.cs` — active SQLite interruption, timeout result, and handle-release tests.
- `MaternityManagementSystem.Tests/DatabaseRestoreServiceTests.cs` — confirm timed-out candidate validation rejects restore before replacement.
- `MaternityManagementSystem/Services/DatabaseRestoreService.cs` — safely reject a missing journal manifest during candidate verification, resolving the two reported nullable warnings.
- `DEVELOPMENT_PROGRESS.md`.

### Verification

- Focused validation tests: **25 passed, 0 failed, 0 skipped**.
- Focused restore and maintenance-coordination tests: **26 passed, 0 failed, 0 skipped**.
- Active SQLite interrupt test: **1 passed, 0 failed** independently.
- Solution build: **passed, 0 errors**. There are 2 `NU1900` warnings because NuGet vulnerability metadata could not be fetched from `api.nuget.org` in this environment. The prior 2 `CS8604` restore warnings were fixed by rejecting a missing journal manifest before validation.
- Full solution tests: **404 passed, 3 failed, 0 skipped** (407 total). The three failures are the known `UniSmsCredentialServiceTests` secure-storage cases throwing `IOException` while storing the test API key. They are unrelated to validation and no other test failed.
- `git diff --check`: passed (line-ending normalization notices only).
- No production database was accessed, no migrations were run against production, no application was launched, and no SMS was sent. Manual application verification was not performed.

**Stage boundary:** this corrective substage addresses the synchronous SQLite validation deadline only. It does not accept Stage 2.3, authorize restore UI work, or close the separate restore/recovery verification requirements.

## Backup & Restore Stage 2.3-B — Safe Restore Engine Verification

### Implemented restore lifecycle

The restore service remains an Admin-authorized service with an explicit target path; no restore UI was added. One service instance rejects a duplicate in-flight request. The shared maintenance coordinator also prevents another participating Goldi process from acquiring maintenance, drains local operation/context leases, waits for the cross-process shared-lock handles to close, holds an exclusive file handle, disables pooling for Goldi contexts, and clears SQLite pools after acquisition. A stale marker or unresolved recovery journal keeps Goldi database admission closed.

The durable journal is UTF-8 JSON at `<target>.restore.json`; each update is serialized to a unique sibling temp file, flushed to disk, then moved into place for the first write or installed with same-volume `File.Replace` for later writes. It contains the operation ID, target/candidate/manifest paths, SHA-256 fingerprints, embedded candidate manifest, safety/prepared/rollback/original/sidecar artifact paths, state, timestamps, actor metadata, authenticity/acknowledgement, audit events, and safe diagnostic. It contains no patient rows or secrets. Startup rejects journals over 1 MiB, malformed journals, invalid operation IDs, and paths that do not match the exact operation artifact naming rules; it preserves the journal and marker and returns `RecoveryRequired`.

The operation and crash behavior are:

1. **Request and preflight:** authorize Admin, canonicalize distinct `.db` paths, reject candidate sidecars, validate candidate/manifest, require an explicit acknowledgement for the current unsigned (`Unverified`) manifest, hash both files and verify they remain unchanged. A timeout, malformed or missing manifest, incompatible database, or size failure exits before replacement.
2. **MaintenanceAcquired:** create the durable pending marker, drain local and participating cross-process operations, acquire the exclusive coordination handle and clear pools. Persist the first journal before any database file operation. A process exit before the first journal leaves a stale marker without a journal; startup blocks and requires review.
3. **SafetyBackupCreating:** revalidate candidate under maintenance; inspect journal mode; issue `wal_checkpoint(TRUNCATE)` for WAL; reject a nonempty remaining WAL or a remaining rollback `-journal`; fingerprint the checkpointed active DB; create a unique independent safety snapshot using SQLite `BackupDatabase` into the target-volume artifact directory; write its generated manifest; validate it independently with the Stage 2.3-A bounded validator; hash it; persist `SafetyBackupVerified` and the safety fingerprint. Failure before replacement leaves the target’s clinical rows in place and never calls activation. Any partial safety files are retained for review.
4. **CandidatePrepared:** stream-copy candidate to a unique target-volume temp file, flush it, compare the candidate fingerprint, validate Goldi migration/schema/integrity/FKs, stream-copy the verified safety snapshot to an independent rollback candidate, and verify its hash. Persist `CandidatePrepared` before any activation work.
5. **ReplacementStarted:** persist the state, then move any remaining `-wal` and `-shm` sidecars to unique same-directory recovery names and persist `SidecarsArchived`. The WAL must already be empty after checkpoint; the service never deletes sidecars. Crash before `File.Replace` is recognized by the unchanged original fingerprint and startup verifies/retains it. An old rollback `-journal` causes an abort before this phase.
6. **Activation:** call Windows `File.Replace(prepared, target, replacedOriginal)` on same-volume paths. This is the activation boundary; ordinary copies are not used to replace the active file. Windows either completes or reports failure; a lock or filesystem failure leaves the durable journal, the original or replacement backup, and safety copy available. If a process exits after `File.Replace` but before `CandidateActivated` is journaled, startup sees `ReplacementStarted`, fingerprints the active file, then independently validates the candidate or rolls back from the verified safety copy.
7. **CandidateActivated / CandidateVerified:** validate the active DB with integrity, foreign-key, expected Goldi structures, installed EF migration prefix, and a coordinated Goldi context that only calls `CanConnect`/reads migrations; no migrations execute. Validation failure starts rollback. `CandidateVerified` is durable only after these checks pass.
8. **Completed / audit:** persist `Completed` only after verification. Audit events are written under maintenance; the journal remains the fallback if DB audit writing fails. Startup handles a process exit after audit commit but before its journal fingerprint by verifying the database and all operation-specific audit entries, then reuses those rows and records the final fingerprint.
9. **RollingBack / RolledBack:** persist `RollingBack` before activation of a safety-derived rollback candidate. Never finish a candidate restore from a journal already in `RollingBack`. If safety is already active, independently verify it; otherwise require the safety backup and rollback candidate fingerprints, then use `File.Replace` (or `File.Move` only if target is absent), retaining the displaced candidate as a failed-restore artifact. Mark `RolledBack` only after integrity/FK/schema/migration checks, safety hash comparison, and coordinated context open all pass. Failure or ambiguity persists `RecoveryRequired`, retains artifacts and marker, and blocks ordinary database access.

Startup maps `MaintenanceAcquired`, `SafetyBackupCreating`, `SafetyBackupVerified`, `CandidatePrepared`, and `ReplacementStarted` to “verify original if unchanged; otherwise inspect candidate/safety evidence.” For `CandidateActivated` and `CandidateVerified`, it accepts a validated candidate or runs rollback. For `RollingBack`, it resumes rollback or verifies an already-active safety image. `Completed`, `RolledBack`, and `AbortedBeforeReplacement` are independently rechecked before access is allowed. `RecoveryRequired`, malformed journals, unsafe paths, and ambiguous hashes never select a database automatically. `App.xaml.cs` invokes this gate before constructing the migration context or running startup EF migrations.

## Stage 2.4 — Admin Restore UI

- Added an Admin-facing restore card to System Settings. It selects a `.db` package, displays the selected filename, invokes the existing bounded `DatabaseBackupValidationService`, and displays validation status/message, authenticity state, manifest creation time and application version as claims, and the recorded migration count. Missing values remain unavailable rather than being treated as verified metadata. The validator reads the package/manifest without changing either and streams database validation rather than loading the database into memory.
- Only an eligible validation result enables the restore action. A distinct acknowledgement appears only for an eligible unsigned (`Unverified`) package and is reset whenever the selected backup is revalidated or changed. It explains that origin/authenticity cannot be cryptographically verified and does not claim to verify it. Invalid integrity, incompatible migration/database state, failed authenticity, file-access errors, missing/incomplete metadata, and validation timeout remain ineligible regardless of acknowledgement.
- Restore requires a separate Yes/No confirmation showing the filename, available metadata, validation outcome, unsigned-package warning when applicable, replacement consequence, and the engine's separate verified safety backup. Restore calls the existing `DatabaseRestoreService` against Goldi's configured database path; duplicate UI requests are prevented by busy state and the engine's own operation guard. The service itself repeats authorization and validation.
- System Settings navigation is already Admin-only. Validation and restore service entry points independently enforce Admin authorization, so hiding navigation is not the authorization boundary. Nurse/Midwife calls are rejected by those existing service checks.
- The service exposes no phase-progress callback, so the UI reports preparation and the safety-backup/maintenance/replacement/verification sequence without inventing percentage progress. UI cancellation is not offered. The engine honors cancellation only in safe pre-activation phases and switches to non-cancelled recovery/verification once replacement starts. Structured failures, rollback and recovery-required outcomes are shown distinctly; recovery-required text states that normal database operations are blocked pending resolution.
- Added focused pure-policy tests for invalid/incompatible/timed-out validation, unverified acknowledgement, failed validation/authenticity, required final confirmation, and busy-state duplicate prevention.

Verification:

- **Solution build:** succeeded with 0 errors. Two NU1900 warnings report that NuGet vulnerability metadata could not be reached in this environment; no compiler warnings remained.
- **Focused restore/validation/maintenance/authorization/workflow policy tests:** 95 passed, 0 failed, 0 skipped.
- **Full suite:** 440 passed, 3 failed, 0 skipped (443 total). All three failures are existing `UniSmsCredentialServiceTests` cases; API-key secure storage throws `IOException` in this environment. They are unrelated to Stage 2.4.
- **Diff check:** `git diff --check` passed; Git emitted only existing line-ending normalization notices.
- **Manual WPF verification:** not performed. Verify Admin/Nurse access, file-dialog cancellation and inaccessible files, Light/Dark rendering, metadata wording, deliberate unsigned acknowledgement, final confirmation, and restore success/failure/recovery messaging using a synthetic test database before operational use. Goldi was not launched; no clinic database or migrations were touched.
- **Known limitation:** because restore service progress callbacks do not exist, intermediate phases are communicated as a sequence rather than live phase updates. The UI does not offer cancellation at any restore phase.

### Limits, WAL and authenticity

- `DatabaseBackupValidationOptions` defaults: maximum database file **2 GiB**, manifest **1 MiB**, SQLite/package validation **5 minutes**. `DatabaseRestoreOptions` maintenance acquisition default is **2 minutes**. Recovery journal limit is **1 MiB**. The database cap prevents unbounded reads and multi-copy disk growth; 1 MiB is ample for migration metadata; 5 minutes is a configurable operational ceiling, not a clinic-measured benchmark. Clinic-sized data and hardware must be measured before these defaults are treated as final.
- The preflight checks database and manifest size before SQLite validation. Restore estimates peak disk space as **three target-sized copies + one candidate-sized copy + 32 MiB overhead**, covering safety backup, rollback copy, `File.Replace` original backup, prepared candidate, and metadata. It aborts before replacement if the target volume reports less free space. Filesystem calls themselves cannot be preempted if the OS/storage stalls; cancellation is honored in safe pre-activation phases. The post-activation phase uses non-cancelled tokens and must verify or recover.
- Stage 2.3-A uses public `SqliteConnection.Handle` plus SQLitePCLRaw 2.1.13 `sqlite3_interrupt` registered against the actual connection executing each synchronous SQLite operation. The validator waits for that operation to unwind and disposes the connection before returning `ValidationTimedOut`; active-query interruption is tested with SQLite's progress handler and the native `SQLITE_INTERRUPT` result. The same methods cover candidate preflight, safety-backup package validation, prepared candidate, active restored DB, and rollback verification. OS-level stuck file open/read/write calls are outside SQLite's interruption guarantee.
- No signing key is implemented. Goldi's current unsigned sidecar reports `Unverified`; the service rejects it unless the authenticated Admin caller sets the explicit acknowledgement option. `Failed` is rejected. `Verified` is not currently emitted because there is no signing system. Portable key custody, backup transfer, and key-loss recovery remain a product decision; DPAPI CurrentUser and a same-folder hash are not treated as signatures.
- WAL mode is inspected and checkpointed, not changed. All participating context leases drain before checkpoint/replacement. Pooling is disabled and pools are cleared after exclusive acquisition. WAL/SHM are moved only after connection drain and only after the WAL checkpoint; files are retained as recovery artifacts. A pre-existing rollback journal after SQLite opens/checkpoints is a safe abort condition. External SQLite tools or an older/nonparticipating process can still bypass Goldi's coordination protocol; the guarantee applies to current participating Goldi code paths, not arbitrary programs opening `clinic.db`.
- The journal and restore artifacts are protected by local filesystem access controls, not cryptographic authentication. A local administrator or process with direct write access can alter them. Any product deployment that permits concurrent direct SQLite access must add an OS-level operational restriction before restore UI use.

### Test evidence and remaining operational checks

- Synthetic restore fixtures now include staff, patient, appointment, pregnancy, prenatal visit, vital sign, laboratory result, system setting and audit rows. No test uses the production clinic DB or sends SMS.
- Deterministic injected failures cover safety creation/verification, candidate preparation, pre-activation/activation boundary, candidate verification, rollback activation/verification, and recovery-required preservation. Separate child processes are killed after persisted maintenance, safety, candidate preparation, replacement-start, sidecar archive, file activation before/after state write, candidate verification, completion, audit commit, rollback start, rollback activation, and rolled-back transitions; startup chooses only verified original/candidate/safety state or remains blocked.
- Boundary tests cover DB and manifest size just below, at, and above configured limits. Validation tests cover actual active-statement interruption, timeout result, file handle release, and unchanged package bytes. Restore tests cover timeout/oversize rejection, duplicate request rejection, WAL target, sidecars, malformed/missing package metadata, success, rollback and fail-closed recovery.
- Cross-process tests use a separate .NET process host and temp coordinator directories to verify active-operation drain, maintenance exclusion, one owner, process termination detection, stale markers, and timeout/admission behavior. These tests do not establish exclusion against software that ignores Goldi's lock protocol.
- Manual WPF startup/shutdown, actual filesystem ACL/lock behavior across clinic PCs, clinic-sized disk/performance limits, Windows power-loss behavior, and operational recovery procedures have not been manually verified. The audit journal is the fallback when the clinic DB is unavailable; a future Admin UI must present `RecoveryRequired` with safe operator instructions and must require explicit acknowledgement for unsigned backups.

Exact checkpoint verification:

- Solution build: **passed, 0 errors**. It reported 4 `NU1900` warning instances across restore/build output because NuGet could not retrieve vulnerability metadata from `https://api.nuget.org/v3/index.json`; the package sources/configuration were not weakened. No compiler nullable warnings remained.
- Focused validation tests: **27 passed, 0 failed, 0 skipped**.
- Focused restore tests: **38 passed, 0 failed, 0 skipped**.
- Focused maintenance coordinator and cross-process tests: **18 passed, 0 failed, 0 skipped**.
- Combined focused validation, restore, and coordinator suite: **83 passed, 0 failed, 0 skipped** (the focused commands were run separately against the same build).
- Full solution tests after the implementation fixes: **436 passed, 3 failed, 0 skipped** (439 total). The only failures were the three known `UniSmsCredentialServiceTests` secure-storage cases: `GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `RemoveApiKeyAsync_DeletesStoredCredential`. Each throws `IOException: The UniSMS API key could not be securely stored` in this environment. A full-suite run initially exposed a timeout in the cross-process maintenance test's 10-second child-process handshake under suite load; the test passed alone, and the handshake/exit allowance was raised to 30 seconds to accommodate its 15-second acquisition timeout. The rerun passed the maintenance test; no new test failures remained.
- Final solution build: **passed, 0 errors**, with 2 `NU1900` warnings from unavailable NuGet vulnerability metadata at `https://api.nuget.org/v3/index.json`.
- `git diff --check`: passed; Git printed line-ending normalization notices only.

No schema change, production database open/migration, application launch, or real SMS action was performed. Automated tests used isolated synthetic databases and temporary coordinator/restore directories; manual verification was not performed.

**Stage boundary:** this report audits and tests the service engine only. Do not implement the Admin Restore UI until this checkpoint and the remaining external-process/manual operational risks are accepted.

## Backup & Restore Stage 2.5 — Recovery Testing

### Initial audit

- The repository was on `master` at `2c9129f591e2dd97178211c726782a337a8eff40` before edits. The worktree already contained accumulated changes from earlier stages; no staged changes were present. Existing user changes were preserved.
- The restore suite already covered missing/malformed package manifests, candidate timeout rejection, safety snapshot creation/validation failure, preparation and activation fault points, rollback outcomes, duplicate in-process restore requests, and child-process termination at durable journal transitions. Startup tests covered malformed/unsafe journals, `RecoveryRequired`, and verified candidate completion after process termination.
- Validation-only tests covered corrupted SQLite pages, foreign-key violations, and future migration history, but restore-level rejection and target preservation were not asserted for those cases. The startup suite lacked a no-journal assertion and a deterministic safety-backup persistence failure case.
- Recovery intentionally retains a terminal journal and verifies it on later startup; completion is not based on deleting the journal. Existing maintenance tests already cover process contention, acquisition timeout, stale markers, process termination while holding maintenance, and blocked database admission.

### Added test coverage

- Added restore integration cases for an actually corrupted SQLite page, a foreign-key violation created with foreign-key enforcement disabled only on the isolated candidate connection, and an incompatible future migration history. Each candidate is rejected before a restore journal is created, and the original synthetic target patient remains present.
- Added a deterministic safety-backup persistence failure by obstructing the unique safety artifact path through the existing fault injector. Restore reports `Failed`/`AbortedBeforeReplacement`, preserves the original synthetic target data, and does not mark the coordinator as requiring recovery.
- Added the no-journal startup case and asserted startup allows access to the intact synthetic original database.
- Added startup recovery after child-process termination at activation, then removed the safety database and manifest and corrupted the active candidate. Startup returned `RecoveryRequired`, retained the journal, and blocked ordinary database admission rather than selecting an unverifiable image.
- Strengthened pre-activation fault cases to independently validate each retained safety package whenever one was created.
- Successful-restore coverage already checked the candidate-only patient marker and clinical tables/counts; existing child-process recovery coverage verifies the candidate before allowing access. No production implementation change was needed.

### Verification and limitations

- Solution build: **passed, 0 errors**. Two `NU1900` warnings reported that NuGet vulnerability metadata could not be fetched from `https://api.nuget.org/v3/index.json`.
- New isolated recovery tests: **6 passed, 0 failed**.
- Focused restore, validation, maintenance, and authorization tests: **97 passed, 0 failed, 0 skipped**.
- Full solution suite: **446 passed, 3 failed, 0 skipped** (449 total). The only failures are the three known `UniSmsCredentialServiceTests` secure-storage cases throwing `IOException: The UniSMS API key could not be securely stored`; no other failures occurred.
- `git diff --check`: run for this stage; see final verification report.
- No production code or schema changed. Automated tests used isolated temporary SQLite databases and coordinator directories; no clinic database was accessed, no production migrations were run, Goldi was not launched, and no SMS or credentials were used.
- Unsigned manifests remain authenticity-unverified. External SQLite tools or older Goldi instances can bypass the maintenance coordinator. Automated tests do not prove Windows power-loss/filesystem behavior, real clinic-sized storage/performance, or operational recovery on clinic hardware. Those require manual verification with synthetic data and documented operator procedures.

## Development checkpoint — SMS reminder configuration and Backup & Restore

### SMS Reminder Configuration Findings

The December 1, 2026 appointment reminder investigation confirmed the following operational result:

- Patient SMS consent was granted and **Appointment Reminders** was enabled.
- **Global SMS Notifications** was unchecked, preventing SMS dispatch while it remained disabled.
- After Global SMS Notifications was enabled, the existing reminder workflow processed the pending three-day advance reminder through its catch-up path.
- The resulting reminder status was `ProviderAccepted`. This records provider acceptance only; it does not independently confirm delivery to or receipt by the patient's handset.
- The existing catch-up mechanism worked for this scenario. No scheduling, reconciliation, dispatch, or UniSMS integration change was needed for this outcome.

#### Proposed future improvement — Conditional SMS configuration warning

**Location:** Settings → Notifications.

Show a theme-aware warning while Global SMS Notifications is disabled and at least one SMS-dependent feature is enabled. Explain that the dependent feature (including appointment reminders, when enabled) cannot currently send SMS. The warning should disappear automatically once the configuration is corrected, support Light and Dark themes, and never block normal clinic operations. This is a proposed UI improvement only; it is not implemented in this checkpoint. It must not change reminder scheduling, reconciliation, dispatch, or UniSMS integration.

### Backup & Restore implementation status

All six implementation stages are accepted as the current implementation baseline. The detailed historical stage records and their exact verification counts above remain the source of truth.

1. **Stage 1 — Backup Hardening:** Admin-authorized backup workflow using SQLite `BackupDatabase`; integrity and foreign-key checks; temporary-file creation and unique timestamped output; manifest metadata and audit logging. Backup files are currently unencrypted, and the UI explicitly warns Admins.
2. **Stage 2.1 — Restore Validation Engine:** Read-only package validation; manifest and migration-history compatibility checks; SQLite integrity, schema, and foreign-key validation; structured outcomes; no automatic migrations during validation.
3. **Stage 2.2 — Database Maintenance Coordination:** Coordinated database operation leases, maintenance admission and draining, cross-process lock, reminder-worker pause/resume, and WAL checkpoint handling.
4. **Stage 2.3 — Safe Restore Engine:** Candidate revalidation, independently validated safety backup, durable recovery journal, replacement and verified rollback workflow, startup recovery safeguards, and bounded SQLite interruption during validation.
5. **Stage 2.4 — Admin Restore UI:** Admin-only restore flow with backup selection and metadata inspection, validation results, explicit acknowledgement for unsigned backup authenticity, final replacement confirmation, and recovery-required messaging.
6. **Stage 2.5 — Recovery Testing:** Corrupt database and foreign-key failure tests, incompatible migration tests, safety-backup persistence failure, startup recovery and interrupted-restore tests, and preservation of the original target in pre-activation failures.

#### Verification record

The latest documented Stage 2.5 verification remains: solution build passed with 0 errors and 2 `NU1900` warnings; focused restore, validation, maintenance, and authorization tests passed **97/97**; the full suite reported **446 passed, 3 failed, 0 skipped (449 total)**. The three failures are the known UniSMS secure-storage tests throwing `IOException` while saving the test API key. Stage 2.5 `git diff --check` passed. These are recorded historical results; no build or test was run for this documentation checkpoint.

Earlier stage-specific verification results are retained in their original sections above without recalculation. The accepted automated implementation does not close the following operational concerns:

- Backup files are unencrypted, and backup manifests are unsigned; their authenticity is not cryptographically verified. Encryption and portable recovery-key management remain deferred.
- External SQLite tools and older/nonparticipating Goldi processes can bypass the maintenance coordinator.
- Windows power-loss behavior, clinic-sized performance/storage needs, filesystem behavior on clinic machines, and operational recovery procedures still require manual verification.
- Admin Restore UI implementation is accepted, but its manual WPF verification and second-device operational testing remain outstanding.
- Synthetic restore test databases and documentation remain in the isolated temporary environment `%TEMP%\GoldiSyntheticRestoreTest\`; do not move, regenerate, or delete them as part of this checkpoint.

No application code, XAML, services, repositories, database schemas, or tests were changed for this checkpoint. No migration was run, production database or credentials were accessed, SMS was sent, or synthetic restore data was modified.

## Completed Goldi UI Refinement — Stages 1–6

- Extended the existing shared semantic Light/Dark theme foundation and refined reusable button, ComboBox, TextBox, PasswordBox, DatePicker, and calendar styles.
- Applied rounded DataGrid containers across list screens and standardized list scrolling with anchored footer behavior.
- Updated visible application branding to Goldi.
- Improved navigation between Patient List and Patient Registration, including a return path to the list, and added search placeholder behavior.
- Corrected the shared CornerRadius resources to use strongly typed WPF `CornerRadius` values and added regression coverage.
- Updated the three dashboard charts' legends and tooltips for Light and Dark themes through the existing theme update path. Chart data, aggregations, and status meanings were preserved.
- Updated the generated database backup filename prefix from `Golddie_Backup_` to `Goldi_Backup_` and the manually triggered UniSMS test-message branding from `Golddie` to `Goldi`. These are intentional branding changes.
- No database schema changes or migrations were introduced. No production database was accessed, no SMS was sent, and no credentials or secrets were changed.

### Verification status

- **Latest known solution build:** succeeded with 0 errors and 2 `NU1900` warnings.
- **Latest focused dashboard/theme tests:** 23 passed, 0 failed, and 0 skipped.
- **Latest historical full-suite result:** 446 passed, 3 failed, and 0 skipped (449 total). The full suite has not been rerun against the exact accumulated Goldi UI refinement working tree.
- The three known failures are `UniSmsCredentialServiceTests.GetApiKeyForWorkerAsync_DoesNotRequireInteractiveSession`, `UniSmsCredentialServiceTests.SaveApiKeyAsync_StoresEncryptedKeyThatAdminCanRetrieve`, and `UniSmsCredentialServiceTests.RemoveApiKeyAsync_DeletesStoredCredential`. Each fails with an `IOException` while storing the test API key in this environment.
- XAML compilation succeeded as part of the solution build. `git diff --check` passed.
- A full manual Light/Dark/System visual walkthrough remains pending. The application was not launched for this verification because startup invokes database maintenance and migrations.

### NuGet vulnerability metadata connectivity

NuGet could not retrieve vulnerability metadata from `https://api.nuget.org/v3/index.json`, producing `NU1900` warnings. DNS resolution and ping succeeded for both `api.nuget.org` and `data.nuget.org`, while TCP connections to port 443 failed for both endpoints on the tested network. This remains an unresolved connectivity issue. No NuGet configuration, package versions, or vulnerability-auditing settings were changed.
