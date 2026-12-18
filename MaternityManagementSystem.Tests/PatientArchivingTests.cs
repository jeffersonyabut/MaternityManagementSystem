using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Data.Sqlite;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class PatientArchivingTests
{
    private const string LastMigrationBeforePatientArchiving =
        "20261212160000_AddStaffLoginThrottling";
    private static readonly DateTime NowUtc = new(2026, 12, 18, 2, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow => NowUtc;
    }

    private static async Task<(PatientService Service, TestDatabase Database)> CreateAsync(bool admin = true)
    {
        var database = await TestDatabase.CreateAsync();
        int staffId;
        string stamp;
        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            var staff = new Staff
            {
                Username = "archive-test-admin",
                PasswordHash = "synthetic-test-hash",
                Role = admin ? StaffRoles.Admin : StaffRoles.Staff,
                IsActive = true,
                CreatedAtUtc = NowUtc
            };
            db.StaffMembers.Add(staff);
            await db.SaveChangesAsync();
            staffId = staff.Id;
            stamp = staff.SecurityStamp;
        }

        var session = new SessionService();
        session.StartSession(new UserSession(staffId, "archive-test-admin",
            admin ? StaffRoles.Admin : StaffRoles.Staff, stamp));
        var auth = new AuthorizationService(session, new StaffRepository(database.Factory));
        var patients = new PatientRepository(database.Factory);
        var service = new PatientService(patients, auth, session,
            new RegionalSettingsService(new SystemSettingRepository(database.Factory)),
            clock: new FixedClock());
        return (service, database);
    }

    private static Patient NewPatient(string number) => new()
    {
        PatientNumber = number, FirstName = "Test", LastName = "Patient",
        ContactNumber = "09170000000", CreatedAtUtc = NowUtc
    };

    [Fact]
    public async Task AddPatientArchivingMigration_ExistingPatientsRemainActive()
    {
        string path = Path.Combine(Path.GetTempPath(), $"GoldiPatientArchiveMigration_{Guid.NewGuid():N}.db");
        try
        {
            var factory = new TestClinicDbContextFactory(path);
            await using (var db = await factory.CreateDbContextAsync())
            {
                IMigrator migrator = db.GetService<IMigrator>();
                await migrator.MigrateAsync(LastMigrationBeforePatientArchiving);
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO Patients (PatientNumber, FirstName, LastName, CreatedAtUtc)
                    VALUES ('LEGACY-ARCHIVE-001', 'Legacy', 'Patient', '2025-01-01 00:00:00');
                    """);
                await migrator.MigrateAsync();
            }
            await using var verify = await factory.CreateDbContextAsync();
            var legacy = await verify.Patients.SingleAsync(item => item.PatientNumber == "LEGACY-ARCHIVE-001");
            Assert.False(legacy.IsArchived);
            Assert.Null(legacy.ArchivedAtUtc);
            Assert.Null(legacy.ArchiveReason);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
                if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }

    [Fact]
    public async Task ArchiveAndRestore_PreservesOriginalPatientAndAuditHistory()
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-001");
                db.Patients.Add(patient);
                await db.SaveChangesAsync();
                id = patient.Id;
            }

            string maxReason = new('r', 1000);
            await service.ArchivePatientAsync(id, maxReason);
            Assert.Empty(await service.SearchPatientsPageAsync("ARCHIVE-001", 1, 10));
            Assert.Single(await service.SearchArchivedPatientsPageAsync("ARCHIVE-001", 1, 10));
            Patient archived = (await service.GetPatientByIdAsync(id))!;
            Assert.True(archived.IsArchived);
            Assert.Equal(maxReason, archived.ArchiveReason);
            Assert.NotNull(archived.ArchivedAtUtc);

            await service.RestorePatientAsync(id);
            Patient restored = (await service.GetPatientByIdAsync(id))!;
            Assert.Equal(id, restored.Id);
            Assert.Equal("ARCHIVE-001", restored.PatientNumber);
            Assert.False(restored.IsArchived);
            Assert.Null(restored.ArchiveReason);
            Assert.Null(restored.ArchivedAtUtc);
            await using var auditContext = await database.Factory.CreateDbContextAsync();
            Assert.Equal(2, await auditContext.AuditLogs
                .CountAsync(log => log.EntityType == "Patient" && log.EntityId == id &&
                    (log.Action == "Archived" || log.Action == "Restored")));
        }
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\t")]
    public async Task ArchivePatientAsync_RequiresReason(string reason)
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-002"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); id = patient.Id;
            }
            await Assert.ThrowsAsync<ArgumentException>(() => service.ArchivePatientAsync(id, reason));
        }
    }

    [Fact]
    public async Task ArchivePatientAsync_RejectsReasonOverOneThousandCharacters()
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-003"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); id = patient.Id;
            }
            await Assert.ThrowsAsync<ArgumentException>(() => service.ArchivePatientAsync(id, new string('x', 1001)));
        }
    }

    [Fact]
    public async Task ArchivePatientAsync_BlocksCurrentPregnancyAndFutureAppointments()
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int patientId;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-004"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); patientId = patient.Id;
                db.Pregnancies.Add(new Pregnancy { PatientId = patientId, Status = "Current" });
                await db.SaveChangesAsync();
            }
            InvalidOperationException pregnancyBlock = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ArchivePatientAsync(patientId, "Resolved care"));
            Assert.Contains("ongoing pregnancy", pregnancyBlock.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("update the pregnancy record", pregnancyBlock.Message, StringComparison.OrdinalIgnoreCase);
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                db.Pregnancies.RemoveRange(db.Pregnancies);
                db.Appointments.Add(new Appointment
                {
                    PatientId = patientId, AppointmentDate = new DateOnly(2099, 1, 1),
                    StartTime = new TimeOnly(9, 0), Status = "Confirmed", Purpose = "Follow up"
                });
                await db.SaveChangesAsync();
            }
            InvalidOperationException appointmentBlock = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ArchivePatientAsync(patientId, "Resolved care"));
            Assert.Contains("upcoming appointments", appointmentBlock.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("reschedule or cancel", appointmentBlock.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ArchivePatientAsync_AllowsHistoricalAndCancelledAppointments()
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-006"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); id = patient.Id;
                db.Appointments.AddRange(
                    new Appointment { PatientId = id, AppointmentDate = new DateOnly(2000, 1, 1), StartTime = new TimeOnly(9, 0), Status = "Scheduled", Purpose = "Historical" },
                    new Appointment { PatientId = id, AppointmentDate = new DateOnly(2099, 1, 1), StartTime = new TimeOnly(9, 0), Status = "Cancelled", Purpose = "Cancelled" });
                await db.SaveChangesAsync();
            }
            await service.ArchivePatientAsync(id, "Care completed");
            Assert.True((await service.GetPatientByIdAsync(id))!.IsArchived);
        }
    }

    [Fact]
    public async Task ArchivePatientAsync_AuditFailureRollsBackPatientUpdate()
    {
        var (service, database) = await CreateAsync();
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-007"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); id = patient.Id;
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TRIGGER FailPatientArchiveAudit
                    BEFORE INSERT ON AuditLogs
                    WHEN NEW.Action = 'Archived' AND NEW.EntityType = 'Patient'
                    BEGIN SELECT RAISE(ABORT, 'synthetic audit failure'); END;
                    """);
            }
            await Assert.ThrowsAsync<DbUpdateException>(() => service.ArchivePatientAsync(id, "Care completed"));
            await using var verify = await database.Factory.CreateDbContextAsync();
            var unchanged = await verify.Patients.SingleAsync(item => item.Id == id);
            Assert.False(unchanged.IsArchived);
            Assert.Null(unchanged.ArchivedAtUtc);
        }
    }

    [Fact]
    public async Task ArchivePatientAsync_RequiresAdministrator()
    {
        var (service, database) = await CreateAsync(admin: false);
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-005"); db.Patients.Add(patient);
                await db.SaveChangesAsync(); id = patient.Id;
            }
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ArchivePatientAsync(id, "Reason"));
        }
    }

    [Fact]
    public async Task RestorePatientAsync_RequiresAdministrator()
    {
        var (service, database) = await CreateAsync(admin: false);
        await using (database)
        {
            int id;
            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var patient = NewPatient("ARCHIVE-008");
                patient.IsArchived = true;
                patient.ArchivedAtUtc = NowUtc;
                patient.ArchiveReason = "Synthetic fixture";
                db.Patients.Add(patient);
                await db.SaveChangesAsync();
                id = patient.Id;
            }
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => service.RestorePatientAsync(id));
        }
    }
}
