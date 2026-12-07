using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class FirstAdminSetupServiceTests
{
    [Fact]
    public async Task AcquireReservationAsync_RejectsASecondOwner()
    {
        await using var database = await TestDatabase.CreateAsync();
        var firstOwner = CreateService(database);
        var secondOwner = CreateService(database);

        FirstAdminSetupResult first =
            await firstOwner.AcquireReservationAsync();
        FirstAdminSetupResult second =
            await secondOwner.AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.ReservationAcquired,
            first.Status);
        Assert.NotNull(first.Reservation);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationAlreadyOwnedByAnotherProcess,
            second.Status);
        Assert.Null(second.Reservation);
    }

    [Fact]
    public async Task AcquireReservationAsync_WhenCalledConcurrently_GrantsOneOwner()
    {
        await using var database = await TestDatabase.CreateAsync();
        var firstOwner = CreateService(database);
        var secondOwner = CreateService(database);
        var startGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        Task<FirstAdminSetupResult> firstAttempt = Task.Run(async () =>
        {
            await startGate.Task;
            return await firstOwner.AcquireReservationAsync();
        });
        Task<FirstAdminSetupResult> secondAttempt = Task.Run(async () =>
        {
            await startGate.Task;
            return await secondOwner.AcquireReservationAsync();
        });

        startGate.SetResult();
        FirstAdminSetupResult[] results =
            await Task.WhenAll(firstAttempt, secondAttempt);

        Assert.Single(results, result =>
            result.Status == FirstAdminSetupStatus.ReservationAcquired);
        Assert.Single(results, result =>
            result.Status ==
                FirstAdminSetupStatus.ReservationAlreadyOwnedByAnotherProcess);
    }

    [Fact]
    public async Task ReleaseReservationAsync_AllowsTheOwnerToReleaseAndReacquire()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);

        FirstAdminSetupReservation firstReservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await service.AcquireReservationAsync()).Reservation);

        FirstAdminSetupResult released =
            await service.ReleaseReservationAsync(firstReservation);
        FirstAdminSetupResult reacquired =
            await service.AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.ReservationReleased,
            released.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationAcquired,
            reacquired.Status);
        Assert.NotEqual(
            firstReservation.OwnerToken,
            reacquired.Reservation?.OwnerToken);
    }

    [Fact]
    public async Task ReleaseReservationAsync_DoesNotReleaseAnotherOwnersReservation()
    {
        await using var database = await TestDatabase.CreateAsync();
        var owner = CreateService(database);
        var competitor = CreateService(database);

        FirstAdminSetupReservation reservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await owner.AcquireReservationAsync()).Reservation);
        var wrongOwner = new FirstAdminSetupReservation(
            Guid.NewGuid().ToString("N"));

        FirstAdminSetupResult rejected =
            await competitor.ReleaseReservationAsync(wrongOwner);
        FirstAdminSetupResult stillOwned =
            await competitor.AcquireReservationAsync();
        FirstAdminSetupResult released =
            await owner.ReleaseReservationAsync(reservation);

        Assert.Equal(
            FirstAdminSetupStatus.ReservationLostOrInvalid,
            rejected.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationAlreadyOwnedByAnotherProcess,
            stillOwned.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationReleased,
            released.Status);
    }

    [Fact]
    public async Task ExpiredReservation_CanBeRecoveredAndStaleOwnerCannotMutateIt()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider();
        var formerOwner = CreateService(database, clock);
        var newOwner = CreateService(database, clock);

        FirstAdminSetupReservation oldReservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await formerOwner.AcquireReservationAsync()).Reservation);

        clock.Advance(FirstAdminSetupService.ReservationLeaseDuration +
            TimeSpan.FromSeconds(1));

        FirstAdminSetupResult expiredRenewal =
            await formerOwner.RenewReservationAsync(oldReservation);
        FirstAdminSetupResult expiredCompletion =
            await formerOwner.CreateInitialSuperAdminAsync(
                oldReservation,
                CreateAdmin("expiredadmin"));
        FirstAdminSetupResult recovered =
            await newOwner.AcquireReservationAsync();
        FirstAdminSetupReservation currentReservation =
            Assert.IsType<FirstAdminSetupReservation>(
                recovered.Reservation);

        FirstAdminSetupResult staleRelease =
            await formerOwner.ReleaseReservationAsync(oldReservation);
        FirstAdminSetupResult staleCompletion =
            await formerOwner.CreateInitialSuperAdminAsync(
                oldReservation,
                CreateAdmin("staleadmin"));
        FirstAdminSetupResult successfulCompletion =
            await newOwner.CreateInitialSuperAdminAsync(
                currentReservation,
                CreateAdmin("currentadmin"));

        Assert.Equal(
            FirstAdminSetupStatus.ReservationExpired,
            expiredRenewal.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationExpired,
            expiredCompletion.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationAcquiredAfterExpiration,
            recovered.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationLostOrInvalid,
            staleRelease.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationLostOrInvalid,
            staleCompletion.Status);
        Assert.Equal(
            FirstAdminSetupStatus.InitialSuperAdminCreated,
            successfulCompletion.Status);

        await using var verificationContext =
            await database.Factory.CreateDbContextAsync();
        var savedAdmin =
            await verificationContext.StaffMembers.SingleAsync();
        Assert.Equal("currentadmin", savedAdmin.Username);
        Assert.Equal(StaffRoles.SuperAdmin, savedAdmin.Role);
        Assert.True(savedAdmin.IsActive);

        Assert.DoesNotContain(
            await verificationContext.SystemSettings.ToListAsync(),
            setting => setting.Key == "Internal.FirstRunSetup.Reservation");
    }

    [Fact]
    public async Task AcquireReservationAsync_TreatsInactiveStaffAsSetupComplete()
    {
        await using var database = await TestDatabase.CreateAsync();
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "inactiveadmin",
            PasswordHash = "test-hash",
            Role = StaffRoles.Admin,
            IsActive = false
        });
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "inactivestaff",
            PasswordHash = "test-hash",
            Role = StaffRoles.Staff,
            IsActive = false
        });

        FirstAdminSetupResult result =
            await CreateService(database).AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.SetupAlreadyCompleted,
            result.Status);
        Assert.Null(result.Reservation);
    }

    [Fact]
    public async Task FailedAdminInsert_DoesNotCreateAdminOrConsumeReservation()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        FirstAdminSetupReservation reservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await service.AcquireReservationAsync()).Reservation);

        await using (var context =
                     await database.Factory.CreateDbContextAsync())
        {
            await context.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER RejectInitialAdmin " +
                "BEFORE INSERT ON StaffMembers " +
                "BEGIN SELECT RAISE(ABORT, 'forced setup failure'); END;");
        }

        FirstAdminSetupResult failed =
            await service.CreateInitialSuperAdminAsync(
                reservation,
                CreateAdmin("retryadmin"));

        await using (var verificationContext =
                     await database.Factory.CreateDbContextAsync())
        {
            Assert.Empty(await verificationContext.StaffMembers.ToListAsync());
        }

        await using (var context =
                     await database.Factory.CreateDbContextAsync())
        {
            await context.Database.ExecuteSqlRawAsync(
                "DROP TRIGGER RejectInitialAdmin;");
        }

        FirstAdminSetupResult retry =
            await service.CreateInitialSuperAdminAsync(
                reservation,
                CreateAdmin("retryadmin"));

        Assert.Equal(
            FirstAdminSetupStatus.PersistenceFailure,
            failed.Status);
        Assert.NotNull(failed.Error);
        Assert.Equal(
            FirstAdminSetupStatus.InitialSuperAdminCreated,
            retry.Status);
    }

    [Fact]
    public async Task InitialSetup_CommitsAdminClinicSettingsAuditAndReservationTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var seedContext = await database.Factory.CreateDbContextAsync())
        {
            string[] keys =
            [
                SystemSettingKeys.Clinic.Name,
                SystemSettingKeys.Clinic.Address,
                SystemSettingKeys.Clinic.ContactNumber,
                SystemSettingKeys.Clinic.Email
            ];
            seedContext.SystemSettings.AddRange(keys.Select(key => new SystemSetting
            {
                Key = key,
                Value = SystemSettingDefaults.Values[key]
            }));
            await seedContext.SaveChangesAsync();
        }
        var service = CreateService(database);
        FirstAdminSetupReservation reservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await service.AcquireReservationAsync()).Reservation);
        var profile = new Dictionary<string, string>
        {
            [SystemSettingKeys.Clinic.Name] = "  North Clinic ",
            [SystemSettingKeys.Clinic.Address] = "12 Example Road",
            [SystemSettingKeys.Clinic.ContactNumber] = "555-0100",
            [SystemSettingKeys.Clinic.Email] = "clinic@example.test"
        };

        FirstAdminSetupResult created = await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateAdmin("clinicadmin"),
            profile);

        Assert.Equal(FirstAdminSetupStatus.InitialSuperAdminCreated, created.Status);
        await using var db = await database.Factory.CreateDbContextAsync();
        Staff admin = await db.StaffMembers.SingleAsync();
        Assert.Equal(StaffRoles.SuperAdmin, admin.Role);
        Assert.True(admin.IsActive);

        var settings = await db.SystemSettings
            .Where(setting => setting.Key.StartsWith("Clinic."))
            .ToListAsync();
        Assert.Equal(4, settings.Count);
        Assert.Equal("North Clinic", settings.Single(setting =>
            setting.Key == SystemSettingKeys.Clinic.Name).Value);
        Assert.All(settings, setting => Assert.Equal(admin.Id, setting.UpdatedByStaffId));

        var audits = await db.AuditLogs
            .Where(audit => audit.EntityType == "SystemSetting")
            .ToListAsync();
        Assert.Equal(4, audits.Count);
        Assert.All(audits, audit =>
        {
            Assert.Equal(admin.Id, audit.StaffId);
            Assert.Equal(admin.Username, audit.Username);
            Assert.Equal("Update", audit.Action);
            Assert.NotNull(audit.EntityId);
        });
        Assert.False(await db.SystemSettings.AnyAsync(setting =>
            setting.Key == "Internal.FirstRunSetup.Reservation"));
    }

    [Fact]
    public async Task AuditFailure_RollsBackAdminSettingsAndReservationConsumption()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        FirstAdminSetupReservation reservation =
            Assert.IsType<FirstAdminSetupReservation>(
                (await service.AcquireReservationAsync()).Reservation);
        var profile = new Dictionary<string, string>
        {
            [SystemSettingKeys.Clinic.Name] = "North Clinic",
            [SystemSettingKeys.Clinic.Address] = "12 Example Road",
            [SystemSettingKeys.Clinic.ContactNumber] = "555-0100",
            [SystemSettingKeys.Clinic.Email] = "clinic@example.test"
        };

        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER RejectSetupAudit BEFORE INSERT ON AuditLogs " +
                "BEGIN SELECT RAISE(ABORT, 'forced audit failure'); END;");
        }

        FirstAdminSetupResult failed = await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateAdmin("rollbackadmin"),
            profile);

        Assert.Equal(FirstAdminSetupStatus.PersistenceFailure, failed.Status);
        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            Assert.Empty(await db.StaffMembers.ToListAsync());
            Assert.Empty(await db.AuditLogs.ToListAsync());
            Assert.Empty(await db.SystemSettings.Where(setting =>
                setting.Key.StartsWith("Clinic.")).ToListAsync());
            Assert.True(await db.SystemSettings.AnyAsync(setting =>
                setting.Key == "Internal.FirstRunSetup.Reservation"));
        }

        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectSetupAudit;");
        }

        FirstAdminSetupResult retry = await service.CreateInitialSuperAdminAsync(
            reservation,
            CreateAdmin("rollbackadmin"),
            profile);
        Assert.Equal(FirstAdminSetupStatus.InitialSuperAdminCreated, retry.Status);
    }

    [Fact]
    public async Task AcquireReservationAsync_ReportsPersistenceFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var context =
                     await database.Factory.CreateDbContextAsync())
        {
            await context.Database.ExecuteSqlRawAsync(
                "DROP TABLE SystemSettings;");
        }

        FirstAdminSetupResult result =
            await CreateService(database).AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.PersistenceFailure,
            result.Status);
        Assert.NotNull(result.Error);
    }

    private static FirstAdminSetupService CreateService(
        TestDatabase database,
        TimeProvider? timeProvider = null)
    {
        return new FirstAdminSetupService(
            new StaffRepository(database.Factory, timeProvider));
    }

    private static Staff CreateAdmin(string username)
    {
        return new Staff
        {
            Username = username,
            PasswordHash = "test-password-hash",
            Role = StaffRoles.Staff,
            IsActive = false
        };
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration)
        {
            _now += duration;
        }
    }
}
