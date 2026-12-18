
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using System.Security.Cryptography;

namespace MaternityManagementSystem.Services;

public class AuthenticationService
{
    private const int FailedAttemptThreshold = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        PasswordHasher.HashPassword(
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));

    private readonly StaffRepository _staffRepository;

    public AuthenticationService(StaffRepository staffRepository)
    {
        ArgumentNullException.ThrowIfNull(staffRepository);
        _staffRepository = staffRepository;
    }

    public async Task<Staff?> AuthenticateAsync(
        string username,
        string password)
    {
        if (string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrEmpty(password))
        {
            return null;
        }

        string normalizedUsername =
            UsernameNormalizer.Normalize(username);

        Staff? staff = await _staffRepository.GetByUsernameAsync(
            normalizedUsername);

        if (staff is null)
        {
            VerifyDummyPassword(password);
            return null;
        }

        if (!HasSupportedActiveRole(staff) ||
            _staffRepository.IsLoginLockedOut(staff))
        {
            VerifyDummyPassword(password);
            return null;
        }

        if (!PasswordHasher.VerifyPassword(password, staff.PasswordHash))
        {
            await RecordFailedAttemptAsync(staff);
            return null;
        }

        if (PasswordHasher.NeedsRehash(staff.PasswordHash))
        {
            string expectedPasswordHash = staff.PasswordHash;
            string expectedSecurityStamp = staff.SecurityStamp;
            string upgradedPasswordHash = PasswordHasher.HashPassword(password);

            bool upgraded = await _staffRepository.TryUpgradePasswordHashAsync(
                staff.Id,
                expectedPasswordHash,
                expectedSecurityStamp,
                upgradedPasswordHash);

            if (upgraded)
            {
                staff.PasswordHash = upgradedPasswordHash;
            }
            else
            {
                // A reset or another credential update won the race.
                // Authenticate only against the latest record.
                Staff? latestStaff = await _staffRepository.GetByUsernameAsync(normalizedUsername);
                if (!HasSupportedActiveRole(latestStaff))
                {
                    VerifyDummyPassword(password);
                    return null;
                }

                if (_staffRepository.IsLoginLockedOut(latestStaff!))
                {
                    VerifyDummyPassword(password);
                    return null;
                }

                if (!PasswordHasher.VerifyPassword(password, latestStaff!.PasswordHash))
                {
                    return null;
                }

                staff = latestStaff;
            }
        }

        return await CompleteSuccessfulAuthenticationAsync(
            normalizedUsername,
            password,
            staff!);
    }

    private static bool HasSupportedActiveRole(Staff? staff) =>
        staff is not null &&
        StaffRoles.IsValid(staff.Role) &&
        staff.IsActive;

    private async Task RecordFailedAttemptAsync(Staff staff)
    {
        await _staffRepository.RecordFailedLoginAttemptAsync(
            staff.Id,
            staff.PasswordHash,
            staff.SecurityStamp,
            FailedAttemptThreshold,
            LockoutDuration);
    }

    private async Task<Staff?> CompleteSuccessfulAuthenticationAsync(
        string normalizedUsername,
        string password,
        Staff staff)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool throttleReset = await _staffRepository
                .ResetLoginThrottleAfterSuccessfulAuthenticationAsync(
                    staff.Id,
                    staff.PasswordHash,
                    staff.SecurityStamp);

            if (throttleReset)
            {
                return staff;
            }

            Staff? latestStaff = await _staffRepository.GetByUsernameAsync(normalizedUsername);
            if (!HasSupportedActiveRole(latestStaff))
            {
                VerifyDummyPassword(password);
                return null;
            }

            if (_staffRepository.IsLoginLockedOut(latestStaff!))
            {
                VerifyDummyPassword(password);
                return null;
            }

            if (!PasswordHasher.VerifyPassword(password, latestStaff!.PasswordHash))
            {
                return null;
            }

            staff = latestStaff;
        }

        return null;
    }

    private static void VerifyDummyPassword(string password)
    {
        _ = PasswordHasher.VerifyPassword(password, DummyPasswordHash.Value);
    }
}
