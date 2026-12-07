using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;

namespace MaternityManagementSystem.Services;

public enum FirstAdminSetupStatus
{
    ReservationAcquired,
    ReservationAcquiredAfterExpiration,
    ReservationAlreadyOwnedByAnotherProcess,
    ReservationRenewed,
    ReservationReleased,
    ReservationExpired,
    ReservationLostOrInvalid,
    SetupAlreadyCompleted,
    InitialSuperAdminCreated,
    PersistenceFailure
}

public sealed record FirstAdminSetupReservation(string OwnerToken);

public sealed record FirstAdminSetupResult(
    FirstAdminSetupStatus Status,
    FirstAdminSetupReservation? Reservation = null,
    Exception? Error = null);

public sealed class FirstAdminSetupService
{
    // An active setup window renews every five minutes. If the process crashes,
    // another launch can recover the reservation after at most fifteen minutes.
    public static TimeSpan ReservationLeaseDuration { get; } =
        TimeSpan.FromMinutes(15);

    public static TimeSpan ReservationRenewalInterval { get; } =
        TimeSpan.FromMinutes(5);

    private readonly StaffRepository _staffRepository;

    public FirstAdminSetupService(StaffRepository staffRepository)
    {
        ArgumentNullException.ThrowIfNull(staffRepository);
        _staffRepository = staffRepository;
    }

    public async Task<FirstAdminSetupResult> AcquireReservationAsync()
    {
        string ownerToken = Guid.NewGuid().ToString("N");

        try
        {
            FirstAdminSetupStatus status =
                await _staffRepository.TryAcquireFirstAdminSetupReservationAsync(
                    ownerToken,
                    ReservationLeaseDuration);

            return new FirstAdminSetupResult(
                status,
                status is FirstAdminSetupStatus.ReservationAcquired or
                    FirstAdminSetupStatus.ReservationAcquiredAfterExpiration
                    ? new FirstAdminSetupReservation(ownerToken)
                    : null);
        }
        catch (Exception exception)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.PersistenceFailure,
                Error: exception);
        }
    }

    public async Task<FirstAdminSetupResult> RenewReservationAsync(
        FirstAdminSetupReservation? reservation)
    {
        if (reservation is null)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.ReservationLostOrInvalid);
        }

        try
        {
            FirstAdminSetupStatus status =
                await _staffRepository.RenewFirstAdminSetupReservationAsync(
                    reservation.OwnerToken,
                    ReservationLeaseDuration);

            return new FirstAdminSetupResult(status, reservation);
        }
        catch (Exception exception)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.PersistenceFailure,
                reservation,
                exception);
        }
    }

    public async Task<FirstAdminSetupResult> ReleaseReservationAsync(
        FirstAdminSetupReservation? reservation)
    {
        if (reservation is null)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.ReservationLostOrInvalid);
        }

        try
        {
            FirstAdminSetupStatus status =
                await _staffRepository.ReleaseFirstAdminSetupReservationAsync(
                    reservation.OwnerToken);

            return new FirstAdminSetupResult(status, reservation);
        }
        catch (Exception exception)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.PersistenceFailure,
                reservation,
                exception);
        }
    }

    public async Task<FirstAdminSetupResult> CreateInitialSuperAdminAsync(
        FirstAdminSetupReservation? reservation,
        Staff admin,
        IReadOnlyDictionary<string, string>? clinicProfile = null)
    {
        ArgumentNullException.ThrowIfNull(admin);

        if (reservation is null)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.ReservationLostOrInvalid);
        }

        try
        {
            clinicProfile ??= new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SystemSettingKeys.Clinic.Name] = SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name],
                [SystemSettingKeys.Clinic.Address] = SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Address],
                [SystemSettingKeys.Clinic.ContactNumber] = SystemSettingDefaults.Values[SystemSettingKeys.Clinic.ContactNumber],
                [SystemSettingKeys.Clinic.Email] = SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Email]
            };

            FirstAdminSetupStatus status =
                await _staffRepository.TryCreateFirstSuperAdminAsync(
                    admin,
                    reservation.OwnerToken,
                    clinicProfile);

            return new FirstAdminSetupResult(status, reservation);
        }
        catch (Exception exception)
        {
            return new FirstAdminSetupResult(
                FirstAdminSetupStatus.PersistenceFailure,
                reservation,
                exception);
        }
    }
}
