
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Data.Sqlite;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Repositories;

public class StaffRepository
{
    private const string FirstAdminReservationSettingKey =
        "Internal.FirstAdminSetup.Reservation";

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

            if (await db.StaffMembers.AnyAsync())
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

            if (await db.StaffMembers.AnyAsync())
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

            if (await db.StaffMembers.AnyAsync())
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

    public async Task<FirstAdminSetupStatus> TryCreateFirstAdminAsync(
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

        admin.Role = StaffRoles.Admin;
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

            // Keep the zero-staff rule authoritative even for a valid lease.
            if (await db.StaffMembers.AnyAsync())
            {
                await transaction.DatabaseTransaction.CommitAsync();
                return FirstAdminSetupStatus.SetupAlreadyCompleted;
            }

            IReadOnlyDictionary<string, string> validatedClinicProfile =
                SystemSettingService.ValidateClinicProfile(clinicProfile);

            db.StaffMembers.Add(admin);
            await db.SaveChangesAsync();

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
            await db.SaveChangesAsync();
            await transaction.DatabaseTransaction.CommitAsync();

            return FirstAdminSetupStatus.InitialAdminCreated;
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



    public async Task AddAsync(Staff staff)
    {
        PrepareUsername(staff);

        await using var db = CreateDbContext();

        db.StaffMembers.Add(staff);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (IsUsernameUniqueConstraintViolation(ex))
        {
            throw new InvalidOperationException(
                "This username is already taken.",
                ex);
        }
    }

    public async Task AddWithAuditAsync(
        Staff staff,
        AuditLog auditLog)
    {
        PrepareUsername(staff);
        ArgumentNullException.ThrowIfNull(auditLog);

        await using var db = CreateDbContext();

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        try
        {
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

    public async Task<bool> UpdateWithAuditAsync(
        int staffId,
        string username,
        string role,
        AuditLog auditLog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentNullException.ThrowIfNull(auditLog);

        string displayUsername = username.Trim();

        string normalizedUsername =
            UsernameNormalizer.Normalize(displayUsername);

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

            if (staff.IsActive &&
                staff.Role == StaffRoles.Admin &&
                role != StaffRoles.Admin)
            {
                int activeAdminCount =
                    await db.StaffMembers.CountAsync(member =>
                        member.IsActive &&
                        member.Role == StaffRoles.Admin);

                if (activeAdminCount <= 1)
                {
                    throw new InvalidOperationException(
                        "You cannot demote the last active administrator.");
                }
            }

            bool identityChanged =
                staff.NormalizedUsername != normalizedUsername ||
                staff.Role != role;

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

    public async Task<bool> UpdateStatusWithAuditAsync(
        int staffId,
        bool isActive,
        AuditLog auditLog)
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

            if (!isActive &&
                staff.IsActive &&
                staff.Role == StaffRoles.Admin)
            {
                int activeAdminCount =
                    await db.StaffMembers.CountAsync(member =>
                        member.IsActive &&
                        member.Role == StaffRoles.Admin);

                if (activeAdminCount <= 1)
                {
                    throw new InvalidOperationException(
                        "You cannot deactivate the last active administrator.");
                }
            }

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

    public async Task<bool> ResetPasswordWithAuditAsync(
        int staffId,
        string passwordHash,
        AuditLog auditLog)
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
}
