using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;

namespace MaternityManagementSystem.Services;

public enum LegacySuperAdminEnrollmentStatus
{
    Enrolled,
    AlreadyCompleted,
    Failed
}

public sealed record LegacySuperAdminEnrollmentResult(
    LegacySuperAdminEnrollmentStatus Status,
    string? ErrorMessage = null);

/// <summary>
/// Implements the documented operator-assisted enrollment procedure. Goldi
/// records the representative's attestation; it does not verify identity.
/// </summary>
public sealed class LegacySuperAdminEnrollmentService(StaffRepository repository)
{
    private readonly StaffRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    public async Task<LegacySuperAdminEnrollmentResult> EnrollAsync(
        string representativeName,
        string representativeCapacity,
        bool authorizationAttested,
        string username,
        string password,
        string confirmPassword)
    {
        representativeName = representativeName?.Trim() ?? string.Empty;
        representativeCapacity = representativeCapacity?.Trim() ?? string.Empty;
        username = username?.Trim() ?? string.Empty;

        if (representativeName.Length is 0 or > 150 ||
            representativeCapacity.Length is 0 or > 150)
        {
            return Failed("Enter the representative's name and role or capacity (up to 150 characters each).");
        }

        if (!authorizationAttested)
        {
            return Failed("The owner authorization attestation must be confirmed.");
        }

        if (username.Length is 0 or > 100)
        {
            return Failed("Username is required and cannot exceed 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(password) || password.Length < 12 || password.Length > 1024)
        {
            return Failed("Password must contain between 12 and 1024 characters.");
        }

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            return Failed("Passwords do not match.");
        }

        Staff superAdmin = new()
        {
            Username = username,
            NormalizedUsername = UsernameNormalizer.Normalize(username),
            PasswordHash = PasswordHasher.HashPassword(password),
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Role = StaffRoles.SuperAdmin,
            IsActive = true
        };

        try
        {
            bool enrolled = await _repository.TryEnrollLegacySuperAdminAsync(
                superAdmin,
                representativeName,
                representativeCapacity,
                authorizationAttested);
            return enrolled
                ? new LegacySuperAdminEnrollmentResult(LegacySuperAdminEnrollmentStatus.Enrolled)
                : new LegacySuperAdminEnrollmentResult(
                    LegacySuperAdminEnrollmentStatus.AlreadyCompleted,
                    "Legacy enrollment is no longer pending. Continue to the normal login screen.");
        }
        catch (InvalidOperationException exception)
        {
            return Failed(exception.Message);
        }
        catch
        {
            return Failed("Enrollment could not be completed. No partial account changes were saved. You may retry.");
        }
    }

    private static LegacySuperAdminEnrollmentResult Failed(string message) =>
        new(LegacySuperAdminEnrollmentStatus.Failed, message);
}
