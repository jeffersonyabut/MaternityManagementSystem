
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.Sqlite;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Repositories;

public class StaffRepository
{
    private const string FirstAdminReservationSettingKey =
        "Internal.FirstRunSetup.Reservation";

    private readonly IDbContextFactory<ClinicDbContext>? _contextFactory;
    private readonly TimeProvider _timeProvider = TimeProvider.System;

    public StaffRepository()
    {
    }

    public StaffRepository(
        IDbContextFactory<ClinicDbContext> contextFactory,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        _contextFactory = contextFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private ClinicDbContext CreateDbContext()
    {
        return _contextFactory?.CreateDbContext()
            ?? new ClinicDbContext();
    }

    private static void PrepareUsername(Staff staff)
    {
        ArgumentNullException.ThrowIfNull(staff);

        if (string.IsNullOrWhiteSpace(staff.Username))
        {
            throw new ArgumentException("Username is required.");
        }

        staff.Username = staff.Username.Trim();
        staff.NormalizedUsername =
            UsernameNormalizer.Normalize(staff.Username);
    }

    public async Task<Staff?> GetByUsernameAsync(string username)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        string normalizedUsername =
            UsernameNormalizer.Normalize(username);

        await using var db = CreateDbContext();

        return await db.StaffMembers
            .FirstOrDefaultAsync(staff =>
                staff.NormalizedUsername == normalizedUsername);
    }

    public async Task<bool> TryUpgradePasswordHashAsync(
        int staffId,
        string expectedPasswordHash,
        string expectedSecurityStamp,
        string upgradedPasswordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPasswordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSecurityStamp);
        ArgumentException.ThrowIfNullOrWhiteSpace(upgradedPasswordHash);

        await using var db = CreateDbContext();
        int updatedRows = await db.StaffMembers
            .Where(staff =>
                staff.Id == staffId &&
                staff.PasswordHash == expectedPasswordHash &&
                staff.SecurityStamp == expectedSecurityStamp)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(staff => staff.PasswordHash, upgradedPasswordHash));

        return updatedRows == 1;
    }

    public bool IsLoginLockedOut(Staff staff)
    {
        ArgumentNullException.ThrowIfNull(staff);
        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        return staff.LockoutEndUtc is DateTime lockoutEndUtc &&
            lockoutEndUtc > nowUtc;
    }

    public async Task<bool> RecordFailedLoginAttemptAsync(
        int staffId,
        string expectedPasswordHash,
        string expectedSecurityStamp,
        int lockoutThreshold,
        TimeSpan lockoutDuration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPasswordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSecurityStamp);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lockoutThreshold);
        if (lockoutDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lockoutDuration));
        }

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            Staff? staff = await db.StaffMembers
                .FirstOrDefaultAsync(item => item.Id == staffId);
            if (!MatchesLoginCredentials(
                    staff,
                    expectedPasswordHash,
                    expectedSecurityStamp))
            {
                return false;
            }

            DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (staff!.LockoutEndUtc is DateTime activeLockoutEndUtc &&
                activeLockoutEndUtc > nowUtc)
            {
                return false;
            }

            if (staff.LockoutEndUtc is not null)
            {
                staff.FailedLoginCount = 0;
                staff.LockoutEndUtc = null;
            }

            staff.FailedLoginCount++;
            DateTime occurredAtUtc = nowUtc;
            db.AuditLogs.Add(CreateAuthenticationAuditLog(
                staff,
                AuditEventIdentifiers.LoginFailed,
                AuditEventIdentifiers.LoginFailedDetails,
                occurredAtUtc));

            if (staff.FailedLoginCount >= lockoutThreshold)
            {
                staff.LockoutEndUtc = nowUtc.Add(lockoutDuration);
                db.AuditLogs.Add(CreateAuthenticationAuditLog(
                    staff,
                    AuditEventIdentifiers.AccountLocked,
                    AuditEventIdentifiers.AccountLockedDetails,
                    occurredAtUtc));
            }

            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();
            return true;
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    public async Task<bool> ResetLoginThrottleAfterSuccessfulAuthenticationAsync(
        int staffId,
        string expectedPasswordHash,
        string expectedSecurityStamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPasswordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSecurityStamp);

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            Staff? staff = await db.StaffMembers
                .FirstOrDefaultAsync(item => item.Id == staffId);
            if (!MatchesLoginCredentials(
                    staff,
                    expectedPasswordHash,
                    expectedSecurityStamp))
            {
                return false;
            }

            DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (staff!.LockoutEndUtc is DateTime activeLockoutEndUtc &&
                activeLockoutEndUtc > nowUtc)
            {
                return false;
            }

            staff.FailedLoginCount = 0;
            staff.LockoutEndUtc = null;
            db.AuditLogs.Add(CreateAuthenticationAuditLog(
                staff,
                AuditEventIdentifiers.LoginSucceeded,
                AuditEventIdentifiers.LoginSucceededDetails,
                nowUtc));
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();
            return true;
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    private static bool MatchesLoginCredentials(
        Staff? staff,
        string expectedPasswordHash,
        string expectedSecurityStamp) =>
        staff is not null &&
        staff.IsActive &&
        StaffRoles.IsValid(staff.Role) &&
        string.Equals(staff.PasswordHash, expectedPasswordHash, StringComparison.Ordinal) &&
        string.Equals(staff.SecurityStamp, expectedSecurityStamp, StringComparison.Ordinal);

    private static AuditLog CreateAuthenticationAuditLog(
        Staff staff,
        string action,
        string details,
        DateTime occurredAtUtc) => new()
        {
            StaffId = staff.Id,
            Username = staff.Username,
            Action = action,
            EntityType = AuditEventIdentifiers.AuthenticationEntity,
            EntityId = staff.Id,
            Details = details,
            OccurredAtUtc = occurredAtUtc
        };

    public async Task<Staff?> GetByIdAsync(int staffId)
    {
        await using var db = CreateDbContext();

        return await db.StaffMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(staff =>
                staff.Id == staffId);
    }

    public async Task<List<Staff>> GetAllAsync()
    {
        await using var db = CreateDbContext();

        return await db.StaffMembers
            .AsNoTracking()
            .OrderBy(staff => staff.Username)
            .ToListAsync();
    }

    public async Task<bool> UsernameExistsAsync(
        string username,
        int? excludedStaffId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        string normalizedUsername =
            UsernameNormalizer.Normalize(username);

        await using var db = CreateDbContext();

        return await db.StaffMembers.AnyAsync(staff =>
            staff.NormalizedUsername == normalizedUsername &&
            (!excludedStaffId.HasValue ||
             staff.Id != excludedStaffId.Value));
    }


    public async Task<FirstAdminSetupStatus>
        TryAcquireFirstAdminSetupReservationAsync(
            string ownerToken,
            TimeSpan leaseDuration)
    {
        if (!IsValidOwnerToken(ownerToken))
        {
            return FirstAdminSetupStatus.ReservationLostOrInvalid;
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            return FirstAdminSetupStatus.ReservationExpired;
        }

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
            DateTimeOffset expiresAtUtc = nowUtc + leaseDuration;

            if (!await IsFreshSetupPendingAsync(db))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.SetupAlreadyCompleted;
            }

            SystemSetting? reservation =
                await db.SystemSettings.FirstOrDefaultAsync(setting =>
                    setting.Key == FirstAdminReservationSettingKey);

            if (reservation is null)
            {
                db.SystemSettings.Add(new SystemSetting
                {
                    Key = FirstAdminReservationSettingKey,
                    Value = FormatReservation(ownerToken, expiresAtUtc),
                    UpdatedAtUtc = nowUtc.UtcDateTime
                });

                await db.SaveChangesAsync();
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationAcquired;
            }

            if (!TryParseReservation(
                    reservation.Value,
                    out _,
                    out DateTimeOffset currentExpiration))
            {
                return FirstAdminSetupStatus.ReservationLostOrInvalid;
            }

            if (currentExpiration > nowUtc)
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus
                    .ReservationAlreadyOwnedByAnotherProcess;
            }

            reservation.Value = FormatReservation(ownerToken, expiresAtUtc);
            reservation.UpdatedAtUtc = nowUtc.UtcDateTime;

            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();
            return FirstAdminSetupStatus.ReservationAcquiredAfterExpiration;
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    public async Task<FirstAdminSetupStatus>
        RenewFirstAdminSetupReservationAsync(
            string ownerToken,
            TimeSpan leaseDuration)
    {
        if (!IsValidOwnerToken(ownerToken))
        {
            return FirstAdminSetupStatus.ReservationLostOrInvalid;
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            return FirstAdminSetupStatus.ReservationExpired;
        }

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
            DateTimeOffset expiresAtUtc = nowUtc + leaseDuration;

            if (!await IsFreshSetupPendingAsync(db))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.SetupAlreadyCompleted;
            }

            SystemSetting? reservation =
                await db.SystemSettings.FirstOrDefaultAsync(setting =>
                    setting.Key == FirstAdminReservationSettingKey);

            if (reservation is null ||
                !TryParseReservation(
                    reservation.Value,
                    out string currentOwnerToken,
                    out DateTimeOffset currentExpiration) ||
                !string.Equals(
                    currentOwnerToken,
                    ownerToken,
                    StringComparison.Ordinal))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationLostOrInvalid;
            }

            if (currentExpiration <= nowUtc)
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationExpired;
            }

            reservation.Value = FormatReservation(ownerToken, expiresAtUtc);
            reservation.UpdatedAtUtc = nowUtc.UtcDateTime;
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();

            return FirstAdminSetupStatus.ReservationRenewed;
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    public async Task<FirstAdminSetupStatus>
        ReleaseFirstAdminSetupReservationAsync(
            string ownerToken)
    {
        if (!IsValidOwnerToken(ownerToken))
        {
            return FirstAdminSetupStatus.ReservationLostOrInvalid;
        }

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

            if (!await IsFreshSetupPendingAsync(db))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.SetupAlreadyCompleted;
            }

            SystemSetting? reservation =
                await db.SystemSettings.FirstOrDefaultAsync(setting =>
                    setting.Key == FirstAdminReservationSettingKey);

            if (reservation is null ||
                !TryParseReservation(
                    reservation.Value,
                    out string currentOwnerToken,
                    out DateTimeOffset currentExpiration) ||
                !string.Equals(
                    currentOwnerToken,
                    ownerToken,
                    StringComparison.Ordinal))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationLostOrInvalid;
            }

            db.SystemSettings.Remove(reservation);
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();

            return currentExpiration <= nowUtc
                ? FirstAdminSetupStatus.ReservationExpired
                : FirstAdminSetupStatus.ReservationReleased;
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    public async Task<FirstAdminSetupStatus> TryCreateFirstSuperAdminAsync(
        Staff admin,
        string reservationOwnerToken,
        IReadOnlyDictionary<string, string> clinicProfile)
    {
        PrepareUsername(admin);
        ArgumentException.ThrowIfNullOrWhiteSpace(admin.PasswordHash);
        ArgumentNullException.ThrowIfNull(clinicProfile);

        if (!IsValidOwnerToken(reservationOwnerToken))
        {
            return FirstAdminSetupStatus.ReservationLostOrInvalid;
        }

        admin.Role = StaffRoles.SuperAdmin;
        admin.IsActive = true;

        await using var db = CreateDbContext();
        await using var transaction =
            await BeginImmediateSqliteTransactionAsync(db);

        try
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
            SystemSetting? reservation =
                await db.SystemSettings.FirstOrDefaultAsync(setting =>
                    setting.Key == FirstAdminReservationSettingKey);

            if (reservation is null ||
                !TryParseReservation(
                    reservation.Value,
                    out string currentOwnerToken,
                    out DateTimeOffset currentExpiration) ||
                !string.Equals(
                    currentOwnerToken,
                    reservationOwnerToken,
                    StringComparison.Ordinal))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationLostOrInvalid;
            }

            if (currentExpiration <= nowUtc)
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.ReservationExpired;
            }

            // State and zero-account checks remain authoritative even for a valid lease.
            ApplicationSetupState? setupState =
                await db.ApplicationSetupStates.SingleOrDefaultAsync(state =>
                    state.Id == 1);
            if (setupState?.State != ApplicationSetupStatuses.FreshSetupPending ||
                await db.StaffMembers.AnyAsync())
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.SetupAlreadyCompleted;
            }

            IReadOnlyDictionary<string, string> validatedClinicProfile =
                SystemSettingService.ValidateClinicProfile(clinicProfile);

            db.StaffMembers.Add(admin);
            await db.SaveChangesAsync();

            db.AuditLogs.Add(new AuditLog
            {
                StaffId = admin.Id,
                Username = admin.Username,
                Action = "Created",
                EntityType = "Staff",
                EntityId = admin.Id,
                Details = "Created the initial Super Admin account during fresh setup.",
                OccurredAtUtc = nowUtc.UtcDateTime
            });

            var auditLogs = new List<AuditLog>();
            var createdSettings = new List<(SystemSetting Setting, AuditLog AuditLog)>();
            foreach ((string key, string value) in validatedClinicProfile)
            {
                SystemSetting? existingSetting =
                    await db.SystemSettings.FirstOrDefaultAsync(setting =>
                        setting.Key == key);

                bool isNew = existingSetting is null;
                SystemSetting setting = existingSetting ?? new SystemSetting
                {
                    Key = key
                };

                setting.Value = value;
                setting.UpdatedAtUtc = nowUtc.UtcDateTime;
                setting.UpdatedByStaffId = admin.Id;
                if (isNew)
                {
                    db.SystemSettings.Add(setting);
                }

                var auditLog = new AuditLog
                {
                    StaffId = admin.Id,
                    Username = admin.Username,
                    Action = isNew ? "Create" : "Update",
                    EntityType = "SystemSetting",
                    EntityId = isNew ? null : setting.Id,
                    Details = isNew
                        ? $"Created system setting '{key}' during initial setup."
                        : $"Updated system setting '{key}' during initial setup.",
                    OccurredAtUtc = nowUtc.UtcDateTime
                };

                auditLogs.Add(auditLog);
                createdSettings.Add((setting, auditLog));
            }

            await db.SaveChangesAsync();

            foreach ((SystemSetting setting, AuditLog auditLog) in createdSettings)
            {
                auditLog.EntityId = setting.Id;
            }

            db.AuditLogs.AddRange(auditLogs);
            db.SystemSettings.Remove(reservation);
            setupState.State = ApplicationSetupStatuses.FreshSetupCompleted;
            setupState.UpdatedAtUtc = nowUtc.UtcDateTime;
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();

            return FirstAdminSetupStatus.InitialSuperAdminCreated;
        }
        catch (DbUpdateException ex)
            when (IsUsernameUniqueConstraintViolation(ex))
        {
            await transaction.DatabaseTransaction.RollbackAsync();

            throw new InvalidOperationException(
                "This username is already taken.",
                ex);
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Creates the first Super Admin for a migrated legacy database. This path
    /// never reuses or changes an existing account and is serialized by an
    /// immediate SQLite transaction.
    /// </summary>
    public async Task<bool> TryEnrollLegacySuperAdminAsync(
        Staff superAdmin,
        string representativeName,
        string representativeCapacity,
        bool authorizationAttested)
    {
        PrepareUsername(superAdmin);
        ArgumentException.ThrowIfNullOrWhiteSpace(superAdmin.PasswordHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(representativeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(representativeCapacity);
        if (!authorizationAttested)
        {
            throw new ArgumentException("Owner authorization attestation is required.", nameof(authorizationAttested));
        }

        superAdmin.Role = StaffRoles.SuperAdmin;
        superAdmin.IsActive = true;

        await using var db = CreateDbContext();
        await using var transaction = await BeginImmediateSqliteTransactionAsync(db);
        try
        {
            ApplicationSetupState? state = await db.ApplicationSetupStates
                .SingleOrDefaultAsync(item => item.Id == 1);
            if (state?.State != ApplicationSetupStatuses.LegacyEnrollmentPending ||
                await db.StaffMembers.AnyAsync(item => item.Role == StaffRoles.SuperAdmin))
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return false;
            }

            DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            superAdmin.CreatedAtUtc = nowUtc;
            db.StaffMembers.Add(superAdmin);
            await db.SaveChangesAsync();

            const string attestation = "I attest that I am the clinic owner or an officially designated representative, am physically present, and personally authorize and create this Super Admin account.";
            string details = System.Text.Json.JsonSerializer.Serialize(new
            {
                RepresentativeName = representativeName.Trim(),
                RepresentativeCapacity = representativeCapacity.Trim(),
                AuthorizationAttestation = attestation,
                Attested = authorizationAttested,
                EnrollmentDateTimeUtc = nowUtc,
                InitiatingAccountId = (int?)null
            });
            db.AuditLogs.Add(new AuditLog
            {
                StaffId = null,
                Username = "Legacy Super Admin Enrollment",
                Action = "LegacySuperAdminEnrolled",
                EntityType = "Staff",
                EntityId = superAdmin.Id,
                Details = details,
                OccurredAtUtc = nowUtc
            });

            state.State = ApplicationSetupStatuses.LegacyEnrollmentCompleted;
            state.UpdatedAtUtc = nowUtc;
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();
            return true;
        }
        catch (DbUpdateException ex) when (IsUsernameUniqueConstraintViolation(ex))
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw new InvalidOperationException("This username is already taken.", ex);
        }
        catch
        {
            await transaction.DatabaseTransaction.RollbackAsync();
            throw;
        }
    }

    private static bool IsValidOwnerToken(string ownerToken)
    {
        return Guid.TryParseExact(ownerToken, "N", out _);
    }

    private static string FormatReservation(
        string ownerToken,
        DateTimeOffset expiresAtUtc)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{ownerToken}|{expiresAtUtc.ToUnixTimeMilliseconds()}");
    }

    private static bool TryParseReservation(
        string value,
        out string ownerToken,
        out DateTimeOffset expiresAtUtc)
    {
        ownerToken = string.Empty;
        expiresAtUtc = default;

        string[] parts = value.Split('|');
        if (parts.Length != 2 ||
            !IsValidOwnerToken(parts[0]) ||
            !long.TryParse(
                parts[1],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out long expirationUnixMilliseconds))
        {
            return false;
        }

        try
        {
            expiresAtUtc =
                DateTimeOffset.FromUnixTimeMilliseconds(
                    expirationUnixMilliseconds);
            ownerToken = parts[0];
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static async Task<ImmediateSqliteTransaction>
        BeginImmediateSqliteTransactionAsync(ClinicDbContext db)
    {
        var connection =
            (SqliteConnection)db.Database.GetDbConnection();
        await connection.OpenAsync();

        var sqliteTransaction = connection.BeginTransaction(deferred: false);

        try
        {
            IDbContextTransaction transaction =
                await db.Database.UseTransactionAsync(sqliteTransaction)
                ?? throw new InvalidOperationException(
                    "Could not initialize the database transaction.");

            return new ImmediateSqliteTransaction(
                sqliteTransaction,
                transaction);
        }
        catch
        {
            await sqliteTransaction.DisposeAsync();
            throw;
        }
    }

    private sealed class ImmediateSqliteTransaction(
        SqliteTransaction sqliteTransaction,
        IDbContextTransaction databaseTransaction) : IAsyncDisposable
    {
        public IDbContextTransaction DatabaseTransaction =>
            databaseTransaction;

        public async ValueTask DisposeAsync()
        {
            await databaseTransaction.DisposeAsync();
            await sqliteTransaction.DisposeAsync();
        }
    }



    internal async Task AddWithAuditAsync(
        Staff staff,
        AuditLog auditLog,
        UserSession actor)
    {
        PrepareUsername(staff);
        ArgumentNullException.ThrowIfNull(auditLog);

        await using var db = CreateDbContext();

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        try
        {
            await EnsureAccountManagerAsync(db, actor, staff.Role);
            staff.Role = string.Equals(
                staff.Role,
                StaffRoles.Admin,
                StringComparison.OrdinalIgnoreCase)
                ? StaffRoles.Admin
                : StaffRoles.Staff;
            db.StaffMembers.Add(staff);

            await db.SaveChangesAsync();

            auditLog.EntityId = staff.Id;

            db.AuditLogs.Add(auditLog);

            await db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex)
            when (IsUsernameUniqueConstraintViolation(ex))
        {
            await transaction.RollbackAsync();

            throw new InvalidOperationException(
                "This username is already taken.",
                ex);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    internal async Task<bool> UpdateWithAuditAsync(
        int staffId,
        string username,
        string role,
        AuditLog auditLog,
        UserSession actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentNullException.ThrowIfNull(auditLog);

        string displayUsername = username.Trim();

        string normalizedUsername =
            UsernameNormalizer.Normalize(displayUsername);
        role = string.Equals(
            role,
            StaffRoles.Admin,
            StringComparison.OrdinalIgnoreCase)
            ? StaffRoles.Admin
            : string.Equals(
                role,
                StaffRoles.Staff,
                StringComparison.OrdinalIgnoreCase)
                ? StaffRoles.Staff
                : role;

        await using var db = CreateDbContext();

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        try
        {
            Staff? staff = await db.StaffMembers
                .FirstOrDefaultAsync(staff =>
                    staff.Id == staffId);

            if (staff is null)
            {
                return false;
            }

            await EnsureAccountManagerAsync(db, actor, role, staff);

            bool roleChanged = !string.Equals(
                staff.Role,
                role,
                StringComparison.OrdinalIgnoreCase);
            bool identityChanged =
                staff.NormalizedUsername != normalizedUsername ||
                roleChanged;

            auditLog.Action = roleChanged ? "Role Changed" : "Updated";
            auditLog.Details = roleChanged
                ? $"Updated staff account ID {staffId}. Role changed from '{staff.Role}' to '{role}'."
                : $"Updated staff account ID {staffId}.";

            staff.Username = displayUsername;
            staff.NormalizedUsername = normalizedUsername;
            staff.Role = role;

            if (identityChanged)
            {
                staff.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            auditLog.EntityId = staff.Id;

            db.AuditLogs.Add(auditLog);

            await db.SaveChangesAsync();

            await transaction.CommitAsync();

            return true;
        }
        catch (DbUpdateException ex)
            when (IsUsernameUniqueConstraintViolation(ex))
        {
            await transaction.RollbackAsync();

            throw new InvalidOperationException(
                "This username is already taken.",
                ex);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    internal async Task<bool> UpdateStatusWithAuditAsync(
        int staffId,
        bool isActive,
        AuditLog auditLog,
        UserSession actor)
    {
        ArgumentNullException.ThrowIfNull(auditLog);

        await using var db = CreateDbContext();

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        try
        {
            Staff? staff = await db.StaffMembers
                .FirstOrDefaultAsync(staff =>
                    staff.Id == staffId);

            if (staff is null)
            {
                return false;
            }

            await EnsureAccountManagerAsync(db, actor, null, staff);

            if (staff.IsActive != isActive)
            {
                staff.IsActive = isActive;
                staff.SecurityStamp = Guid.NewGuid().ToString("N");
            }

            auditLog.EntityId = staff.Id;

            db.AuditLogs.Add(auditLog);

            await db.SaveChangesAsync();

            await transaction.CommitAsync();

            return true;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    internal async Task<bool> ResetPasswordWithAuditAsync(
        int staffId,
        string passwordHash,
        AuditLog auditLog,
        UserSession actor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        ArgumentNullException.ThrowIfNull(auditLog);

        await using var db = CreateDbContext();

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        try
        {
            Staff? staff = await db.StaffMembers
                .FirstOrDefaultAsync(staff =>
                    staff.Id == staffId);

            if (staff is null)
            {
                return false;
            }

            await EnsureAccountManagerAsync(db, actor, null, staff);

            staff.PasswordHash = passwordHash;
            staff.SecurityStamp = Guid.NewGuid().ToString("N");

            auditLog.EntityId = staff.Id;

            db.AuditLogs.Add(auditLog);

            await db.SaveChangesAsync();

            await transaction.CommitAsync();

            return true;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<bool> HasAnyStaffAsync()
    {
        await using var db = CreateDbContext();

        return await db.StaffMembers.AnyAsync();
    }

    public async Task<string> GetApplicationSetupStateAsync()
    {
        await using var db = CreateDbContext();

        return await db.ApplicationSetupStates
            .Where(state => state.Id == 1)
            .Select(state => state.State)
            .SingleOrDefaultAsync()
            ?? throw new InvalidOperationException(
                "The application setup state is missing. The database migration may not have completed.");
    }

    private static async Task<bool> IsFreshSetupPendingAsync(
        ClinicDbContext db)
    {
        ApplicationSetupState? state = await db.ApplicationSetupStates
            .SingleOrDefaultAsync(candidate => candidate.Id == 1);

        return state?.State == ApplicationSetupStatuses.FreshSetupPending &&
            !await db.StaffMembers.AnyAsync();
    }

    private static bool IsUsernameUniqueConstraintViolation(
        Exception exception)
    {
        for (Exception? current = exception;
             current is not null;
             current = current.InnerException)
        {
            if (current is SqliteException sqliteException &&
                sqliteException.SqliteErrorCode == 19 &&
                sqliteException.SqliteExtendedErrorCode == 2067 &&
                sqliteException.Message.Contains(
                    "StaffMembers.NormalizedUsername",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task EnsureAccountManagerAsync(
        ClinicDbContext db,
        UserSession actor,
        string? requestedRole,
        Staff? target = null)
    {
        ArgumentNullException.ThrowIfNull(actor);

        Staff? persistedActor = await db.StaffMembers
            .AsNoTracking()
            .SingleOrDefaultAsync(staff => staff.Id == actor.StaffId);

        bool sessionMatches = persistedActor is not null &&
            persistedActor.IsActive &&
            string.Equals(persistedActor.Role, actor.Role, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(persistedActor.SecurityStamp, actor.SecurityStamp, StringComparison.Ordinal);

        if (!sessionMatches ||
            (!string.Equals(actor.Role, StaffRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(actor.Role, StaffRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException(
                "The current account is not authorized to manage accounts.");
        }

        bool actorIsSuperAdmin = string.Equals(
            actor.Role,
            StaffRoles.SuperAdmin,
            StringComparison.OrdinalIgnoreCase);

        if (target is not null && string.Equals(
                target.Role,
                StaffRoles.SuperAdmin,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "The Super Admin account is protected from Staff Management changes.");
        }

        if (target is not null &&
            string.Equals(target.Role, StaffRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
            !actorIsSuperAdmin)
        {
            throw new UnauthorizedAccessException(
                "Only the Super Admin can manage Admin accounts.");
        }

        if (requestedRole is not null)
        {
            if (!StaffRoles.IsValid(requestedRole) ||
                string.Equals(requestedRole, StaffRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The requested role cannot be assigned through Staff Management.");
            }

            if (string.Equals(requestedRole, StaffRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
                !actorIsSuperAdmin)
            {
                throw new UnauthorizedAccessException(
                    "Only the Super Admin can create or assign Admin accounts.");
            }
        }
    }
}
