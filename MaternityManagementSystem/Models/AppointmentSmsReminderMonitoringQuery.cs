namespace MaternityManagementSystem.Models;

/// <summary>Filters and pages the read-only appointment reminder monitoring view.</summary>
public sealed class AppointmentSmsReminderMonitoringQuery
{
    public AppointmentSmsReminderStatus? Status { get; init; }
    public AppointmentSmsReminderType? ReminderType { get; init; }
    public DateOnly? AppointmentDateFrom { get; init; }
    public DateOnly? AppointmentDateTo { get; init; }
    public string? SearchText { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

/// <summary>
/// A deliberately flat, non-clinical projection for reminder monitoring.
/// Lifecycle timestamp values remain UTC; appointment snapshots remain clinic-local.
/// </summary>
public sealed record AppointmentSmsReminderMonitoringRecord(
    int ReminderId,
    string PatientFirstName,
    string PatientLastName,
    string? PatientNumber,
    DateOnly AppointmentDate,
    TimeOnly AppointmentStartTime,
    AppointmentSmsReminderType ReminderType,
    AppointmentSmsReminderStatus Status,
    string? SanitizedOutcomeCode,
    string? ProviderStatus,
    DateTime ScheduledAtUtc,
    DateTime CreatedAtUtc,
    DateTime StatusChangedAtUtc,
    DateTime? AttemptStartedAtUtc,
    DateTime? FinalizedAtUtc)
{
    public string StatusDisplay => Status switch
    {
        AppointmentSmsReminderStatus.Unknown => "Unknown — manual review",
        AppointmentSmsReminderStatus.Skipped when SanitizedOutcomeCode == "followup_expired" =>
            "Suppressed (expired)",
        _ => Status.ToString()
    };

    public string ReminderTypeDisplay => ReminderType switch
    {
        AppointmentSmsReminderType.MissedFollowUp1 => "Missed follow-up 1",
        AppointmentSmsReminderType.MissedFollowUp2 => "Missed follow-up 2",
        AppointmentSmsReminderType.MissedFollowUp3 => "Missed follow-up 3",
        AppointmentSmsReminderType.Advance3Day => "Advance 3-day",
        AppointmentSmsReminderType.Final24Hour => "Final 24-hour",
        _ => ReminderType.ToString()
    };
}

public sealed record AppointmentSmsReminderStatusCount(
    AppointmentSmsReminderStatus Status,
    int Count);

public sealed record AppointmentSmsReminderMonitoringPage(
    IReadOnlyList<AppointmentSmsReminderMonitoringRecord> Records,
    int TotalCount,
    int PageNumber,
    int PageSize);
