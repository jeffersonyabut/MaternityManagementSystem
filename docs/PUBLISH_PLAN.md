# Goldi Publish Plan

This document is the repository's source of truth for Goldi release preparation. Update it after every publishing-related task with evidence, actual results, unresolved issues, and the next recommended task. Do not use conversation history as the status record.

## Project

- **Product:** Goldi
- **Application:** WPF desktop clinic management system
- **Framework:** .NET 10 for Windows
- **Data:** SQLite with Entity Framework Core
- **UI:** Material Design in XAML
- **Architecture:** Offline-first desktop application
- **Target deployment:** Windows x64
- **Intended publish format:** Self-contained, single-file executable

## Current Status

**Release readiness: Not ready for deployment.** Source configuration is close to the requested publish format, but production data location and access policy, profile corrections, native SQLite single-file validation, security review items, and fresh-install/migration testing remain unresolved or unverified.

This plan was initialized from a read-only repository audit on 2026-11-30. No build, publish, application launch, migration, or database access was performed for that audit or this documentation task.

### Database isolation

- Current development database: `%LocalAppData%\Goldi-Fresh\clinic.db` (source: `ClinicDbContext.GetDefaultDatabasePath()`).
- Legacy database: `%LocalAppData%\Golddie\clinic.db`.
- The legacy database must remain untouched.
- The current development database path is intentional and must not be silently changed.
- Do not access, migrate, overwrite, move, or delete production or legacy database files during release preparation without explicit authorization.
- Startup currently runs recovery against the centralized default path and applies EF Core migrations. This was inspected in source only; it was not executed.

### Existing publishing configuration

`MaternityManagementSystem/Properties/PublishProfiles/FolderProfile.pubxml` currently specifies Release, `win-x64`, self-contained, single-file, and ReadyToRun publishing.

Findings requiring follow-up:

- `PublishDir` is the absolute path `D:\golddieversion1`.
- The profile target framework (`net10.0-windows`) does not exactly match the app project target (`net10.0-windows10.0.19041.0`).
- SQLite supplies a native library; native-library inclusion/extraction for single-file publishing needs configuration review and Windows validation.
- Trimming is not enabled. Keep it disabled unless WPF, EF Core, and application behavior are explicitly tested with trimming.
- Startup currently displays `ex.ToString()` in its error dialog. Replace raw exception display with a safe message and suitable redacted diagnostics before deployment.
- The app project contains an absolute `.editorconfig` reference under `D:\Thesis\...`; make it repository-relative or remove the stale reference before relying on clean-machine builds.

### Security and deployment requirements

- Decide the production database location and narrowly scoped Windows ACLs before storing real patient data.
- Protect real patient data and review that SQLite database contents are not encrypted at rest by the current EF Core SQLite configuration.
- Review and validate backup, integrity validation, restore, and recovery procedures before deployment.
- Verify authentication, authorization, and first-administrator setup in the intended install and Windows-account model.
- UniSMS credentials use DPAPI `CurrentUser` protection. Verify the identity that saves and reads credentials, especially for background reminder dispatch.
- Do not send real SMS messages during testing without explicit authorization.
- No hardcoded UniSMS API key/password was found in the source reviewed. Credential storage and application identity still need deployment validation.
- UniSMS credentials and theme preferences currently use `%LocalAppData%\Golddie`, while the development database uses `Goldi-Fresh`. Do not inspect or adopt existing files implicitly; decide whether these settings should retain this identity or move under a production Goldi identity through an authorized, documented process.

## Decisions and Open Questions

### Confirmed decisions and instructions

- The product is Goldi, an offline-first WPF clinic management application for Windows x64.
- The intended deployment is a self-contained, single-file executable.
- `%LocalAppData%\Goldi-Fresh\clinic.db` is the current development database path and must not be silently changed.
- `%LocalAppData%\Golddie\clinic.db` is legacy data and must remain untouched.
- No production or legacy database access, migration, overwrite, move, or deletion is authorized by this plan.
- Do not publish or deploy until release preparation is explicitly requested.
- Do not send real SMS during testing without authorization.

### Recommendations (not approved decisions)

- For a machine-wide shared clinic database, evaluate `%ProgramData%\Goldi\clinic.db` with an explicit NTFS ACL for the approved clinic Windows group; do not store the live database under Program Files or on a network share.
- If Goldi is intentionally isolated per Windows user, evaluate `%LocalAppData%\Goldi\clinic.db` instead.
- Keep trimming off. For single-file SQLite support, evaluate `IncludeNativeLibrariesForSelfExtract=true` and verify extraction on a clean Windows x64 machine with the intended endpoint protection and temp-directory policy.
- Use a safe, repository-local publish output directory and align the profile TFM with the project TFM.
- Back up and validate production data before any authorized migration or first launch that can migrate the database.
- Replace raw startup exception display with a generic user message plus protected, redacted diagnostics.

### Pending decisions and questions

- **Clinic Windows-account model (not selected):**
  1. One shared Windows account, with separate Goldi Admin and Nurse/Midwife accounts; or
  2. Separate Windows accounts for each clinic staff member.
- Is the production database per Windows user or shared across Windows accounts on one clinic computer?
- If shared, which Windows group receives database read/write access, and who administers that ACL?
- Which Windows identity will save the DPAPI-protected UniSMS key and run reminder dispatch? `CurrentUser` protection does not automatically share the key across Windows accounts.
- Should production credentials and theme preferences remain in the legacy-named `%LocalAppData%\Golddie` location or use a new Goldi-specific location? Any transfer requires separate authorization and must not touch the legacy database.
- What is the approved production installation directory, publisher/signing identity, update method, and rollback method?
- What is the approved operational policy for startup migrations, backup retention, restore approval, and recovery testing?
- Is Windows 10 version 2004/build 19041 an acceptable minimum, consistent with the current application TFM?

## Phased Publishing Checklist

Statuses are **Not Started**, **In Progress**, **Blocked**, or **Completed**. A task is Completed only when its stated verification evidence has been collected and recorded. Source edits alone are not verification.

### 1. Project and repository readiness

- **Inspect solution, target framework, dependencies, and repository build references — Completed.** Notes: source review on 2026-11-30 found app TFM `net10.0-windows10.0.19041.0`, WPF, EF Core SQLite, Material Design, and an absolute `.editorconfig` item reference. No release build was run.
- **Make repository build inputs portable and confirm a clean Release build — Not Started.** Notes: absolute `.editorconfig` reference remains; clean-machine build evidence is absent.
- **Confirm supported Windows versions and x64 deployment assumptions — Not Started.** Notes: current TFM encodes Windows build 19041; deployment minimum has not been approved or tested.

### 2. Database location and isolation

- **Record and preserve current development path — Completed.** Notes: source confirms `%LocalAppData%\Goldi-Fresh\clinic.db`; no path change was made.
- **Select production database scope and location — Not Started.** Notes: machine-wide `%ProgramData%` vs per-user `%LocalAppData%` depends on the pending clinic Windows-account decision.
- **Prove production path, recovery, maintenance coordination, backup, and restore all target the selected production identity — Not Started.** Notes: current centralized development path and startup recovery were inspected; production identity has not been selected or exercised.
- **Confirm separation from legacy database without opening it — Not Started.** Notes: no legacy database or artifacts were accessed. Any future check must remain source/configuration-only unless database access is separately authorized.

### 3. Security and Windows permissions

- **Review password hashing, session, authorization, and first-admin flow — In Progress.** Notes: source review found PBKDF2-SHA256 (600,000 iterations), in-memory sessions, revalidation of active status/role/security stamp, and reservation-based first-admin setup. Release-mode workflow verification remains outstanding.
- **Decide and verify NTFS ACLs and patient-data protection — Not Started.** Notes: no production path or ACL policy has been selected; SQLite data-at-rest encryption is not present in the reviewed configuration.
- **Review UniSMS DPAPI identity and credential path — In Progress.** Notes: source confirms DPAPI `CurrentUser`; default credential path remains `%LocalAppData%\Golddie`. No credential file was read.
- **Review log and error redaction — Not Started.** Notes: startup shows raw `ex.ToString()`; login writes exception details to debug output. No production logging policy exists in the inspected project configuration.
- **Confirm code signing and distribution trust plan — Not Started.** Notes: no signing configuration was found in the inspected project/profile files.

### 4. Backup and recovery validation

- **Review backup/validation/restore implementation and approval flow — In Progress.** Notes: backup, manifest validation, SQLite integrity checks, restore, and startup recovery code exist. No end-to-end release validation was run.
- **Define backup destination, ACL, retention, and operator procedure — Not Started.** Notes: pending production storage and clinic operational decisions.
- **Validate restore and crash-recovery using disposable synthetic databases only — Not Started.** Notes: must not use production or legacy data; record fixture paths and results before completion.

### 5. Application configuration cleanup

- **Remove or replace absolute developer `.editorconfig` reference — Not Started.** Notes: `MaternityManagementSystem.csproj` references `D:\Thesis\MaternityManagementSystem\MaternityManagementSystem\.editorconfig`.
- **Align credential/preferences app identity with an approved policy — Not Started.** Notes: source uses legacy-named `Golddie`; do not migrate or inspect existing user files without authorization.
- **Sanitize startup exception display and establish redacted diagnostics — Not Started.** Notes: raw exception currently appears in the startup dialog; no application logging configuration was identified.

### 6. Publishing profile corrections

- **Replace absolute `PublishDir` with approved safe output path — Not Started.** Notes: current profile targets `D:\golddieversion1`; no publish was run.
- **Align profile TFM with app TFM and confirm Release/win-x64/self-contained/single-file settings — Not Started.** Notes: desired publish flags are present; target framework strings differ.
- **Decide and document native SQLite single-file extraction settings — Not Started.** Notes: profile does not currently specify native-library self-extraction.
- **Keep trimming disabled unless a separately tested proposal is approved — Completed.** Notes: no trimming property is set in the app project or current publish profile.

### 7. Release build and single-file validation

- **Build Release for `win-x64` with the corrected profile — Not Started.** Notes: no release publish/build was performed during this audit.
- **Inspect publish output for native SQLite and required WPF/resources — Not Started.** Notes: no publish output was generated.
- **Verify self-contained startup on clean Windows x64 without installed .NET runtime — Not Started.** Notes: runtime validation is outstanding; application must not be launched until specifically authorized.

### 8. Fresh-install testing

- **Test install, first database initialization, first-admin setup, and login using a disposable environment — Not Started.** Notes: must not use the production/legacy database; no app launch or database creation occurred.
- **Test permissions, offline behavior, and SMS-disabled behavior — Not Started.** Notes: do not send a real SMS; use mocks or an authorized non-delivery test path.
- **Test uninstall/upgrade behavior without deleting user data — Not Started.** Notes: install/update policy is pending.

### 9. Existing-installation and database migration testing

- **Define a synthetic prior-version database fixture and migration verification — Not Started.** Notes: must not point tests at `%LocalAppData%\Golddie\clinic.db` or production data.
- **Verify rollback and recovery procedure with disposable fixtures — Not Started.** Notes: no migration or restore execution was performed.
- **Approve production migration and backup window — Not Started.** Notes: requires clinic operational approval and a verified backup/restore plan.

### 10. Final deployment package and documentation

- **Prepare operator install, first-run, backup, restore, and update instructions — Not Started.** Notes: this plan is the initial release-progress record; operator instructions are not yet prepared.
- **Review package contents, signature, version, and checksums — Not Started.** Notes: no package exists.
- **Obtain final release approval and deploy — Not Started.** Notes: this plan does not authorize publishing or deployment.

## Progress Log

### 2026-11-30 — Initial plan created from read-only release audit

- **Inspected:** solution/project definitions, current publish profile, centralized database path, startup migration/recovery and first-admin flow, password hashing/authentication/authorization source, UniSMS DPAPI storage, theme preference path, and relevant logging/error handling.
- **Changed:** created `docs/PUBLISH_PLAN.md` only. No application or configuration files were changed for this task.
- **Result:** recorded existing release settings and gaps; preserved `%LocalAppData%\Goldi-Fresh\clinic.db` as the development path; recorded `%LocalAppData%\Golddie\clinic.db` as untouchable legacy data; listed pending account, production storage, permissions, and identity decisions.
- **Verification:** source inspection only. No build, tests, publish, app launch, migration, database creation, or database access was performed.
- **Unresolved:** clinic Windows-account model, production database location/ACL, DPAPI worker identity, user-data protection, signing/distribution, and publish-profile corrections.
- **Next recommended task:** decide whether clinic staff share one Windows account or use separate Windows accounts, then choose the matching production database sharing and ACL model. Do not change the development database path.
