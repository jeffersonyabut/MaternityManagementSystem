namespace MaternityManagementSystem.Models;

public enum AuthenticatedAuditEvent
{
    Logout
}

internal enum AuthorizedSystemAuditEvent
{
    AutomaticNoShowDetection
}

internal static class AuditEventIdentifiers
{
    public const string AuthenticationEntity = "Authentication";
    public const string LoginSucceeded = "LoginSucceeded";
    public const string LoginFailed = "LoginFailed";
    public const string AccountLocked = "AccountLocked";
    public const string Logout = "Logout";

    public const string LoginSucceededDetails = "User signed in successfully.";
    public const string LoginFailedDetails = "Password verification failed.";
    public const string AccountLockedDetails =
        "Account temporarily locked after repeated failed sign-in attempts.";
    public const string LogoutDetails = "User signed out.";

    internal const string SystemUsername = "Goldi System";
    internal const string AutomaticNoShowAction = "Automatic No-show Detection";
    internal const string AutomaticNoShowDetails =
        "Appointment automatically marked No-show because its clinic-local appointment date had passed without recorded arrival.";
    internal const string AutomaticNoShowReason =
        "No arrival was recorded by the following clinic-local calendar date.";
}
