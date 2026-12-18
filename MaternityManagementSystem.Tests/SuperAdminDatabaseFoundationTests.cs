using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class SuperAdminDatabaseFoundationTests
{
    private const string PreviousMigration =
        "20261126210209_AddPatientSmsConsentGeneration";

    private const string CurrentMigration =
        "20261207183000_AddSuperAdminSetupAndRoleSafeguards";

    [Fact]
    public async Task FreshMigration_SeedsFreshPending_AndSetupCreatesOnlySuperAdmin()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using var db = await database.Factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();

        Assert.Equal(
            ApplicationSetupStatuses.FreshSetupPending,
            await db.ApplicationSetupStates.Select(state => state.State).SingleAsync());

        var setup = new FirstAdminSetupService(
            new StaffRepository(database.Factory));
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            (await setup.AcquireReservationAsync()).Reservation);
        var draft = CreateStaff("clinic-owner");
        draft.Role = StaffRoles.Admin;

        FirstAdminSetupResult created = await setup.CreateInitialSuperAdminAsync(
            reservation,
            draft,
            ValidClinicProfile());

        Assert.Equal(FirstAdminSetupStatus.InitialSuperAdminCreated, created.Status);
        Assert.Equal(StaffRoles.SuperAdmin, draft.Role);

        await using var verification = await database.Factory.CreateDbContextAsync();
        var savedAccount = await verification.StaffMembers.SingleAsync();
        Assert.Equal(StaffRoles.SuperAdmin, savedAccount.Role);
        Assert.True(savedAccount.IsActive);
        Assert.Equal(
            ApplicationSetupStatuses.FreshSetupCompleted,
            await verification.ApplicationSetupStates.Select(state => state.State).SingleAsync());
        Assert.Equal(4, await verification.SystemSettings.CountAsync(setting =>
            setting.Key.StartsWith("Clinic.")));
        Assert.Contains(await verification.AuditLogs.ToListAsync(), log =>
            log.EntityType == "Staff" &&
            log.Action == "Created" &&
            log.StaffId == savedAccount.Id);
    }

    [Fact]
    public async Task SetupFailure_RollsBackAccountSettingsAuditAndCompletionState()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using var db = await database.Factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();
        var service = new FirstAdminSetupService(
            new StaffRepository(database.Factory));
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            (await service.AcquireReservationAsync()).Reservation);

        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER FailClinicEmailSetting BEFORE INSERT ON SystemSettings " +
            "WHEN NEW.Key = 'Clinic.Email' BEGIN " +
            "SELECT RAISE(ABORT, 'injected clinic setting failure'); END;");

        FirstAdminSetupResult failed = await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateStaff("rollback-owner"),
            ValidClinicProfile());

        Assert.Equal(FirstAdminSetupStatus.PersistenceFailure, failed.Status);
        await using var verification = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await verification.StaffMembers.ToListAsync());
        Assert.Empty(await verification.AuditLogs.ToListAsync());
        Assert.Equal(0, await verification.SystemSettings.CountAsync(setting =>
            setting.Key.StartsWith("Clinic.")));
        Assert.Equal(
            ApplicationSetupStatuses.FreshSetupPending,
            await verification.ApplicationSetupStates.Select(state => state.State).SingleAsync());

        await verification.Database.ExecuteSqlRawAsync(
            "DROP TRIGGER FailClinicEmailSetting;");
        FirstAdminSetupResult retry = await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateStaff("rollback-owner"),
            ValidClinicProfile());
        Assert.Equal(FirstAdminSetupStatus.InitialSuperAdminCreated, retry.Status);
    }

    [Fact]
    public async Task LegacyMigration_PreservesAccountsClinicalAuditAndSettings_AndRemainsPending()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using (var legacy = await database.Factory.CreateDbContextAsync())
        {
            await legacy.Database.MigrateAsync(PreviousMigration);

            string[] archiveColumnsBeforeMigration = await legacy.Database
                .SqlQueryRaw<string>(
                    "SELECT name AS Value FROM pragma_table_info('Patients') " +
                    "WHERE name IN ('IsArchived', 'ArchivedAtUtc', 'ArchiveReason')")
                .ToArrayAsync();
            Assert.Empty(archiveColumnsBeforeMigration);

            var admin = CreateStaff("existing-admin");
            admin.Role = StaffRoles.Admin;
            admin.PasswordHash = "unchanged-password-hash";
            admin.SecurityStamp = "0123456789abcdef0123456789abcdef";
            var inactiveStaff = CreateStaff("inactive-staff");
            inactiveStaff.IsActive = false;
            await legacy.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO StaffMembers (Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) VALUES ({admin.Username}, {admin.NormalizedUsername}, {admin.PasswordHash}, {admin.SecurityStamp}, {admin.Role}, {admin.IsActive}, {admin.CreatedAtUtc});");
            admin.Id = await legacy.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM StaffMembers WHERE NormalizedUsername = 'EXISTING-ADMIN'")
                .SingleAsync();
            await legacy.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO StaffMembers (Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) VALUES ({inactiveStaff.Username}, {inactiveStaff.NormalizedUsername}, {inactiveStaff.PasswordHash}, {inactiveStaff.SecurityStamp}, {inactiveStaff.Role}, {inactiveStaff.IsActive}, {inactiveStaff.CreatedAtUtc});");
            inactiveStaff.Id = await legacy.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM StaffMembers WHERE NormalizedUsername = 'INACTIVE-STAFF'")
                .SingleAsync();

            await legacy.Database.ExecuteSqlRawAsync(
                "INSERT INTO Patients (PatientNumber, FirstName, LastName, CreatedAtUtc) " +
                "VALUES ('LEGACY-001', 'Legacy', 'Patient', '2025-05-01 00:00:00');");
            int patientId = await legacy.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM Patients WHERE PatientNumber = 'LEGACY-001'")
                .SingleAsync();
            legacy.SystemSettings.Add(new SystemSetting
            {
                Key = SystemSettingKeys.Clinic.Name,
                Value = "Existing Clinic",
                UpdatedAtUtc = DateTime.UtcNow
            });
            await legacy.SaveChangesAsync();

            await legacy.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO Appointments (PatientId, AppointmentDate, StartTime, Purpose, Status, CreatedAtUtc, IsArchived) VALUES ({patientId}, {"2025-05-15"}, {"09:30"}, {"Legacy appointment"}, {"Scheduled"}, {DateTime.UtcNow}, {false});");
            legacy.AuditLogs.Add(new AuditLog
            {
                StaffId = admin.Id,
                Username = admin.Username,
                Action = "Created",
                EntityType = "Patient",
                EntityId = patientId,
                Details = "Legacy audit record",
                OccurredAtUtc = DateTime.UtcNow
            });
            legacy.RecordVersions.Add(new RecordVersion
            {
                EntityType = "Patient",
                EntityId = patientId,
                PreviousValuesJson = "{}",
                NewValuesJson = "{\"FirstName\":\"Legacy\"}",
                Username = admin.Username,
                StaffId = admin.Id,
                ChangedAtUtc = DateTime.UtcNow
            });
            await legacy.SaveChangesAsync();
        }

        await using (var upgraded = await database.Factory.CreateDbContextAsync())
        {
            await upgraded.Database.MigrateAsync();

            var admin = await upgraded.StaffMembers.SingleAsync(staff =>
                staff.Username == "existing-admin");
            Assert.Equal(StaffRoles.Admin, admin.Role);
            Assert.Equal("unchanged-password-hash", admin.PasswordHash);
            Assert.Equal("0123456789abcdef0123456789abcdef", admin.SecurityStamp);
            Assert.True(admin.IsActive);
            Assert.Equal(0, admin.FailedLoginCount);
            Assert.Null(admin.LockoutEndUtc);

            Staff upgradedInactiveStaff = await upgraded.StaffMembers.SingleAsync(staff =>
                staff.Username == "inactive-staff");
            Assert.False(upgradedInactiveStaff.IsActive);
            Assert.Equal(0, upgradedInactiveStaff.FailedLoginCount);
            Assert.Null(upgradedInactiveStaff.LockoutEndUtc);
            Assert.Equal("Existing Clinic", await upgraded.SystemSettings
                .Where(setting => setting.Key == SystemSettingKeys.Clinic.Name)
                .Select(setting => setting.Value)
                .SingleAsync());
            Assert.Equal("LEGACY-001", await upgraded.Patients
                .Select(patient => patient.PatientNumber)
                .SingleAsync());
            Patient upgradedPatient = await upgraded.Patients.SingleAsync();
            Assert.False(upgradedPatient.IsArchived);
            Assert.Null(upgradedPatient.ArchivedAtUtc);
            Assert.Null(upgradedPatient.ArchiveReason);
            Assert.Equal("Legacy appointment", await upgraded.Appointments
                .Select(appointment => appointment.Purpose)
                .SingleAsync());
            Assert.Equal("Legacy audit record", await upgraded.AuditLogs
                .Select(log => log.Details)
                .SingleAsync());
            Assert.Equal(1, await upgraded.RecordVersions.CountAsync());
            Assert.Equal(0, await upgraded.StaffMembers.CountAsync(staff =>
                staff.Role == StaffRoles.SuperAdmin));
            Assert.Equal(
                ApplicationSetupStatuses.LegacyEnrollmentPending,
                await upgraded.ApplicationSetupStates.Select(state => state.State).SingleAsync());
        }
    }

    [Fact]
    public async Task Migration_InvalidRoleFailsWithoutRewritingAccountOrCompletingMigration()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using (var legacy = await database.Factory.CreateDbContextAsync())
        {
            await legacy.Database.MigrateAsync(PreviousMigration);
            await legacy.Database.ExecuteSqlRawAsync(
                "INSERT INTO StaffMembers (Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) " +
                "VALUES ('invalid-role', 'INVALID-ROLE', 'preserve-hash', '0123456789abcdef0123456789abcdef', 'ClinicOwner', 1, '2025-01-01 00:00:00');");
        }

        await using var migrationContext = await database.Factory.CreateDbContextAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => migrationContext.Database.MigrateAsync());

        Assert.Equal("ClinicOwner", await migrationContext.Database
            .SqlQueryRaw<string>("SELECT Role AS Value FROM StaffMembers WHERE Id = 1")
            .SingleAsync());
        Assert.DoesNotContain(CurrentMigration,
            await migrationContext.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await migrationContext.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = 'ApplicationSetupStates'")
            .SingleAsync());
    }

    [Fact]
    public async Task SqliteSafeguards_RejectUnknownRolesAndDuplicateSuperAdmins()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using var db = await database.Factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO StaffMembers (Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) " +
            "VALUES ('bad-role', 'BAD-ROLE', 'hash', '0123456789abcdef0123456789abcdef', 'ClinicOwner', 1, CURRENT_TIMESTAMP);"));

        await db.Database.ExecuteSqlRawAsync(
            "DROP TRIGGER TR_StaffMembers_ValidateRole_Insert;");
        await StaffDatabaseSafeguards.EnsureAsync(db);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO StaffMembers (Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) " +
            "VALUES ('bad-role-retry', 'BAD-ROLE-RETRY', 'hash', '0123456789abcdef0123456789abcdef', 'ClinicOwner', 1, CURRENT_TIMESTAMP);"));

        db.StaffMembers.Add(CreateStaff("first-owner", StaffRoles.SuperAdmin));
        await db.SaveChangesAsync();
        db.StaffMembers.Add(CreateStaff("second-owner", StaffRoles.SuperAdmin));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task CompletedSuperAdmin_IsProtectedByDatabaseTriggers()
    {
        await using var database = await MigrationDatabase.CreateAsync();
        await using var db = await database.Factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();
        var service = new FirstAdminSetupService(
            new StaffRepository(database.Factory));
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            (await service.AcquireReservationAsync()).Reservation);
        await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateStaff("protected-owner"));

        var owner = await db.StaffMembers.SingleAsync();
        owner.Role = StaffRoles.Admin;
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        owner = await db.StaffMembers.SingleAsync();
        owner.IsActive = false;
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        owner = await db.StaffMembers.SingleAsync();
        db.StaffMembers.Remove(owner);
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
    }

    private static Staff CreateStaff(string username, string role = StaffRoles.Staff) => new()
    {
        Username = username,
        NormalizedUsername = UsernameNormalizer.Normalize(username),
        PasswordHash = "test-password-hash",
        SecurityStamp = Guid.NewGuid().ToString("N"),
        Role = role,
        IsActive = true
    };

    private static IReadOnlyDictionary<string, string> ValidClinicProfile() =>
        new Dictionary<string, string>
        {
            [SystemSettingKeys.Clinic.Name] = "Fresh Clinic",
            [SystemSettingKeys.Clinic.Address] = "Clinic address",
            [SystemSettingKeys.Clinic.ContactNumber] = "123456789",
            [SystemSettingKeys.Clinic.Email] = "clinic@example.test"
        };

    private sealed class MigrationDatabase : IAsyncDisposable
    {
        private readonly string _path;

        public TestClinicDbContextFactory Factory { get; }

        private MigrationDatabase(string path)
        {
            _path = path;
            Factory = new TestClinicDbContextFactory(path);
        }

        public static Task<MigrationDatabase> CreateAsync()
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                $"GoldiSuperAdminMigration_{Guid.NewGuid():N}.db");
            return Task.FromResult(new MigrationDatabase(path));
        }

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
            {
                string candidate = _path + suffix;
                if (File.Exists(candidate))
                {
                    File.Delete(candidate);
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
