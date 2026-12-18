# Goldi Deployment Architecture

This document records the approved deployment architecture for one dedicated clinic computer. It distinguishes approved decisions and implementation requirements from current source behavior, recommendations, and unresolved choices. Approval of a design does not mean the design has been implemented or validated.

## Deployment overview

Goldi is a WPF desktop application using .NET 10, EF Core, and local SQLite. It will run on one dedicated Windows x64 computer using one dedicated standard Windows account for daily operations. Clinic personnel use separate Goldi accounts and roles against one local shared database. No network database or multi-computer synchronization is required.

```mermaid
flowchart TB
    Package[Self-contained Windows x64 package]
    Windows[Dedicated Windows computer<br/>dedicated standard account]
    App[Goldi WPF application<br/>C:/Program Files/Goldi]
    Users[Goldi SuperAdmin, Admin, and Staff logins]
    DB[(Production database<br/>%ProgramData%/Goldi/clinic.db)]
    Prefs[Theme preferences<br/>Windows LocalAppData]
    Cred[UniSMS credential<br/>LocalAppData/Golddie + DPAPI CurrentUser]
    LocalBackup[Local backups<br/>%ProgramData%/Goldi/Backups]
    External[External encrypted backup copy<br/>approved storage]

    Package --> App
    Windows --> App
    App --> Users
    App --> DB
    App --> Prefs
    App --> Cred
    App --> LocalBackup
    LocalBackup --> External
```

The diagram shows the approved target arrangement. Runtime source now supports explicit development/production selection. The installer and ACL setup remain unimplemented; production installation must supply its manifest.

## Approved decisions

- **Application installation:** `C:\Program Files\Goldi\`. Application binaries remain separate from patient data. Installation and updates may require administrator privileges; Goldi normally runs without Windows administrator privileges.
- **Windows identity:** One dedicated standard Windows account is used for daily clinic operations. Clinic personnel have separate Goldi application accounts and roles.
- **Production database:** `%ProgramData%\Goldi\clinic.db` is the shared production SQLite database for all Goldi application users.
- **Development database:** Preserve `%LocalAppData%\Goldi-Fresh\clinic.db`. Production/development selection must be explicit. Do not silently migrate, overwrite, or delete existing databases.
- **Access-control policy:** The dedicated clinic Windows account receives Modify access to required Goldi data directories; SYSTEM and Administrators receive Full Control; other standard Windows users receive no access to Goldi patient data. The application installation directory remains protected from ordinary user modification. Exact ACL setup and validation remain outstanding.
- **Backups:** Local backup directory is `%ProgramData%\Goldi\Backups\`. Maintain a separate external copy on approved encrypted storage. Backups must be consistent SQLite backups made through an appropriate SQLite backup mechanism, not blind copies of an active database. Test restore using disposable databases only.
- **Distribution:** Self-contained Windows x64; no separate .NET installation for end users. Preserve Release configuration, trimming disabled, and `D:\goldi-publish\` as the approved publishing destination.
- **Credentials:** Existing UniSMS credentials remain at `%LocalAppData%\Golddie` using DPAPI. Do not silently inspect, migrate, or change these files.
- **Data preservation:** Installation and updates must never overwrite or delete an existing clinic database.

## Implementation requirements

- Resolve the deployment manifest once, before database work; fail closed if it is missing or invalid. Preserve the current development path and map Production only to the approved ProgramData path.
- Route every normal database consumer through the selected path, including context creation, maintenance coordination, startup recovery, backup source, and normal restore target. Creating a new production database must not copy or replace another database implicitly.
- Installer/setup must create required data directories and apply the approved ACL policy. Verify the standard daily account can use SQLite, including its journal/WAL/SHM files, while other standard accounts cannot access clinic data. Keep application binaries protected under Program Files.
- Installer, update, and uninstall behavior must preserve existing clinic databases and backup files. Application startup migrations are a separate operation that can modify the selected database; define and test backup, migration, rollback, and recovery steps before production updates.
- Write local backups under `%ProgramData%\Goldi\Backups\` using SQLite's online backup mechanism. Maintain an external encrypted copy on approved storage; validate integrity and restore only with disposable test databases before clinic use.
- Keep DPAPI credential access on the same dedicated Windows account. Do not migrate existing credential files without separate authorization and a documented recovery plan.
- Retain Release, `win-x64`, self-contained publishing and trimming disabled. Validate native SQLite handling and the package on clean Windows x64 before release.

## Current source behavior

### Deployment manifest and database selection

Goldi reads `deployment.json` from `AppContext.BaseDirectory`, the directory containing the executable (also valid for single-file applications). The accepted format is exactly one string property and no extra properties:

```json
{ "environment": "Development" }
```

or:

```json
{ "environment": "Production" }
```

`Development` maps to `%LocalAppData%\Goldi-Fresh\clinic.db`; `Production` maps to `%ProgramData%\Goldi\clinic.db`. The manifest cannot supply an arbitrary database path. Resolution does not create the database directory. Missing, unreadable, malformed, empty, duplicate, or unsupported settings stop startup with a safe, actionable message; Goldi does not choose a fallback path. The immutable runtime configuration is loaded once. Parameterless contexts/factories, repository/service fallbacks, the normal restore target, and database maintenance coordination use that same selected configuration. The maintenance coordinator is lazy and derives its lock/marker directory from the selected database path.

Developer setup: copy `MaternityManagementSystem/deployment.example.json` to `MaternityManagementSystem/deployment.json`. The real `deployment.json` is git-ignored and copied beside the development executable for local runs. The example contains Development mode and is not copied to output or publish. `deployment.json` is configured with `CopyToPublishDirectory=Never`; production publishing therefore contains no Development selector. The future installer must write `{ "environment": "Production" }` beside the installed executable. Until an installer does this, a publish folder without a manifest intentionally fails closed at startup.

Tests use injected `DbContextOptions`/temporary-path factories and a test-only configuration loader with temporary roots. They do not read the runtime manifest or resolve either real clinic database path. Explicit backup destinations, candidates, validation databases, restore targets, safety copies, and recovery journal paths remain operation-specific and are not replaced by the selected live database path.

### Application installation and runtime

The main project is a WPF `WinExe` targeting `net10.0-windows10.0.19041.0`. The folder publish profile specifies `Release`, `win-x64`, self-contained, single-file, ReadyToRun, and trimming disabled. This bundles the .NET runtime for end users but requires a compatible Windows x64 system. Native SQLite single-file handling is not explicitly configured or validated. No installer, signing, or update configuration was found in the inspected project/profile; the profile is a publish-to-folder setup, not an installer.

The approved location is `C:\Program Files\Goldi\`; installer technology and implementation remain unresolved. The installed application should run as the dedicated standard Windows account during normal operations.

### Windows account and Goldi roles

Startup creates a single-instance guard and initializes the application. Authentication validates username/password, active status, and a supported role. Goldi roles are SuperAdmin, Admin, and Staff; role-specific authorization controls account and administrative functions. Sessions are held in application memory and revalidated against the persisted account's active state, role, and security stamp. Passwords are stored as PBKDF2-SHA256 hashes.

These Goldi roles govern actions inside Goldi. Because clinic users share one Windows account, Windows does not independently distinguish them or provide per-person filesystem access controls. Any person with access to that Windows account can potentially reach files available to it outside Goldi.

### Database location, creation, and migrations

`ClinicDbContext.GetDefaultDatabasePath()` returns the selected path from the immutable deployment configuration. `OnConfiguring` creates the selected containing directory only when a context is configured for database access and configures SQLite with pooling disabled. `ClinicDbContextFactory` passes the selected path and matching coordinator to created contexts. Repository/service parameterless fallbacks create the same configured default context. The path mapping itself does not create directories.

During startup, Goldi checks recovery state, validates persisted staff roles, runs a staged username-normalization migration/backfill when needed, then applies remaining EF Core migrations and database safeguards. A fresh database proceeds to first SuperAdmin setup; an eligible legacy database can require SuperAdmin enrollment. Installation should not create, replace, or migrate a database, but first application launch can create and migrate the selected database.

The approved path selection is implemented, but production database initialization has not been exercised against the clinic installation. Before production startup can migrate an existing database, require a verified backup and tested recovery procedure.

### Database permissions and data protection

The current SQLite configuration does not enable database encryption. SQLite database and backup contents are therefore not protected from a person or process that can read the files. Application role checks do not provide file-level isolation.

The access-control policy is approved: the dedicated clinic Windows account gets Modify access to required Goldi data directories; SYSTEM and Administrators get Full Control; other standard Windows users get no access to Goldi patient data; ordinary users cannot modify the application installation directory. Exact ACL creation and verification are not implemented. Validate SQLite's journal/WAL/SHM access under the final ACL. SQLite data remains unencrypted by the application; full-device encryption is a recommendation and must fit the team's recovery practices.

### Credentials and preferences

UniSMS credentials are stored at `%LocalAppData%\Golddie\unisms-api-key.dat`, protected with Windows DPAPI `CurrentUser` scope and application-specific entropy. Reads and writes are tied to the Windows identity that protects the credential. The reminder worker runs in the Goldi process, so under the intended one-account model it normally runs as that same Windows identity. Reinstalling under the same Windows profile may preserve access, but profile loss, Windows-account replacement, or deliberate path/key changes need an approved credential recovery procedure. No credential file or key was accessed.

Theme preferences are per Goldi staff ID under `%LocalAppData%\Golddie\Preferences\theme-{staffId}.json`; a legacy preference file is also supported at `%LocalAppData%\Golddie\theme-preference.txt`. These preferences are separate from the development database path. No automatic transfer to a new identity is approved.

### Reminder worker and Windows identity

Appointment reminder processing is an in-process polling worker started after startup reconciliation and the main window is shown. It runs while Goldi is open, polls on a one-minute default interval, coordinates with database maintenance, and is cancelled during application shutdown with a bounded wait. It is not a Windows Service and does not continue when Goldi is closed. UniSMS dispatch uses the credential provider in this process; DPAPI `CurrentUser` requires Goldi to run under the same Windows account that saved the credential.

**Recommendation:** Keep Goldi open during hours when automatic reminders are expected, or separately approve an always-on operational design. Do not add a service or scheduled-task identity without defining DPAPI credential ownership and database access first.

### Backup and restore

Backup is an Admin-authorized workflow. It uses SQLite's online backup API to produce a separate `.db` backup, validates integrity and foreign keys, and writes a JSON manifest with version/migration metadata. The approved local destination is `%ProgramData%\Goldi\Backups\`, with a separate external copy on approved encrypted storage. The current implementation still asks the operator to select a destination; the approved directory, backup schedule, retention, external device, and encryption method are not implemented/selected. Local backup files are not encrypted by Goldi and manifests are not signed, so their authenticity is not cryptographically guaranteed.

Restore is an Admin-authorized workflow. The public application restore entry point rejects a target unless it matches the active immutable deployment configuration (Production `%ProgramData%\Goldi\clinic.db` or Development `%LocalAppData%\Goldi-Fresh\clinic.db`). Comparison uses full paths, normalizes slash direction, and ignores case; it does not use path-prefix matching. An unexpected-target rejection returns before database/file writes, so that rejection itself is not recorded in the database audit log. For accepted restore operations, the existing audit records remain in place. An explicit-path restore method is internal for maintenance/recovery scenarios, and startup recovery remains an internal operation called with the configured path. The restore sequence still validates the candidate, coordinates maintenance, creates a safety copy, journals replacement phases, and attempts verified rollback/recovery.

Backup remains Admin-authorized and accepts the destination directory selected by the operator. Before a pending finalization marker is created, handled backup failures remove the operation's temporary database, manifest, and known SQLite sidecars after connections close. When pending-marker creation begins, its named artifacts are conservatively retained, including if marker creation itself fails. Validation uses an isolated copy; after the SQLite connection closes it removes only the known copy and sidecars that were not present before the operation, then removes the directory only if it is empty and is a direct non-reparse child of the system temp directory. Unrelated files are retained. The operator-selected destination remains available for external encrypted storage; no destination allowlist is enforced. Local backups are intended for `%ProgramData%\Goldi\Backups\`; schedule, retention, external device, and encryption/key recovery decisions remain open.

Restore safety backups, rollback copies, replaced-original files, archived sidecars, and recovery journals are retained after success and after unresolved recovery. Cleanup does not scan restore-artifact directories or delete files referenced by journals. Temporary files left by process termination are not automatically removed because Goldi cannot always distinguish an incomplete artifact from evidence needed for recovery. SQLite sidecars are handled only by the active operation while it holds maintenance; there is no startup sidecar cleanup.

Use restrictive ACLs for the approved local backup directory and maintain the separate encrypted external copy. Because Goldi creates plaintext SQLite backups, encryption is provided by the approved external storage method, which remains to be selected. Validate backup and restore only with disposable synthetic databases before clinic use.

### Installation, update, and database preservation

There is no installer or updater configuration in the inspected main project. Installation and updates must never overwrite or delete a database. Keep database and backups in data directories separate from application binaries; installer upgrade/uninstall rules must explicitly preserve them. App startup migrations are separate from installer actions and can modify the selected database.

**Recommendation:** Treat application binaries and clinic data as separate ownership/lifecycle domains. Updates may replace application files only. Require a verified pre-update backup and tested migration/recovery path before using an application version that can migrate production data.

## Phase 3D-3 operational safeguards audit (2026-12-12)

This is a read-only source and documentation audit. No ACLs, Windows encryption state, database, patient records, backups, exported reports, or credentials were accessed. A source statement or approved design below is not evidence that a production computer is configured that way.

### Windows permissions and storage

- **Confirmed in source:** `DatabaseDeploymentConfiguration` strictly maps Development to `%LocalAppData%\Goldi-Fresh\clinic.db` and Production to `%ProgramData%\Goldi\clinic.db`; the manifest selects only the environment. This is path selection, not a separate Windows identity: the same Windows account may be able to access both environments if its ACLs permit. The local backup path is an approved design value, but backup creation still accepts an operator-selected directory. The publish profile creates a self-contained `win-x64` publish output; it is not an installer.
- **Approved but not implemented or verified:** Install under `C:\Program Files\Goldi\`; give the dedicated standard Windows account Modify access to required data directories, SYSTEM and Administrators Full Control, and deny other standard Windows users access to Goldi patient data. Installer/setup must create the production and backup directories and configure these ACLs. No source ACL setup or installer implementation was found.
- **Unverified:** Effective ACL inheritance for ProgramData, LocalAppData, temp files, backups, and the proposed Program Files location; whether another Windows account can read the data on a configured machine; whether SQLite WAL/SHM/journal creation succeeds under the eventual ACLs. Goldi application roles do not create separate Windows filesystem identities. Anyone running as the shared clinic Windows account can potentially access files available to that account.

### Encryption and key management

- **Confirmed in source:** SQLite connections do not configure database encryption. SQLite clinic data, local backups, restore safety/rollback files, and temporary copies (created under the operating system's temp path) are plaintext. Goldi does not set or inspect ACLs on those temporary files. The UniSMS credential implementation uses Windows DPAPI `CurrentUser` with application-specific entropy; credential contents were not accessed. The credential is tied to the Windows identity/profile that protected it.
- **Unverified:** BitLocker or other device-encryption status and recovery-key custody on any computer. The application neither enables nor verifies device encryption. No Goldi-managed encryption key exists for SQLite or backups. External backup encryption method, key ownership, and recovery are unapproved. Losing the Windows profile/account may make the existing DPAPI credential unavailable; its recovery under the clinic's account-recovery arrangements has not been tested or documented.
- **Required safeguards:** Approve full-device encryption and recovery-key custody; select an external encryption method and key recovery process; keep plaintext local files under restrictive ACLs until any external copy is encrypted. Do not describe DPAPI credential protection as database or backup encryption.

### Backup, restore, and disaster recovery

Backup uses SQLite's online backup API, validates its package, and records an audit event. Its destination remains operator-selected. Normal restore is constrained to the active configured database; safety backups, journals, rollback and archived sidecar artifacts support rollback and interrupted-restore recovery. Phase 3D-2 cleanup removes owned validation/backup temporary files in safe handled cases; it does not perform age-based or startup deletion of crash leftovers. Recovery evidence is retained conservatively.

The following are not defined or demonstrated for clinic operations: backup schedule, local retention, external-copy frequency, approved external device/location, encryption/key recovery, responsible operator, off-site/device-failure recovery steps, Windows-account/DPAPI unavailability recovery, and a repeatable restore verification drill. Automated tests use synthetic databases; they do not prove that a particular clinic backup is current, complete, or restorable. Clinic/team approval is required before selecting these policies. Test the approved procedure with disposable databases and record successful restore verification before production use.

### Patient history, audit data, and access

- `RecordVersion` stores previous/new values as JSON. Source records show changed patient demographics/contact/emergency-contact and reminder-consent fields, pregnancy details and notes, prenatal visit dates/notes, vital signs and notes, laboratory test/result/status/notes, and appointment status/notes/reasons. These snapshots can therefore retain sensitive values that were later changed in the live record.
- The normal history service calls `EnsureAuthenticatedAsync`, so the UI permits any authenticated Goldi role, including Staff, to view history. `RecordVersionRepository.GetByRecordAsync` is public and does not itself authorize; code calling the repository directly can bypass the service check. Clinic/team approval is needed for the intended history-reader roles and any narrower field display policy.
- Audit-log reads go through `AuditLogService` and require `EnsureAdminAsync` (administrator roles); the navigation is also hidden from non-administrators. Audit-log repository query methods are internal. No application workflow for deleting or editing audit rows or record-version rows was found. Appointment and laboratory archive workflows are soft-archive operations. No retention schedule, purge workflow, or tamper-evident audit storage was found. A person/process with direct write access to the SQLite file remains outside these application controls.
- No patient-record/history read event, report generation event, print event, or PDF export event was found in the application audit calls. Existing write/workflow audit entries do not provide a complete access history. Approval is needed for read/export auditing, audit/history access roles, retention, and any legally required deletion or preservation rules.

### Reports, printing, and exported data

Report services call authenticated data services; source checks establish an authenticated session but no separate report-export role gate. Report previews are composed as WPF `FixedDocument` objects in process memory. The ordinary Print action opens WPF's `PrintDialog` and sends the document to the selected Windows queue. Save as PDF sends it to Microsoft Print to PDF; Windows presents the Save Output As flow and the operator selects the destination. Goldi does not choose or track that path, save a PDF itself, or clean up exported PDFs. No report-specific temporary-file writer was found.

The app does not configure printer spool retention, secure-release printing, or deletion of spool files and cannot control physical copies after printing. Actual printer drivers, spooler configuration, PDF destination ACLs, exported-file retention, and paper handling were not inspected. The report list and preview controls contain no patient-confidentiality handling warning found in source. Approve operator rules for selecting, storing, sharing, and disposing of PDFs and printed reports, and determine whether the UI should provide a handling reminder. Report generation/printing/export remains unaudited at the application level.

### Recommended safeguards and decisions

- Complete installer/setup ACL creation and verify effective access with the dedicated standard account and a separate ordinary Windows account on a disposable deployment.
- Decide and test device encryption, recovery-key custody, external backup encryption, and key recovery before storing production data or copies.
- Approve backup frequency, retention, external-copy handling, disaster recovery, DPAPI/account recovery, and a documented restore-verification drill.
- Approve RecordVersion/audit reader roles, retention/deletion policy, patient-read and export audit scope, and tamper-resistance expectations.
- Establish secure printer, PDF destination, export retention, and paper-copy procedures; confirm whether application warnings or audit events are required.

## Security assumptions and limitations

- Physical and Windows-account access to the dedicated computer is restricted by clinic/team procedure; the one Windows login is shared operationally by clinic users.
- Goldi application accounts provide application-level identity, roles, and audit attribution, but do not create separate Windows or filesystem identities.
- SQLite data and generated backups are plaintext under the current configuration. DPAPI protects the UniSMS credential for the current Windows user but does not encrypt clinic data or backups.
- Anyone able to read or replace the database or run code as the daily Windows account may bypass controls enforced only inside Goldi. Windows ACLs, device protection, backup protection, and operator procedures are material controls.
- The reminder worker is available only while the interactive Goldi process is running.
- The publish profile's self-contained settings do not establish a tested package. Native SQLite single-file behavior, clean-machine startup, signing, and installer/update behavior remain unverified.

## Recommendations

- Keep the local database and backups outside the application install directory. Consider full-device encryption because the SQLite database and local backups are plaintext; document its recovery implications.
- Before production use, test the approved ACLs with SQLite sidecar/journal creation, normal Goldi access, and a separate standard Windows account that must be denied.
- Test startup migration and recovery against synthetic databases and require a verified backup before production updates that may migrate data.
- Keep Goldi open during hours when automatic reminder dispatch is expected unless a separate always-on design is approved.
- Preserve the current UniSMS credential and preference paths until any change has an explicit migration and recovery plan.

## Unresolved decisions

- Installer technology and implementation, including who administers installation and updates.
- Minimum supported Windows version (the TFM currently names build 19041).
- Exact ACL creation and verification procedure.
- Backup schedule, local retention, external-copy frequency, approved device/location, encryption method, key ownership, key recovery, responsible operator, and restore-verification drill.
- Recovery procedure if the dedicated computer or the dedicated Windows account/profile becomes unavailable, including the DPAPI-protected UniSMS credential.
- RecordVersion and audit-log reader roles, field visibility, retention/deletion, tamper-resistance expectations, and patient/history/report/print/export read-audit scope.
- PDF destination and retention rules, printer/spooler safeguards, paper-copy handling, and whether the report UI should show a confidentiality reminder.
- Update, rollback, and database migration procedure.
- Code-signing requirements and identity.
- Whether theme preferences remain under `%LocalAppData%\Golddie`; any change must avoid silent file migration.
- Whether reminders are expected to operate outside Goldi's interactive runtime.

## Source references reviewed

- `MaternityManagementSystem/App.xaml.cs`
- `MaternityManagementSystem/Data/ClinicDbContext.cs` and `ClinicDbContextFactory.cs`
- `MaternityManagementSystem/Services/AuthenticationService.cs`, `AuthorizationService.cs`, `PasswordHasher.cs`, and `SessionService.cs`
- `MaternityManagementSystem/Services/AppointmentSmsReminderWorker.cs` and `UniSmsCredentialService.cs`
- `MaternityManagementSystem/Services/DatabaseBackupService.cs` and `DatabaseRestoreService.cs`
- `MaternityManagementSystem/Services/DatabaseBackupValidationService.cs`, `RecordVersionService.cs`, and `AuditLogService.cs`
- `MaternityManagementSystem/Repositories/RecordVersionRepository.cs` and `AuditLogRepository.cs`
- `MaternityManagementSystem/Views/Reports/ReportPreviewWindow.xaml.cs` and `ReportPdfExportService.cs`
- `MaternityManagementSystem/Themes/ThemePreferenceStore.cs`
- `MaternityManagementSystem/MaternityManagementSystem.csproj` and `Properties/PublishProfiles/FolderProfile.pubxml`
- `docs/RELEASE_ROADMAP.md` and `docs/PUBLISH_PLAN.md`

### Phase 2 implementation verification (2026-12-12)

- Build: solution build succeeded with 0 warnings and 0 errors.
- Focused configuration, default context/factory, coordinator, backup, restore, maintenance, validation, and settings tests: 160 passed, 0 failed, 0 skipped.
- Broader test suite excluding `UniSmsCredentialServiceTests`: 759 passed, 0 failed, 0 skipped.
- Solution build: succeeded with 0 warnings and 0 errors.
- Publish profile/project settings were inspected: `deployment.json` is explicitly excluded from publish output. No publish was run, so package contents and native SQLite behavior remain unverified.
- No application launch, real database access, credentials access, migration of clinic data, SMS, or Git operation was performed.
