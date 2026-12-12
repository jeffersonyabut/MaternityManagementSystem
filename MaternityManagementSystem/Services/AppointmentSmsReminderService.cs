using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;

namespace MaternityManagementSystem.Services;

public sealed record AppointmentSmsReminderSchedule(
    DateTime AppointmentAtUtc,
    DateTime Advance3DayAtUtc,
    DateTime Final24HourAtUtc);

public sealed class AppointmentSmsReminderService
{
    public const string ClinicTimeZoneId = "Singapore Standard Time";

    private static readonly SemaphoreSlim ReconciliationGate = new(1, 1);
    private static readonly TimeZoneInfo ClinicTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById(ClinicTimeZoneId);

    private readonly AppointmentSmsReminderRepository _reminderRepository;
    private readonly SystemSettingRepository _systemSettingRepository;
    private readonly RegionalSettingsService? _regionalSettingsService;
    private readonly DateTime _applicationStartedAtUtc;

    public AppointmentSmsReminderService(
        AppointmentSmsReminderRepository reminderRepository,
        SystemSettingRepository systemSettingRepository,
        RegionalSettingsService? regionalSettingsService = null,
        DateTime? applicationStartedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(reminderRepository);
        ArgumentNullException.ThrowIfNull(systemSettingRepository);

        _reminderRepository = reminderRepository;
        _systemSettingRepository = systemSettingRepository;
        _regionalSettingsService = regionalSettingsService;
        _applicationStartedAtUtc = TreatAsUtc(applicationStartedAtUtc ?? DateTime.UtcNow);
    }

    public DateTime ApplicationStartedAtUtc => _applicationStartedAtUtc;

    public static AppointmentSmsReminderSchedule CalculateSchedule(
        DateOnly appointmentDate,
        TimeOnly appointmentStartTime)
    {
        DateTime clinicLocalAppointment = DateTime.SpecifyKind(
            appointmentDate.ToDateTime(appointmentStartTime),
            DateTimeKind.Unspecified);

        DateTime appointmentAtUtc = TimeZoneInfo.ConvertTimeToUtc(
            clinicLocalAppointment,
            ClinicTimeZone);

        return new AppointmentSmsReminderSchedule(
            appointmentAtUtc,
            appointmentAtUtc.AddHours(-72),
            appointmentAtUtc.AddHours(-24));
    }

    public static DateTime TreatAsUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Unspecified => DateTime.SpecifyKind(
                value,
                DateTimeKind.Utc),
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
    }

    public async Task ReconcileAppointmentAsync(
        int appointmentId,
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (appointmentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(appointmentId));
        }

        DateTime now = TreatAsUtc(nowUtc ?? DateTime.UtcNow);
        await ReconciliationGate.WaitAsync(cancellationToken);
        try
        {
            await ReconcileAppointmentCoreAsync(
                appointmentId,
                now,
                cancellationToken);
        }
        finally
        {
            ReconciliationGate.Release();
        }
    }

    public async Task ReconcilePatientAsync(
        int patientId,
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (patientId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patientId));
        }

        await ReconcileManyAsync(nowUtc, patientId, cancellationToken);
    }

    public Task ReconcileAllAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        return ReconcileManyAsync(nowUtc, null, cancellationToken);
    }

    public Task<List<AppointmentSmsReminder>> GetEligiblePendingDueAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default) =>
        GetEligiblePendingDueCoreAsync(
            nowUtc,
            cancellationToken,
            reconciliationAlreadyCompleted: false);

    internal Task<List<AppointmentSmsReminder>> GetEligiblePendingDueAfterReconciliationAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default) =>
        GetEligiblePendingDueCoreAsync(
            nowUtc,
            cancellationToken,
            reconciliationAlreadyCompleted: true);

    private async Task<List<AppointmentSmsReminder>> GetEligiblePendingDueCoreAsync(
        DateTime? nowUtc,
        CancellationToken cancellationToken,
        bool reconciliationAlreadyCompleted)
    {
        DateTime now = TreatAsUtc(nowUtc ?? DateTime.UtcNow);

        // Reconciliation applies catch-up policy after settings are re-enabled.
        if (!reconciliationAlreadyCompleted)
        {
            await ReconcileAllAsync(now, cancellationToken);
        }

        if (!await AreGlobalReminderSettingsEnabledAsync(cancellationToken))
        {
            return [];
        }

        List<AppointmentSmsReminder> due =
            await _reminderRepository.FindPendingDueAsync(now, cancellationToken);

        return due
            .Where(reminder =>
                HasUsablePhilippineMobileNumber(
                    reminder.Appointment.Patient.ContactNumber) &&
                (IsMissedFollowUp(reminder.ReminderType)
                    ? reminder.Appointment.Status == "No-show" &&
                      reminder.Appointment.AttendanceStatus == AppointmentAttendanceStatus.NotRecorded &&
                      reminder.Appointment.NoShowDetectedAtUtc ==
                      reminder.NoShowDetectedAtUtcSnapshot &&
                      reminder.ScheduledAtUtc >= _applicationStartedAtUtc
                    : CalculateSchedule(
                        reminder.Appointment.AppointmentDate,
                        reminder.Appointment.StartTime).AppointmentAtUtc > now))
            .ToList();
    }

    public async Task<bool> AreGlobalReminderSettingsEnabledAsync(
        CancellationToken cancellationToken = default)
    {
        bool smsEnabled = await ReadBooleanSettingAsync(
            SystemSettingKeys.Notifications.SmsEnabled,
            defaultValue: false,
            cancellationToken);

        bool appointmentRemindersEnabled = await ReadBooleanSettingAsync(
            SystemSettingKeys.Notifications.AppointmentReminders,
            defaultValue: true,
            cancellationToken);

        return smsEnabled && appointmentRemindersEnabled;
    }

    private async Task ReconcileManyAsync(
        DateTime? nowUtc,
        int? patientId,
        CancellationToken cancellationToken)
    {
        DateTime now = TreatAsUtc(nowUtc ?? DateTime.UtcNow);
        DateTime clinicNow = TimeZoneInfo.ConvertTimeFromUtc(now, ClinicTimeZone);
        DateOnly clinicToday = DateOnly.FromDateTime(clinicNow);

        List<int> appointmentIds =
            await _reminderRepository.GetAppointmentIdsForReconciliationAsync(
                clinicToday,
                patientId,
                cancellationToken);

        foreach (int appointmentId in appointmentIds)
        {
            await ReconcileAppointmentAsync(
                appointmentId,
                now,
                cancellationToken);
        }
    }

    private async Task ReconcileAppointmentCoreAsync(
        int appointmentId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        Appointment? appointment =
            await _reminderRepository.GetAppointmentForReconciliationAsync(
                appointmentId,
                cancellationToken);

        if (appointment is null)
        {
            return;
        }

        DateTime appointmentAtUtc = CalculateSchedule(
            appointment.AppointmentDate,
            appointment.StartTime).AppointmentAtUtc;

        string? ineligibleReason = GetIneligibleReason(
            appointment,
            appointmentAtUtc,
            nowUtc);

        await ReconcileMissedFollowUpsAsync(appointment, nowUtc, cancellationToken);

        if (ineligibleReason is not null)
        {
            await _reminderRepository.SkipAllPendingAsync(
                appointment.Id,
                ineligibleReason,
                nowUtc,
                cancellationToken);
            return;
        }

        await _reminderRepository.SupersedePendingForOldRevisionsAsync(
            appointment.Id,
            appointment.ScheduleRevision,
            nowUtc,
            cancellationToken);

        await _reminderRepository.SkipPendingForOtherConsentGenerationsAsync(
            appointment.Id,
            appointment.Patient.SmsReminderConsentGeneration,
            nowUtc,
            cancellationToken);

        List<AppointmentSmsReminder> existing =
            await _reminderRepository.GetByAppointmentAndRevisionAsync(
                appointment.Id,
                appointment.ScheduleRevision,
                cancellationToken);

        int consentGeneration = appointment.Patient.SmsReminderConsentGeneration;
        AppointmentSmsReminderSchedule schedule = CalculateSchedule(
            appointment.AppointmentDate,
            appointment.StartTime);

        var currentGenerationRows = existing
            .Where(reminder => reminder.ConsentGeneration == consentGeneration)
            .ToList();

        DateTime now = TreatAsUtc(nowUtc);
        DateTime createdAtUtc = now;
        var missing = new List<AppointmentSmsReminder>();

        if (!currentGenerationRows.Any(reminder =>
                reminder.ReminderType == AppointmentSmsReminderType.Advance3Day))
        {
            missing.Add(CreatePendingReminder(
                appointment,
                consentGeneration,
                AppointmentSmsReminderType.Advance3Day,
                schedule.Advance3DayAtUtc,
                createdAtUtc));
        }

        if (!currentGenerationRows.Any(reminder =>
                reminder.ReminderType == AppointmentSmsReminderType.Final24Hour))
        {
            missing.Add(CreatePendingReminder(
                appointment,
                consentGeneration,
                AppointmentSmsReminderType.Final24Hour,
                schedule.Final24HourAtUtc,
                createdAtUtc));
        }

        await _reminderRepository.CreatePendingIdempotentlyAsync(
            missing,
            cancellationToken);

        bool globalSettingsEnabled =
            await AreGlobalReminderSettingsEnabledAsync(cancellationToken);

        if (!globalSettingsEnabled ||
            schedule.Advance3DayAtUtc > now ||
            schedule.Final24HourAtUtc > now)
        {
            return;
        }

        // If both are due, only the final reminder remains pending. The
        // repository update is conditional on Pending, preserving all terminal
        // and Sending rows.
        await _reminderRepository.SupersedePendingReminderAsync(
            appointment.Id,
            appointment.ScheduleRevision,
            consentGeneration,
            AppointmentSmsReminderType.Advance3Day,
            now,
            cancellationToken);
    }

    private async Task ReconcileMissedFollowUpsAsync(
        Appointment appointment,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        List<AppointmentSmsReminder> existing =
            await _reminderRepository.GetMissedFollowUpsAsync(
                appointment.Id, cancellationToken);

        if (appointment.NoShowDetectedAtUtc is null)
        {
            await _reminderRepository.SkipPendingMissedFollowUpsAsync(
                appointment.Id,
                "appointment_not_automatic_no_show",
                nowUtc,
                cancellationToken);
            return;
        }

        string? ineligibleReason = GetMissedFollowUpIneligibleReason(appointment);
        if (ineligibleReason is not null)
        {
            await _reminderRepository.SkipPendingMissedFollowUpsAsync(
                appointment.Id, ineligibleReason, nowUtc, cancellationToken);
        }
        else if (existing.Any(item =>
                     item.Status == AppointmentSmsReminderStatus.Pending &&
                     item.ConsentGeneration !=
                     appointment.Patient.SmsReminderConsentGeneration))
        {
            await _reminderRepository.SkipPendingMissedFollowUpsAsync(
                appointment.Id, "consent_generation_changed", nowUtc, cancellationToken);
        }
        if (existing.Any(item =>
                item.Status == AppointmentSmsReminderStatus.Pending &&
                (item.ScheduleRevision != appointment.ScheduleRevision ||
                 item.AppointmentDateSnapshot != appointment.AppointmentDate ||
                 item.AppointmentStartTimeSnapshot != appointment.StartTime)))
        {
            await _reminderRepository.SkipPendingMissedFollowUpsAsync(
                appointment.Id, "appointment_rescheduled", nowUtc, cancellationToken);
        }
        await _reminderRepository.ExpireOverduePendingMissedFollowUpsAsync(
            appointment.Id,
            nowUtc,
            _applicationStartedAtUtc,
            cancellationToken);
        // A sequence is created only once for the lifetime of an appointment.
        // This prevents correction/re-eligibility from silently contacting the
        // patient a second time.
        DateTime detectionGeneration = TreatAsUtc(appointment.NoShowDetectedAtUtc.Value);
        if (existing.Count > 0)
        {
            return;
        }

        TimeZoneInfo clinicZone = _regionalSettingsService is null
            ? TimeZoneInfo.FindSystemTimeZoneById(ClinicTimeZoneId)
            : TimeZoneInfo.FindSystemTimeZoneById(_regionalSettingsService.TimeZoneId);
        DateTime detectedLocal = TimeZoneInfo.ConvertTimeFromUtc(detectionGeneration, clinicZone);
        DateOnly detectedDate = DateOnly.FromDateTime(detectedLocal);
        // No regional send-hour setting exists; use the reviewed safe daytime default.
        TimeOnly sendingHour = new(10, 0);
        var missing = new List<AppointmentSmsReminder>(3);
        int[] offsets = [1, 3, 7];
        AppointmentSmsReminderType[] types =
        [
            AppointmentSmsReminderType.MissedFollowUp1,
            AppointmentSmsReminderType.MissedFollowUp2,
            AppointmentSmsReminderType.MissedFollowUp3
        ];
        for (int index = 0; index < offsets.Length; index++)
        {
            DateTime localSend = DateTime.SpecifyKind(
                detectedDate.AddDays(offsets[index]).ToDateTime(sendingHour),
                DateTimeKind.Unspecified);
            DateTime scheduledUtc = TimeZoneInfo.ConvertTimeToUtc(localSend, clinicZone);
            missing.Add(new AppointmentSmsReminder
            {
                AppointmentId = appointment.Id,
                ScheduleRevision = appointment.ScheduleRevision,
                ConsentGeneration = appointment.Patient.SmsReminderConsentGeneration,
                ReminderType = types[index],
                NoShowDetectedAtUtcSnapshot = detectionGeneration,
                ScheduledAtUtc = TreatAsUtc(scheduledUtc),
                AppointmentDateSnapshot = appointment.AppointmentDate,
                AppointmentStartTimeSnapshot = appointment.StartTime,
                Status = AppointmentSmsReminderStatus.Pending,
                CreatedAtUtc = TreatAsUtc(nowUtc),
                StatusChangedAtUtc = TreatAsUtc(nowUtc),
                FinalizedAtUtc = null,
                SanitizedOutcomeCode = null
            });
        }

        await _reminderRepository.CreatePendingIdempotentlyAsync(missing, cancellationToken);
        await _reminderRepository.ExpireOverduePendingMissedFollowUpsAsync(
            appointment.Id,
            nowUtc,
            _applicationStartedAtUtc,
            cancellationToken);
        if (ineligibleReason is not null)
        {
            await _reminderRepository.SkipPendingMissedFollowUpsAsync(
                appointment.Id, ineligibleReason, nowUtc, cancellationToken);
        }
    }

    private static string? GetMissedFollowUpIneligibleReason(Appointment appointment)
    {
        if (appointment.NoShowDetectedAtUtc is null || appointment.Status != "No-show")
            return "appointment_not_automatic_no_show";
        if (appointment.AttendanceStatus != AppointmentAttendanceStatus.NotRecorded)
            return "attendance_recorded";
        if (appointment.IsArchived) return "appointment_archived";
        if (!appointment.Patient.HasSmsReminderConsent) return "consent_withdrawn";
        if (!HasUsablePhilippineMobileNumber(appointment.Patient.ContactNumber))
            return "contact_unavailable";
        return null;
    }

    private static string? GetIneligibleReason(
        Appointment appointment,
        DateTime appointmentAtUtc,
        DateTime nowUtc)
    {
        if (appointmentAtUtc <= nowUtc)
        {
            return "appointment_passed";
        }

        if (appointment.IsArchived)
        {
            return "appointment_archived";
        }

        if (appointment.Status is not ("Scheduled" or "Confirmed"))
        {
            return "appointment_status_ineligible";
        }

        if (!appointment.Patient.HasSmsReminderConsent)
        {
            return "consent_withdrawn";
        }

        if (!HasUsablePhilippineMobileNumber(appointment.Patient.ContactNumber))
        {
            return "contact_unavailable";
        }

        return null;
    }

    private static AppointmentSmsReminder CreatePendingReminder(
        Appointment appointment,
        int consentGeneration,
        AppointmentSmsReminderType reminderType,
        DateTime scheduledAtUtc,
        DateTime createdAtUtc)
    {
        return new AppointmentSmsReminder
        {
            AppointmentId = appointment.Id,
            ScheduleRevision = appointment.ScheduleRevision,
            ConsentGeneration = consentGeneration,
            ReminderType = reminderType,
            ScheduledAtUtc = TreatAsUtc(scheduledAtUtc),
            AppointmentDateSnapshot = appointment.AppointmentDate,
            AppointmentStartTimeSnapshot = appointment.StartTime,
            Status = AppointmentSmsReminderStatus.Pending,
            CreatedAtUtc = createdAtUtc,
            StatusChangedAtUtc = createdAtUtc
        };
    }

    private async Task<bool> ReadBooleanSettingAsync(
        string key,
        bool defaultValue,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var setting = await _systemSettingRepository.GetByKeyAsync(key);
        return setting is null
            ? defaultValue
            : bool.TryParse(setting.Value, out bool enabled) && enabled;
    }

    private static bool HasUsablePhilippineMobileNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string normalized = value.Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

        return normalized.Length == 11 &&
               normalized.StartsWith("09", StringComparison.Ordinal) &&
               normalized[2..].All(char.IsAsciiDigit) ||
               normalized.Length == 13 &&
               normalized.StartsWith("+639", StringComparison.Ordinal) &&
               normalized[4..].All(char.IsAsciiDigit);
    }

    private static bool IsMissedFollowUp(AppointmentSmsReminderType type) =>
        type is AppointmentSmsReminderType.MissedFollowUp1 or
            AppointmentSmsReminderType.MissedFollowUp2 or
            AppointmentSmsReminderType.MissedFollowUp3;
}
