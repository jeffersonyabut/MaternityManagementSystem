# Goldi User Manual

## A. Introduction

Goldi is a clinic management application for maternity clinic teams. It helps staff keep patient details, appointments, pregnancy and prenatal visit records, vital signs, laboratory results, and reports together.

This manual is for teammates using the **Windows x64 testing build**. It explains how to open the supplied portable application, sign in, use the screens available to your account, and carry out test workflows. This build is for testing with synthetic information only. It is not a production clinic release and must not be used for real patient care or real clinic records.

## B. Getting Started

### Receive and open Goldi

1. Obtain the Goldi testing ZIP from the test coordinator.
2. In File Explorer, right-click the ZIP and choose **Extract All**. Extract the complete package to a folder you can access.
3. Keep the extracted files together. Goldi is a portable application, not an installer; there is no Windows setup wizard.
4. Open the extracted folder and find `MaternityManagementSystem.exe`.
5. Double-click the executable to open Goldi. Wait for the sign-in screen or first-run setup screen.

The test coordinator should provide the package ready to use. If Goldi shows a deployment configuration error or the required files appear to be missing, close it and contact the coordinator. Do not change package settings yourself.

### First launch and account setup

On a fresh testing workspace, Goldi opens a guided setup with **Welcome**, **Clinic Info**, **Super Admin Account**, **Review**, and **Complete** steps. The first person setting up that workspace creates its initial SuperAdmin account. Teammates sharing that workspace should use their assigned test accounts; do not independently start another initial setup.

1. Choose **Next** through Welcome.
2. Enter the synthetic clinic name and contact information requested on **Clinic Info**.
3. On **Super Admin Account**, confirm the username (the screen starts with `admin`), enter a test-only password, and enter it again to confirm. The password must be at least 12 characters.
4. Review the clinic information and username. Nothing is saved until you choose **Create Super Admin** on the review step.
5. When setup is complete, choose **Continue to Login** and sign in with the account you just created.

If setup has already been completed for that testing workspace, Goldi opens at **Sign In** instead. The one-time **Super Admin enrollment** screen is intended for a clinic owner or officially designated representative on an existing installation. If it appears during team testing, stop and contact the test coordinator; do not make an attestation unless you are the authorized representative.

### Sign in and sign out

1. Enter your **Username** and **Password** on the Goldi sign-in screen.
2. Choose **Sign In**.
3. If the details are rejected, check the username and password and try again. Five failed attempts can temporarily lock the account for five minutes.
4. To leave Goldi, open the account menu in the upper-right corner, choose **Sign out**, and confirm.

Each teammate should use their own assigned test account. Development test data is stored outside the extracted application folder at `%LocalAppData%\Goldi-Fresh\clinic.db`. It remains there when Goldi is closed and is not reset by extracting the ZIP again. Each Windows user account has its own Development workspace, but teammates using the same Windows account may share the same test data. Use only synthetic data in the assigned testing workspace.

## C. Understanding the Interface

After signing in, the main window has a left navigation sidebar and a central work area. The sidebar contains:

- **Dashboard** — summary cards and appointment information.
- **Patients** — patient search, registration, and profiles.
- **Appointments** — appointment schedule and records.
- **Reports** — report choices and previews.
- **Administration** — available only to administrators; its options depend on your role.

The current page title appears above the work area. Screens commonly show a status message after an action, buttons such as **Save Changes** or **Cancel**, and paging controls for long lists. Use the screen's **Back** button to return to its previous list or profile.

Open the account menu at the top-right to see the signed-in username and role, choose **Appearance** (**System**, **Light**, or **Dark**), or sign out.

## D. Clinical Workflows

All clinical entries in this testing build must use fictional names and synthetic information. Goldi is a record-keeping tool; this manual does not provide clinical guidance or interpret measurements.

### Register and find a patient

1. Choose **Patients** in the sidebar, then choose **Register Patient**.
2. Enter the required **First name** and **Last name**. Add other available details such as date of birth, civil status, contact information, address, and emergency contact as needed for the test.
3. SMS reminder consent is optional. Leave it unchecked for ordinary testing. Do not enter a real phone number or enable real notifications.
4. Choose **Register Patient**. Goldi displays the new patient number when registration succeeds. **Clear Form** clears the entries; it does not save them.
5. To find a patient, return to the patient list and search by patient number, name, or contact. Select **Search** if needed. Use **Previous** and **Next** to move through result pages.
6. Choose **Open Profile** for the selected patient.

### View or update a patient profile

The profile shows personal and contact information, obstetric history, pregnancy records, laboratory results, and patient record history.

1. Open the patient from the **Patients** list.
2. Choose **Edit Patient** to change patient details, then choose **Save Changes**. Fields marked with an asterisk are required.
3. Use the **History** area to review recorded changes. Where a **History** button appears beside a pregnancy, laboratory result, or vital-sign record, use it to review that item's history.
4. Use **Back to Patients** to return to the patient list.

### Record a pregnancy

1. Open the patient's profile and choose **Add Pregnancy Record**.
2. Enter the displayed pregnancy information, such as status, last menstrual period, estimated due date, and—when applicable—pregnancy end, outcome, delivery method, infant counts, complications, or notes.
3. Choose **Save Pregnancy**. Use **Cancel** to leave without saving.
4. To update a pregnancy, use its **Edit** action on the patient profile. Use **History** if available to review recorded changes.

### Record a prenatal visit or consultation

In Goldi, a prenatal consultation is recorded as a **prenatal visit** attached to a pregnancy.

1. From the patient profile, choose **View Prenatal Visits** for the relevant pregnancy.
2. Choose **Add Visit**.
3. Enter the **Visit Date** and any clinical notes, then choose **Save Visit**.
4. The visit appears in **Visit History**. Use **Edit** to update a visit or **Generate Visit Report** to prepare a report for that visit.

### Record vital signs

1. From a prenatal visit, open **Vital Signs**.
2. Choose **Record Vital Signs**.
3. Enter the measurements from the synthetic test scenario. You may enter measurements manually. At least one measurement is required; systolic and diastolic blood pressure must be entered together.
4. Add notes if needed, then choose **Save Vital Signs**. Follow any validation message shown by Goldi.
5. Use **Edit**, **History**, or **Archive** beside a measurement when those actions are available. Archiving is not the same as editing; use it only for the assigned test scenario.

**Measure using Device** starts a measurement from the vital-sign form. If the dialog asks you to connect, choose **Refresh ports**, select the supplied ESP32 port, and choose **Connect to ESP32**. Follow the on-screen instruction to place your finger on the sensor and keep it still. Review the readings; choose **Transfer measurements** to put eligible readings into the vital-sign form, then choose **Save Vital Signs** to record the form. Choose **Close** to leave without transferring, or **Measure again** to repeat the capture.

This workflow is separate from **Hardware Diagnostics**. The measurement dialog captures readings for the open prenatal visit. The administrator-only Hardware Diagnostics screen lets you refresh and select a COM port, connect or disconnect, and monitor ESP32 sensor and message status; it does not save clinical records. The measurement preview also shows blood-pressure values generated as synthetic demonstration data, not readings measured by the device. Never treat or record those values as real clinical measurements. Use device features only with a test device supplied for the session. Manual measurement entry remains available.

### Record laboratory results

1. Open the patient's profile and choose **Add Laboratory Result**.
2. Enter the test name and choose the applicable status: **Requested**, **Awaiting Result**, or **Resulted**.
3. Enter the requested date when required. A test date is required for **Awaiting Result** and **Resulted**. Enter a result when the status is **Resulted**. Unit, reference range, notes, and prenatal visit association are optional.
4. Choose **Save Laboratory Result**. Use **Edit** to update a result. Status changes move forward from Requested to Awaiting Result to Resulted; Goldi does not allow a result to move backward.

### Manage appointments

1. Choose **Appointments**, then **Schedule Appointment**.
2. Search for and select a registered patient. The pregnancy association is optional.
3. Enter the required appointment date, start time, and purpose. An end time and additional notes are optional; Goldi uses the displayed default duration when no end time is entered.
4. Choose **Schedule Appointment**. Goldi begins the appointment as **Scheduled**.
5. In the appointment list, use search, date, and status filters to find records. **View Details** opens the record; **Manage** opens its editable actions.
6. In **Manage Appointment**, use **Save Changes** for ordinary edits and status updates. **Mark Arrived** records attendance. Cancellation and archiving require a reason. Archived appointments are removed from the active overview. If correcting a **No-show** to **Completed**, provide the requested correction reason.

Appointment status options shown in Goldi include **Scheduled**, **Confirmed**, **Completed**, **Cancelled**, and **No-show**. Use the status that matches the assigned synthetic test scenario; do not invent clinical or attendance facts.

## E. Administration Workflows

### Role permissions

| Role | Available administration actions |
|---|---|
| **Staff** | Use the Dashboard, Patients, Appointments, and Reports areas. Staff do not have the administration screens for accounts, audit logs, system settings, reminder monitoring, or hardware diagnostics. |
| **Admin** | Has the Staff workspace and can manage Staff accounts. Admins can also access Audit Log Management, System Settings, SMS Reminder Monitoring, and Hardware Diagnostics. Admins cannot manage Admin accounts or create Super Admin accounts. |
| **SuperAdmin** | Has the administrator features and can manage both Admin and Staff accounts. Super Admin accounts are not created through Staff Management. |

If an option is not visible, your account may not have permission. Ask a Super Admin or the test coordinator; do not try to use another person's account.

### Manage staff accounts

1. Open **Staff Management** (Admin) or **Account Management** (SuperAdmin).
2. Search by username or filter by role and account status.
3. Choose **Add Staff Account** or **Add Account**, enter a unique username, a password of at least 12 characters, confirm the password, and choose an allowed role. An Admin can add Staff; a Super Admin can add Admin or Staff.
4. To change an account, select it and choose **Edit**. Use **Activate** or **Deactivate** to change its status, or **Reset Password** to set a new password when authorized.
5. Goldi prevents changing the current account's active status or resetting its password from this screen. Do not deactivate a test account unless the test coordinator has arranged another administrator account.

### System settings and reminders

Only Admin and Super Admin accounts can open **System Settings**. The screen includes clinic profile and logo information, default appointment duration, notification and reminder settings, and regional time/date display preferences. Make changes only when they are part of the assigned test; use **Save Changes** to save settings.

The settings screen also includes UniSMS API key actions and **Send Test SMS**. **Do not save or remove real credentials, enable real notifications, or choose Send Test SMS during team testing.** A test message is a real manual send and may use a credit. The administrator-only **SMS Reminder Monitoring** screen displays locally recorded reminder statuses; **Provider accepted** does not mean that a recipient received a message.

### Audit logs

1. Open **Audit Log Management**.
2. Search by username, action, entity, or details. You can also filter by staff account, action, entity type, and date range.
3. Choose **Apply** to use the filters, **Clear Filters** to reset them, or **Refresh** to reload the list.
4. Select a row and choose **View Details** to review its details. Audit records are read-only in this screen. Use **Previous** and **Next** to page through results.

### Reports, previews, and printing

The **Reports** area includes **Patient Master List**, **Individual Patient Record**, **Prenatal Care Report**, **Laboratory Results Report**, **Appointment Report**, **Pregnancy Summary**, and **Clinic Activity Report**. Choose a report, enter any requested filters, and choose **Generate Report**. Individual Patient Record first asks you to select a registered patient.

Reports open in a preview. Choose **Save as PDF**; Goldi sends the report directly to Windows' **Microsoft Print to PDF** printer and Windows opens a **Save Output As** dialog. Choose an approved test folder and save the PDF there. This action does not open a printer-selection screen; if Microsoft Print to PDF is unavailable or export fails, contact the test coordinator. Choose **Print** to open the regular Windows print dialog and select an available printer there. Reports and printed copies can contain sensitive information: in team testing, use only synthetic data, save files only in the approved test location, and collect printouts after testing.

### Create or restore a test backup

Only Admin and Super Admin accounts can use these actions in **System Settings**.

1. **Create Backup:** choose **Create Backup**, select an approved test folder, and wait for Goldi's completion message. Goldi creates and validates the backup. Backup files are not encrypted, so use synthetic data only and do not share a backup casually.
2. **Restore Database:** choose **Select Backup (.db)**, choose a Goldi backup, and select **Validate Backup**. Review the validation result. If the package is unsigned, Goldi asks you to acknowledge that its origin and authenticity have not been cryptographically verified.
3. Choose **Restore Clinic Database** only when the test coordinator has asked you to restore a known synthetic test backup. Confirm the warning only if you intend to replace the current test data. Goldi creates and verifies a separate safety backup first, but the selected restore still replaces the current test data.

If you are unsure about a backup, its source, or the effect of a restore, cancel and ask the test coordinator.

### Hardware diagnostics

Administrators can open **Hardware Diagnostics**, select a COM port, choose **Refresh ports** if needed, and connect or disconnect. The screen monitors ESP32 sensor messages and device status; it does not save clinical records. Use it only with the test device supplied for the session.

## F. Common Tasks and Tips

- Use the search box or filters on the current screen; many lists update as you type, and some require **Search** or **Apply**.
- Use **Save**, **Register**, **Schedule**, or **Create** to commit a form. **Cancel** leaves the workflow without saving; **Clear Form** removes entered values from that form.
- Read the status message after saving. If Goldi asks for a required field or displays a validation message, correct the named field and try again.
- Use the screen's **Back** button to return to the previous list or profile. Use the sidebar to go to a different main area.
- Sign out from the account menu when finished. Do not leave a shared test computer signed in.
- Do not enter real patient information, use real clinic accounts, or send SMS in this testing build.

## G. Testing Guide for Teammates

Use fictional names and other synthetic details throughout. Do not use real patient records, real contact numbers, real UniSMS credentials, or real SMS recipients.

### Clinical user scenario

1. Sign in with a test Staff account.
2. Register a synthetic patient and note the patient number shown by Goldi.
3. Search for that patient and open the profile; edit a harmless test field and review the history area.
4. Add a pregnancy record, then add a prenatal visit.
5. Record synthetic vital signs manually and review the visit's vital-sign list.
6. Add a laboratory result using the Requested status; if the scenario calls for it, advance through Awaiting Result to Resulted with synthetic values.
7. Schedule an appointment for the synthetic patient, then use **View Details** and **Manage** to exercise the assigned status and attendance actions.
8. Open an available report and review its preview. Do not print or save patient-level reports outside the approved test location.

### Administrative user scenario

1. Sign in with the assigned Admin or SuperAdmin test account.
2. Create a test Staff account with a unique username and test-only password. If you are a SuperAdmin, you may also test creation of an Admin account.
3. Exercise search, role/status filters, edit, password reset, and activation/deactivation using test accounts arranged for this purpose. Keep at least one working administrator account.
4. Review Audit Log Management and locate actions performed during the scenario.
5. Generate a report using synthetic data.
6. If assigned, create a backup in the approved test folder and restore only a known synthetic test backup after confirming the replacement warning.
7. Leave SMS settings and **Send Test SMS** untouched. Use hardware diagnostics only if the test coordinator supplied a test device.

## H. Common Problems

- **Goldi does not open or reports a deployment configuration problem:** confirm you extracted the complete package. If the message remains or a required file is missing, close Goldi and contact the test coordinator. Do not alter package settings.
- **Goldi reports that database initialization failed:** close the message and contact the test coordinator. Do not retry against another data set or change system settings.
- **Sign-in fails:** check the username and password. If five failed attempts caused a temporary lock, wait five minutes before trying again. If the account is inactive or you still cannot sign in, ask an administrator.
- **A screen or button is missing:** your role may not have permission. Ask an administrator to confirm which account you should use.
- **Goldi says information is required or invalid:** fill the fields marked with an asterisk, check the values named in the message, and try again.
- **A save does not complete:** read the message shown on the screen. Check required fields and confirm that the action finished before leaving the page. If the problem continues, note the screen and message and contact the test coordinator.
- **A second Goldi window says the application is already running:** use the existing Goldi window.

### Reporting a bug

When reporting a problem, include the screen or feature, the steps you took, what you expected, what actually happened, the exact error or status message, and whether you can reproduce it. Do not include real patient information, passwords, API credentials, or other sensitive information in a report or screenshot.

## I. Quick Reference

- Extract the entire ZIP; Goldi is a portable application, not an installer.
- Open `MaternityManagementSystem.exe` from the extracted folder.
- Use only synthetic test information.
- Required fields have an asterisk; use the screen's save button and read its status message.
- Staff use clinical/workspace screens. Admin and SuperAdmin have additional administration screens; only SuperAdmin can manage Admin accounts.
- Do not use real SMS credentials or **Send Test SMS**.
- Restore replaces the current test data. Restore only a known synthetic backup when assigned.
- Sign out when finished and contact the test coordinator if setup, configuration, or saving fails.
