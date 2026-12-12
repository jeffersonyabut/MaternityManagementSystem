using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;

namespace MaternityManagementSystem.Tests;

public sealed class AppointmentMigrationDowngradeGuardTests
{
    private const string BeforeAttendanceMigration =
        "20261207183000_AddSuperAdminSetupAndRoleSafeguards";
    private const string AttendanceMigration =
        "20261209120000_AddAppointmentAttendanceTracking";
    private const string NoShowMigration =
        "20261209180000_AddAppointmentNoShowDetection";
    private const string NoShowEligibilityMigration =
        "20261212120000_AddAppointmentNoShowDetectionEligibility";

    private sealed class TemporaryMigrationDatabase : IAsyncDisposable
    {
        private readonly string _path = Path.Combine(
            Path.GetTempPath(), $"GoldiMigrationDowngrade_{Guid.NewGuid():N}.db");
        private readonly ClinicDbContext _context;

        public ClinicDbContext Context => _context;

        public TemporaryMigrationDatabase()
        {
            var options = new DbContextOptionsBuilder<ClinicDbContext>()
                .UseSqlite($"Data Source={_path}")
                .Options;
            _context = new ClinicDbContext(options);
        }

        public Task MigrateAsync(string migrationId) =>
            _context.Database.MigrateAsync(migrationId);

        public async Task<int> AddAppointmentAsync(string status = "Scheduled")
        {
            await _context.Database.ExecuteSqlRawAsync(
                "INSERT INTO Patients (PatientNumber, FirstName, LastName, CreatedAtUtc) " +
                "VALUES ({0}, 'Test', 'Patient', '2026-01-01 00:00:00')",
                $"MIG-{Guid.NewGuid():N}"[..12]);
            int patientId = await _context.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM Patients ORDER BY Id DESC LIMIT 1")
                .SingleAsync();
            await _context.Database.ExecuteSqlRawAsync(
                "INSERT INTO Appointments " +
                "(PatientId, AppointmentDate, StartTime, Purpose, Status, CreatedAtUtc, IsArchived, ScheduleRevision) " +
                "VALUES ({0}, '2026-12-10', '09:00:00', 'Test appointment', {1}, '2026-01-01 00:00:00', 0, 1)",
                patientId, status);

            return await _context.Database.SqlQueryRaw<int>(
                "SELECT Id AS Value FROM Appointments ORDER BY Id DESC LIMIT 1")
                .SingleAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await _context.DisposeAsync();
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
            {
                string candidate = _path + suffix;
                if (File.Exists(candidate)) File.Delete(candidate);
            }
        }
    }

    [Fact]
    public async Task AttendanceRollback_SucceedsWhenNoAttendanceDataExists()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(AttendanceMigration);
        await database.AddAppointmentAsync();

        await database.MigrateAsync(BeforeAttendanceMigration);

        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Appointments') " +
            "WHERE name IN ('AttendanceStatus', 'ArrivedAtUtc', 'ArrivedByStaffId')")
            .SingleAsync());
    }

    [Fact]
    public async Task AttendanceRollback_IsBlockedWhenAttendanceStatusIsRecorded()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(AttendanceMigration);
        int appointmentId = await database.AddAppointmentAsync();
        await database.Context.Database.ExecuteSqlRawAsync(
            "UPDATE Appointments SET AttendanceStatus = 'Arrived' WHERE Id = {0}",
            appointmentId);

        await AssertAttendanceRollbackBlockedAsync(database);
    }

    [Fact]
    public async Task AttendanceRollback_IsBlockedWhenArrivalTimestampExists()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(AttendanceMigration);
        int appointmentId = await database.AddAppointmentAsync();
        await database.Context.Database.ExecuteSqlRawAsync(
            "UPDATE Appointments SET ArrivedAtUtc = '2026-12-10 09:00:00' WHERE Id = {0}",
            appointmentId);

        await AssertAttendanceRollbackBlockedAsync(database);
    }

    [Fact]
    public async Task AttendanceRollback_IsBlockedWhenStaffAttributionExists()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(AttendanceMigration);
        int appointmentId = await database.AddAppointmentAsync();
        await database.Context.Database.ExecuteSqlRawAsync(
            "UPDATE Appointments SET ArrivedByStaffId = 7 WHERE Id = {0}",
            appointmentId);

        await AssertAttendanceRollbackBlockedAsync(database);
    }

    [Fact]
    public async Task NoShowRollback_SucceedsWhenNoDetectionTimestampExists()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowMigration);
        await database.AddAppointmentAsync();

        await database.MigrateAsync(AttendanceMigration);

        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Appointments') " +
            "WHERE name = 'NoShowDetectedAtUtc'")
            .SingleAsync());
    }

    [Fact]
    public async Task NoShowRollback_IsBlockedWhenDetectionTimestampExists()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowMigration);
        int appointmentId = await database.AddAppointmentAsync();
        await database.Context.Database.ExecuteSqlRawAsync(
            "UPDATE Appointments SET NoShowDetectedAtUtc = '2026-12-11 01:00:00' WHERE Id = {0}",
            appointmentId);

        Exception exception = await Assert.ThrowsAnyAsync<Exception>(
            () => database.MigrateAsync(AttendanceMigration));

        Assert.Contains("No-show detection timestamps exist", exception.ToString());
        Assert.Contains(NoShowMigration, await database.Context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task NoShowRollback_AllowsManualNoShowWithoutDetectionTimestamp()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowMigration);
        int appointmentId = await database.AddAppointmentAsync("No-show");

        await database.MigrateAsync(AttendanceMigration);

        Assert.Equal("No-show", await database.Context.Database.SqlQueryRaw<string>(
            "SELECT Status AS Value FROM Appointments WHERE Id = {0}", appointmentId)
            .SingleAsync());
        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Appointments') " +
            "WHERE name = 'NoShowDetectedAtUtc'")
            .SingleAsync());
    }

    [Fact]
    public async Task NoShowEligibilityRollback_SucceedsWhenAllValuesAreFalse()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowEligibilityMigration);
        await database.AddAppointmentAsync();
        await database.AddAppointmentAsync("Confirmed");

        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM Appointments " +
            "WHERE IsNoShowDetectionEligible <> 0")
            .SingleAsync());

        await database.MigrateAsync(NoShowMigration);

        Assert.DoesNotContain(NoShowEligibilityMigration,
            await database.Context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task NoShowEligibilityRollback_IsBlockedAndPreservesColumnAndTrueValue()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowEligibilityMigration);
        int appointmentId = await database.AddAppointmentAsync();
        await database.Context.Database.ExecuteSqlRawAsync(
            "UPDATE Appointments SET IsNoShowDetectionEligible = 1 WHERE Id = {0}",
            appointmentId);

        Exception exception = await Assert.ThrowsAnyAsync<Exception>(
            () => database.MigrateAsync(NoShowMigration));

        Assert.Contains("remain eligible for automatic No-show detection", exception.ToString());
        Assert.Contains(NoShowEligibilityMigration,
            await database.Context.Database.GetAppliedMigrationsAsync());
        Assert.Equal(1, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT IsNoShowDetectionEligible AS Value FROM Appointments WHERE Id = {0}",
            appointmentId)
            .SingleAsync());
        Assert.Equal(1, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Appointments') " +
            "WHERE name = 'IsNoShowDetectionEligible'")
            .SingleAsync());
    }

    [Fact]
    public async Task NoShowEligibilityRollback_RemovesColumnAfterSuccessfulDowngrade()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(NoShowEligibilityMigration);

        await database.MigrateAsync(NoShowMigration);

        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Appointments') " +
            "WHERE name = 'IsNoShowDetectionEligible'")
            .SingleAsync());
    }

    private static async Task AssertAttendanceRollbackBlockedAsync(
        TemporaryMigrationDatabase database)
    {
        Exception exception = await Assert.ThrowsAnyAsync<Exception>(
            () => database.MigrateAsync(BeforeAttendanceMigration));

        Assert.Contains("appointment attendance data exists", exception.ToString());
        Assert.Contains(AttendanceMigration,
            await database.Context.Database.GetAppliedMigrationsAsync());
    }
}
