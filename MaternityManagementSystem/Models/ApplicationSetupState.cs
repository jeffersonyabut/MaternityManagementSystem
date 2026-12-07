namespace MaternityManagementSystem.Models;

public static class ApplicationSetupStatuses
{
    public const string FreshSetupPending = "FreshSetupPending";
    public const string FreshSetupCompleted = "FreshSetupCompleted";
    public const string LegacyEnrollmentPending = "LegacyEnrollmentPending";
    public const string LegacyEnrollmentCompleted = "LegacyEnrollmentCompleted";
}

public sealed class ApplicationSetupState
{
    public int Id { get; set; } = 1;

    public string State { get; set; } =
        ApplicationSetupStatuses.FreshSetupPending;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
