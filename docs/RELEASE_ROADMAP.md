# Goldi Release Roadmap

This roadmap records the agreed deployment model and tracks implementation through an approved GitHub release. It complements [PUBLISH_PLAN.md](PUBLISH_PLAN.md), which retains the detailed source audit and publishing checklist. Update both documents with evidence after release work; do not treat conversation history as the status record.

**Current release readiness: Not ready for deployment.** The deployment architecture is approved and Phase 2 implementation is in progress; release package, installation, ACL, and production validation remain outstanding.

## Pre-release improvements

### Role-aware account-management terminology — Completed

- SuperAdmin sees **Account Management** and **Add Account**; Admin sees **Staff Management** and **Add Staff Account**. Staff account-management navigation remains unavailable.
- Authorization and database logic were unchanged.
- Verification: solution build passed with 0 warnings and 0 errors; focused account-management and authorization tests passed (68 passed, 0 failed).
- Manual visual verification remains pending. This presentation improvement is outside the deployment phase checklist and does not complete any phase.

## Agreed deployment decisions

- Goldi will run on one dedicated Windows computer provided for clinic operations, using one Windows account for Goldi operations.
- Clinic personnel will have separate Goldi login accounts and application roles.
- Goldi will use one local SQLite database shared by its application users. This deployment does not require a network database or multi-computer synchronization.
- Distribution will be self-contained Windows x64 so end users do not need to install .NET separately.
- Preserve the existing development database behavior and path: `%LocalAppData%\Goldi-Fresh\clinic.db`.
- The proposed production database path is `%ProgramData%\Goldi\clinic.db`, subject to implementation and permission validation.
- UniSMS credentials currently use `%LocalAppData%\Golddie` and DPAPI. Do not silently change, inspect, or migrate these files.
- Installation and updates must never overwrite or delete an existing database. User data must be preserved through install, update, and uninstall workflows.
- The approved publish destination remains `D:\goldi-publish\`.

## Phase tracking

Status meanings: **Not Started**, **In Progress**, **Blocked**, or **Completed**. Mark a phase Completed only after its verification criteria have evidence recorded here. Documentation of an intended design alone is not implementation or validation evidence.

### Phase 1 — Deployment Architecture

- **Status:** In Progress
- **Objective:** Document application installation, database storage, user settings, permissions, and credential locations for the dedicated-computer model.
- **Source findings:** The immutable manifest selector now maps Development to `%LocalAppData%\Goldi-Fresh\clinic.db` and Production to `%ProgramData%\Goldi\clinic.db`. Startup resolves the manifest before database work. Startup recovery, migrations/backfill, initialization, and first-SuperAdmin setup use the selected path. The reminder worker runs in-process only while Goldi is open. UniSMS uses `%LocalAppData%\Golddie` with DPAPI `CurrentUser`; theme preferences also use `%LocalAppData%\Golddie`. Backup/restore workflows exist, but approved backup destinations, schedule, retention, and external storage are not implemented. The profile is self-contained `win-x64` single-file with trimming off; no installer/update configuration was found, and native SQLite single-file behavior remains unverified.
- **Tasks and verification criteria:** Map install location, production data path, settings path, ACL ownership, and DPAPI identity; verify the written map matches implementation and approved Windows-account model. The architecture document records the approved design and implementation requirements. Installer/ACL implementation and validation, and remaining operational decisions are outstanding.
- **Approved decisions:** Install under `C:\Program Files\Goldi\`, with binaries separate from patient data; one dedicated standard Windows account for daily operation, with separate Goldi accounts/roles; shared production SQLite database at `%ProgramData%\Goldi\clinic.db`; preserve development path `%LocalAppData%\Goldi-Fresh\clinic.db` and explicitly select environment; no silent database migration/overwrite/deletion; approved ACL policy (clinic account Modify, SYSTEM and Administrators Full Control, other standard users no patient-data access; app install protected); local backup directory `%ProgramData%\Goldi\Backups\` plus separate external encrypted copy; self-contained Windows x64, Release, trimming disabled, and publish destination `D:\goldi-publish\`.
- **Implementation requirements:** Keep production path selection explicit and route all database consumers through it; configure and validate the approved ACLs; preserve databases across install/update; use a consistent SQLite backup mechanism and test restore only with disposable databases. See [DEPLOYMENT_ARCHITECTURE.md](DEPLOYMENT_ARCHITECTURE.md) for approved decisions, requirements, recommendations, source behavior, security limits, and unresolved decisions.
- **Decisions still required:** Installer technology; minimum Windows version; exact ACL creation/verification procedure; backup schedule/retention and external device/encryption method; update/rollback/migration procedure; code signing; theme-preference identity and reminder operating expectations.
- **Completion evidence:** `docs/DEPLOYMENT_ARCHITECTURE.md` records the approved directory structure, implementation requirements, current source behavior, recommendations, security limits, and unresolved decisions. The selected path behavior is implemented and tested under Phase 2. Installer and ACL implementation/validation and other verification criteria remain outstanding; Phase 1 stays In Progress.
- **Next recommended action:** Continue Phase 2's disposable first-run/preservation verification; later complete installer and ACL validation against the architecture before production use.

### Phase 2 — Production Data Storage

- **Status:** In Progress
- **Objective:** Establish production storage while preserving the current development database behavior and avoiding destructive relocation or migration.
- **Tasks and verification criteria:** Resolve explicit production/development mode before database work; preserve development default; route normal consumers and maintenance coordination through the selected path; create/initialize and preserve databases only with disposable fixtures; verify installer/update never overwrite or delete databases.
- **Decisions still required:** Installer must create the ProgramData data directories/approved ACLs and write a Production manifest under the installed app directory; installer technology and production/update validation remain outstanding.
- **Implementation:** Added immutable `DatabaseDeploymentConfiguration`, strict `deployment.json` parsing beside the executable, fixed mode-to-path mapping, fail-closed startup, selected-path context factory/default fallbacks, and lazy selected-path maintenance coordination. Added an ignored local Development manifest setup and excluded manifests from publish output.
- **Verification evidence:** Solution build passed with **0 warnings and 0 errors**. The focused configuration, context/factory, coordinator, backup, restore, maintenance, validation, and settings tests passed **160/160**. The latest broader suite excluding `UniSmsCredentialServiceTests` passed **759/759**. Publish settings exclude `deployment.json`, verified by project configuration inspection; no package was published. All database tests used temporary locations. Production installation, installer preservation, ACLs, and release package were not exercised.
- **Completion evidence:** Development/Production mapping and runtime path consumers are implemented and tested with temporary roots. The phase remains In Progress because production first-run/preservation testing, installer/update data-preservation guarantees, and production ACL setup remain outstanding.
- **Next recommended action:** Complete disposable first-run and existing-database preservation validation through the application initialization path; then implement installer/setup behavior under the approved ACL policy without using real clinic data.

### Phase 3 — Security and Permissions

- **Status:** In Progress
- **Objective:** Protect patient records, database files, backups, and credentials on the dedicated computer.
- **Tasks and verification criteria:** Define narrowly scoped Windows ACLs; review access to database, backup, settings, and credentials; document SQLite data-at-rest and backup-encryption limitations; validate permissions under the clinic Windows account.
- **Decisions still required:** ACL principals and administrators; backup access policy; credential and settings ownership; acceptable encryption/key-management approach.
- **Completion evidence:** Approved permission matrix, implementation review, and permission tests on the dedicated computer or equivalent disposable Windows environment.
- **Next recommended action:** Continue the security workstreams, beginning with the approved authentication/session hardening plan; draft the permission matrix for the single Windows account and intended Goldi roles.

#### Phase 3A-1 — Password hashing

- **Status:** Implemented; automated verification completed. Phase 3 remains In Progress.
- **Implementation:** Preserved PBKDF2-SHA256, 600,000 new-hash iterations, 16-byte salts, 32-byte derived hashes, and fixed-time comparison. Added supported-hash rehash detection and conditional updates keyed by staff ID, expected hash, and security stamp. Successful legacy-hash logins upgrade without changing the security stamp. If the conditional update loses a race, authentication reloads and validates the latest account and password.
- **Verification evidence:** Focused hashing, login, and SuperAdmin tests passed **80/80**. Broader suite excluding `UniSmsCredentialServiceTests` passed **775/775**. Solution build succeeded with **0 warnings and 0 errors**. Tests use synthetic credentials and temporary SQLite databases.
- **Remaining work:** No production database, DPAPI credential, SMS, publish, or manual UI/deployment verification was performed. Other Phase 3 security requirements remain open.

#### Phase 3A-2 — Persistent login throttling

- **Status:** Implemented; automated verification completed. Phase 3 remains In Progress.
- **Implementation:** Added persistent `FailedLoginCount` and nullable `LockoutEndUtc` fields. Authentication applies five consecutive failures followed by a five-minute lockout; attempts during lockout do not extend expiry, and an expired lockout starts a fresh failure sequence. Successful authentication conditionally clears throttle state. Failure and reset updates use immediate SQLite transactions and require the expected password hash and security stamp. Nonexistent usernames create no account rows and use dummy password verification; inactive, unsupported-role, and locked accounts also use dummy verification and receive generic external failure feedback. Existing hash upgrades remain conditional and run with the successful-login reset.
- **Migration:** `20261212160000_AddStaffLoginThrottling` adds the count with default `0` and nullable expiry. Existing password hashes, roles, and stamps are preserved. Disposable migration tests verified defaults, rollback, and reapplication. Rollback removes the two throttle columns and therefore discards any lockout state present at rollback time.
- **Verification evidence:** Focused password, login, repository, and throttling tests passed **30/30**. Legacy migration and enrollment checks passed **17/17**. The broader suite excluding `UniSmsCredentialServiceTests` passed **782/782**. The solution build passed with **0 warnings and 0 errors**. The first broad run had one intermittent ESP32 serial idle-timeout test failure; that test passed alone and the subsequent full-suite run passed. Authentication and migration tests used synthetic accounts and temporary SQLite databases.
- **Remaining work:** No manual UI verification, production database migration, publish, install, or deployment test was performed. Other Phase 3 security requirements remain open.

#### Phase 3B — Safe error handling

- **Status:** Implemented; automated verification completed. Manual UI verification remains pending. Phase 3 remains In Progress.
- **Implementation:** Startup, report preview, account operations, appointment workflows, PDF export, report generation, laboratory registration, and restore status now use safe operation-specific user messages for unexpected failures. Application-authored staff, appointment, and laboratory validation/business-rule errors are explicitly marked and retain their useful text; infrastructure exceptions do not. Appointment and account messages advise operators to verify state before retrying when completion may be uncertain. Restore summaries no longer include local backup or journal paths. Patient master report preview now fails through its safe error path if clinic-name retrieval fails instead of silently printing the default name.
- **Hardware and diagnostics:** Hardware UI messages omit exception details and raw device descriptions while retaining a sanitized protocol error code where available. Debug/Trace output in the reviewed login, startup, patient-registration, and ESP32 paths no longer writes exception messages, stack traces, or device descriptions; technical exception type information remains for troubleshooting.
- **Verification evidence:** Focused error-handling, login, appointment, laboratory, and hardware tests passed **66/66**. The broader solution suite excluding `UniSmsCredentialServiceTests` passed **790/790**. Solution build passed with **0 warnings and 0 errors**. Regression coverage verifies generic unexpected-error fallback, preservation of application-authored validation messages, sanitized hardware summaries, and restore messages without paths or raw result details. Tests used existing synthetic/test fixtures; no real clinic data was accessed.
- **Remaining verification:** Manual visual review of startup, account and appointment dialogs, report previews, hardware diagnostics, and restore status remains pending. The normal UI does not provide protected persistent exception diagnostics; current trace details are limited and are not a substitute for a secured support log. No Goldi launch, publish, install, or deployment test was performed.

#### Phase 3C-1 — Authentication audit logging

- **Status:** Implemented; automated verification completed. Phase 3 remains In Progress.
- **Implementation:** Successful logins, failed password attempts for existing active accounts, lockout activation, and user logout use fixed action identifiers, the known Goldi account ID, concise fixed descriptions, and UTC timestamps. Nonexistent usernames produce no audit rows. The fifth failed attempt writes both the failed-login and lockout events; repeated attempts during an active lockout do not add duplicate lockout events. The existing five-attempt/five-minute policy is unchanged.
- **Transactions and failure behavior:** Failed-login events and lockout activation are written in the same immediate SQLite transaction as throttle-state updates. Successful-login events are written with the conditional throttle reset after the latest account/hash/stamp has been validated, so a failed concurrency revalidation does not emit a success event. If an authentication audit write fails, the transaction rolls back and authentication does not return an authenticated account; the Login UI shows its generic sign-in error. Logout still clears the local session if its audit write fails, and the operator is told the logout event could not be recorded.
- **Audit writer:** Replaced the generic unauthenticated `System` fallback with a fixed authenticated-event identifier and an authorization check. The repository binds the event to the supplied authenticated actor and validates actor fields and UTC time. System-generated automatic no-show events use a separate internal, fixed system-event factory. Existing clinical and account workflows continue writing their audit entries within their existing transactions.
- **Verification evidence:** Focused authentication-audit, login-throttling, password-hash upgrade, account authorization, and staff-repository tests passed **86/86**. Broader solution suite excluding `UniSmsCredentialServiceTests` passed **799/799**. Solution build passed with **0 warnings and 0 errors**. New tests use synthetic accounts and temporary SQLite databases; existing clinical audit transaction tests passed in the broader suite.
- **Remaining verification:** Manual WPF sign-out feedback verification was not performed. No real clinic database, DPAPI credential, UniSMS key, SMS, publish, install, or production deployment was used. Other Phase 3 security decisions and implementation work remain open.

#### Phase 3C-2 — Audit logging integrity

- **Status:** Implemented; automated verification completed. Phase 3 and Phase 3C remain In Progress.
- **Repository access:** Audit query methods on `AuditLogRepository` are internal; normal application reads continue through `AuditLogService`, which enforces Admin or SuperAdmin authorization. Query functionality is retained.
- **Regression coverage:** Added service tests for unauthenticated and Staff denial, Admin and SuperAdmin access, ended sessions, security-stamp changes, and account deactivation. Representative patient, staff-account, and appointment tests assert audit actor attribution from the active Goldi session.
- **System-event scope:** Automatic no-show detection in `AppointmentRepository.MarkPastEligibleAppointmentsNoShowAsync` remains the sole approved application call site for the existing fixed system-event type. Regression coverage checks its fixed actor, action, entity, details, reason, and timestamp.
- **Deferred decisions:** Logout authorization remains point-in-time; validation and insertion are not atomic, as explicitly accepted for this phase. Clinic approval is still required before deciding whether attempts for inactive, unsupported-role, or already-locked accounts should be audited. No broad audit-writer redesign, patient-read/export audit, retention policy, or tamper-evident storage was added.
- **Verification evidence:** Focused audit, authentication, authorization, clinical, account-management, and appointment tests passed **234/234**. The broader solution suite excluding `UniSmsCredentialServiceTests` passed **804/804**. The solution build passed with **0 warnings and 0 errors**. Test databases were temporary. No manual UI verification was performed.
- **Remaining work:** No real clinic database, DPAPI credential, UniSMS key, SMS, publish, install, or production deployment was used. Phase 3 security work remains open.

#### Phase 3D — Data protection and privacy review

- **Status:** In Progress; read-only source audit recorded. Phase 3 remains In Progress.
- **Sensitive-data inventory:** SQLite stores patient identifiers, names, birth/contact/address and emergency-contact details; pregnancy, prenatal, appointment, vital-sign, and laboratory data; staff usernames, password hashes, security stamps and lockout metadata; audit entries and changed-field `RecordVersion` JSON; clinic settings and reminder delivery metadata. Patient and clinical versions retain prior and new values, including identifying/contact and clinical values. Appointment, archive, and other free-text notes/reasons may contain additional personal or clinical information; appointment cancellation, archive, and other supplied reasons are also copied into audit records. The clinic logo setting stores a path to an external image rather than the image itself. UniSMS credentials remain a separate DPAPI `CurrentUser` file under `%LocalAppData%\Golddie`; no credential contents were accessed. Theme preferences are per Goldi staff ID under the shared Windows profile. Device readings are represented as ordinary vital-sign data; no separate persisted hardware entity was found.
- **Storage and copies:** The selected runtime path maps Production to `%ProgramData%\Goldi\clinic.db` and Development to `%LocalAppData%\Goldi-Fresh\clinic.db`. SQLite, local backups, safety copies, and temporary copies are plaintext. Backup creation uses SQLite's online backup API and still accepts any operator-selected destination. The public restore target is now constrained to the active deployment database (Phase 3D-1). Phase 3D-2 performs scoped cleanup after safe handled operations; crash leftovers and recovery artifacts remain because their recoverability cannot be established from age or filename.
- **History, audit, and reports:** Record history is available through the service to any authenticated role, including Staff; its public repository method has no authorization check of its own. Audit-log service reads require administrator authorization. No app workflow for editing/deleting audit or version rows, no retention/purge workflow, and no patient-read, history-read, report-generation, print, or export audit events were found. Report data services require an authenticated session but impose no separate export role. Previews are in-memory; PDF output uses Microsoft Print to PDF and operator-selected Save Output As. Goldi does not manage saved PDFs, print spool retention, or printed copies.
- **Prioritized findings:** **High** — plaintext clinic and backup data depends on effective Windows ACLs and device protection; neither actual ACLs nor device-encryption state were verified. **High** — installer/setup ACL creation and verification are absent. **High** — local backups are plaintext and may be placed in arbitrary selected folders; external encryption policy and destination approval are unresolved. **High** — `RecordVersionRepository.GetByRecordAsync` is public and has no authorization check, while the normal history service allows every authenticated role. **Medium** — history/audit retention, read/export audit, and tamper-resistance policy are undefined. **Medium** — PDFs and physical copies leave Goldi's control, and spooler/export file protections are unverified. The Phase 3D-1 public restore-target finding and Phase 3D-2 handled temporary-cleanup finding are addressed; crash leftovers remain intentionally retained.
- **Deployment controls and recommendations:** The project contains no application manifest requiring administrator elevation and no source implementation for Windows ACL configuration. Keep daily Goldi operation under the dedicated standard Windows account; installer/setup must create the production and backup directories with the approved ACLs and protect Program Files. Use full-volume encryption and approved encrypted external backup storage, with documented recovery/key custody. Validate effective ACL inheritance, SQLite sidecar access, backup and restore artifact access, and denial for a separate standard Windows account on a disposable Windows deployment.
- **Outstanding decisions:** Confirm device encryption and recovery-key custody; implement/verify the approved ACLs; approve local and external backup access/destinations, encryption/key recovery, schedule, frequency, and retention; define recovery if the computer or Windows/DPAPI identity is unavailable; approve patient-history readers, read/export audit scope, and audit/history retention/deletion; set PDF, printer, spooler, and paper-handling rules. Do not change database encryption, credential storage, authorization, or retention without separate approval.
- **Verification evidence:** Source inspection only. No tests or build were run for this audit. No real database, backup, credential, machine ACL, PDF, or patient record was opened or created; no deployment behavior was exercised.
- **Next recommended action:** Approve the data-at-rest, ACL, backup retention/destination, report-export, and history-retention policies before implementing protections or validating them on the dedicated computer.

#### Phase 3D-1 — Restore and backup path protection

- **Status:** Implemented; automated verification completed. Phase 3D and Phase 3 remain In Progress.
- **Restore boundary:** The public application restore checks the requested target against the active `DatabaseDeploymentConfiguration` before any restore files are touched. Development and Production continue to map only to their approved `clinic.db` paths. Path comparison uses normalized full paths, slash normalization, and case-insensitive equality; similar prefixes or sibling filenames do not match. An unexpected-target rejection performs no database/file write and is not itself recorded in the database audit log; accepted restore operations retain their existing audit behavior. Explicit-target restore and startup recovery methods are internal for maintenance and recovery workflows.
- **Recovery behavior:** Candidate validation, safety backup, recovery journal, rollback, interrupted-restore recovery, SQLite sidecar archival, and retention of unresolved artifacts remain in the existing restore implementation.
- **Backup destinations:** Backup creation continues to use the operator-selected destination directory. The local approved destination remains `%ProgramData%\Goldi\Backups\`; external encrypted storage remains supported without a hard-coded drive path or allowlist. The clinic/team must still approve the external destination policy, encryption method/key recovery, schedule, and retention.
- **Verification evidence (2026-12-12):** Focused restore, backup, validation, maintenance coordinator, and isolated backup/restore tests passed **127/127**. Broader solution suite excluding `UniSmsCredentialServiceTests` passed **807/807**. Full solution build succeeded with **0 warnings and 0 errors**. Tests use temporary deployment roots and synthetic SQLite databases; no manual verification was performed.

#### Phase 3D-2 — Temporary files and recovery artifact protection

- **Status:** Implemented; automated verification completed. Phase 3D and Phase 3 remain In Progress.
- **Temporary validation copies:** Cleanup removes only the operation's known `validation-copy.db` and SQLite sidecars that did not exist before validation, after the SQLite connection is closed. It removes the containing directory only when it is empty, is a direct child of the system temp directory, and is not a reparse point. Pre-existing sidecars and unrelated files are preserved; cleanup failures are reported as validation failures.
- **Backup temporary files:** Handled failures before the pending marker is created remove the operation's temporary database, its known SQLite sidecars, and temporary manifest. When pending-marker creation begins, the marker and associated files are conservatively retained, including if marker creation itself fails. There is no age-based or startup cleanup.
- **Restore and crash artifacts:** Safety backups, rollback candidates, replaced originals, archived WAL/SHM files, and recovery journals remain retained. Unresolved journal references and files are never scanned or deleted. Crash leftovers are not cleaned automatically because their recoverability cannot be proven from filename or age alone. SQLite sidecars are handled only by the active operation while maintenance is held.
- **Policy decisions:** No retention period or cleanup schedule is introduced. Backup destination, external encryption/key recovery, and retention policies still require clinic/team approval.
- **Verification evidence (2026-12-12):** Focused temporary-file, backup, validation, restore, and recovery tests passed **110/110**. Broader solution suite excluding `UniSmsCredentialServiceTests` passed **810/810**. Full solution build succeeded with **0 warnings and 0 errors**. Tests used temporary directories and synthetic SQLite databases; no manual verification was performed.
#### Phase 3D-3 — Data protection policy and operational safeguards audit

- **Status:** Read-only audit completed. Phase 3D and Phase 3 remain In Progress.
- **Windows storage:** Source confirms strict Development/Production path mapping. Program Files installation and the standard-account ACL model are approved designs, but no installer, ACL setup, or effective-permission validation was found. Whether ordinary Windows accounts can access patient files on an actual machine is unverified; Goldi roles do not isolate the shared Windows identity.
- **Encryption and keys:** Source configures no SQLite or backup encryption. UniSMS uses DPAPI `CurrentUser` with application entropy; no credentials were accessed. BitLocker/device encryption and recovery-key custody are unverified and not managed by Goldi. DPAPI account/profile-loss recovery is not documented or tested. External backup encryption and key custody remain unapproved.
- **Backup and recovery policy:** Backup destination is operator-selected; schedule, local retention, external frequency/device, encryption, key recovery, responsible operator, computer-failure recovery, and Windows/DPAPI identity recovery are not decided. Synthetic backup/restore tests do not establish that a production copy can be restored. Require an approved procedure and recorded disposable restore drill before production use.
- **History and audit:** Normal history service access is authenticated-role-wide, including Staff; the public `RecordVersionRepository` query has no authorization check. Audit-log service reads require Admin/SuperAdmin authorization. Snapshots retain changed patient/contact/consent, pregnancy, prenatal, vital-sign, lab, appointment, and note/reason values. No app deletion/edit path or retention/purge policy for audit/history rows was found. No patient/history read, report, print, or export audit event was found. Direct SQLite file access is outside these application gates.
- **Reports and printing:** Report data services require an authenticated session but no dedicated export role. Preview documents are composed in memory. WPF sends ordinary print jobs to a Windows queue; Save as PDF uses Microsoft Print to PDF and a Windows Save Output As dialog. Goldi does not choose, track, or clean the PDF path and does not manage the spooler or physical copies. Printer/spool settings and exported-file ACLs were not inspected. No patient-confidentiality handling warning was found in report UI source.
- **Clinic/team approvals required:** Approve history-reader roles and field visibility; history/audit retention, deletion, and tamper-resistance; patient-read/export audit scope; backup schedule, destinations, access, encryption, keys, retention, and operator; device-encryption and recovery-key policy; computer/account/DPAPI recovery; PDF, printer, spooler, and paper handling. No periods, paths, or schedules are inferred here.
- **Prioritized next phases:** (1) Obtain the above policy decisions and name owners before implementing controls. (2) Complete Phase 1 installer/setup ACL implementation and verify standard-account access and denial for a separate ordinary account on a disposable deployment. (3) Approve and implement a Phase 3E history/audit authorization, retention, and read/export auditing plan. (4) Complete Phase 5 backup schedule, external-copy/key policy, documented computer/account recovery, and repeatable restore drills. (5) Complete report-export/print handling safeguards and deployment checks, then proceed with the existing migration/release phases. Phase 3D-1 and 3D-2 implementation records remain separate; this audit is not implementation evidence.
- **Verification evidence (2026-12-12):** Source and documentation inspection only. No tests/build were run for this read-only audit. No real database, patient record, backup, exported report, credential, Windows ACL, device encryption setting, or printer configuration was accessed. Installer, account isolation, disaster recovery, and print handling remain unverified.

### Phase 4 — Database Initialization and Migration

- **Status:** Not Started
- **Objective:** Verify first-run initialization, upgrades, preservation, and recovery before deployment.
- **Tasks and verification criteria:** Test fresh initialization and first-admin setup; test supported migrations/backfills using synthetic prior-version databases; verify backups/recovery and failure behavior; prove an existing database is never replaced by installation or update.
- **Decisions still required:** Operational approval for startup migrations, backup-before-upgrade policy, and recovery/operator authority.
- **Completion evidence:** Recorded results and fixture versions/locations for disposable databases only, including preservation and recovery outcomes.
- **Next recommended action:** Define synthetic fresh and prior-version fixtures and the migration test matrix.

### Phase 5 — Backup and Restore

- **Status:** Not Started
- **Objective:** Establish a safe, usable backup and restore procedure for the clinic computer.
- **Tasks and verification criteria:** Define destination, retention, access restrictions, and operator steps; validate backup integrity and restoration with disposable databases; test recovery instructions and confirm no real clinic data is used.
- **Decisions still required:** Backup destination, retention period, responsible operator, encryption/key custody, and restore approval process.
- **Completion evidence:** Approved procedure plus recorded synthetic backup/restore validation and access checks.
- **Next recommended action:** Propose a backup policy consistent with the dedicated-computer storage and ACL model.

### Phase 6 — Release Configuration

- **Status:** Not Started
- **Objective:** Make publishing portable and retain the agreed Windows x64 package settings.
- **Tasks and verification criteria:** Make build inputs portable and resolve the absolute `.editorconfig` reference; verify native SQLite behavior for single-file output; keep trimming disabled unless separately validated; retain Release, `win-x64`, self-contained, and `D:\goldi-publish\` settings.
- **Decisions still required:** Native-library extraction configuration after Windows validation; supported Windows minimum and signing identity.
- **Completion evidence:** Reviewed project/profile configuration and successful portable Release build/publish evidence, recorded in the publish plan.
- **Next recommended action:** Resolve the absolute `.editorconfig` reference and determine the clean-machine validation setup.

### Phase 7 — Release Testing

- **Status:** Not Started
- **Objective:** Prove the release package works on a clean Windows x64 computer without .NET installed.
- **Tasks and verification criteria:** Build and publish; inspect package contents; test launch, first-run setup, authentication, database access, and migrations on a clean Windows x64 environment; confirm database preservation. Use disposable databases and do not send real SMS.
- **Decisions still required:** Test machine/environment and approved test account/data; whether a non-delivery SMS test path is needed.
- **Completion evidence:** Dated test record, package inspection results, build warnings/errors, and known limitations.
- **Next recommended action:** Complete Phase 6 and prepare an isolated clean-machine test plan.

### Phase 8 — Installation and Documentation

- **Status:** Not Started
- **Objective:** Give clinic operators safe, repeatable install and data-management instructions.
- **Tasks and verification criteria:** Prepare installation, first-run, operator, backup, restore, and update instructions; verify the instructions against the tested package and ensure update/uninstall steps preserve databases.
- **Decisions still required:** Installer/distribution method, update and rollback process, operator responsibilities, and approved installation directory.
- **Completion evidence:** Reviewed operator documentation validated by following it in a disposable environment.
- **Next recommended action:** Draft documentation after the tested install and data paths are settled.

### Phase 9 — GitHub Release

- **Status:** Not Started
- **Objective:** Publish an approved, verifiable release package.
- **Tasks and verification criteria:** Finalize version and release notes; verify package, signature (if used), and checksums; obtain release approval; publish the GitHub release only after approval.
- **Decisions still required:** Versioning, signing/publisher identity, release owner, and final approval authority.
- **Completion evidence:** Approved release record with published artifact identifiers and matching checksums.
- **Next recommended action:** Defer until Phases 1–8 are complete and the release package has explicit approval.

## Current next steps

1. Obtain clinic/team decisions and owners for the open Phase 3D-3 items: ACLs, encryption/key recovery, backup/recovery operations, history/audit access and retention, read/export auditing, and report handling.
2. Implement and validate installer/setup ACLs under Phase 1 using a disposable deployment and a separate standard Windows account.
3. Define the approved backup schedule, retention, external-copy method, and disaster/DPAPI recovery procedure; validate restoration with disposable databases under Phase 5.
4. Prioritize the approved Phase 3E access, audit, and retention safeguards before production release; continue remaining migration, release, and installation phases with evidence recorded here and in [PUBLISH_PLAN.md](PUBLISH_PLAN.md).
