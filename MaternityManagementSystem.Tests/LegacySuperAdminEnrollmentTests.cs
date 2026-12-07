using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class LegacySuperAdminEnrollmentTests
{
    private const string Migration = "20261207183000_AddSuperAdminSetupAndRoleSafeguards";

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public async Task Enrollment_CreatesNewOwnerAndPreservesExistingAccounts(int adminCount, bool inactive)
    {
        await using var database = await TestDatabaseFile.CreateAsync();
        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
            var state = await db.ApplicationSetupStates.SingleAsync();
            state.State = ApplicationSetupStatuses.LegacyEnrollmentPending;
            await db.SaveChangesAsync();
            for (int i = 0; i < adminCount; i++)
            {
                db.StaffMembers.Add(new Staff
                {
                    Username = $"legacy-admin-{i}",
                    NormalizedUsername = $"LEGACY-ADMIN-{i}",
                    PasswordHash = $"preserved-hash-{i}",
                    SecurityStamp = $"stamp-{i}",
                    Role = StaffRoles.Admin,
                    IsActive = !inactive,
                    CreatedAtUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                });
            }
            await db.SaveChangesAsync();
        }

        var service = new LegacySuperAdminEnrollmentService(new StaffRepository(database.Factory));
        var result = await service.EnrollAsync("Owner Person", "Clinic owner", true,
            "new-owner", "secure-enrollment-password", "secure-enrollment-password");
        Assert.Equal(LegacySuperAdminEnrollmentStatus.Enrolled, result.Status);

        await using var verify = await database.Factory.CreateDbContextAsync();
        var all = await verify.StaffMembers.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(adminCount + 1, all.Count);
        Assert.Equal(1, all.Count(s => s.Role == StaffRoles.SuperAdmin));
        for (int i = 0; i < adminCount; i++)
        {
            var old = all.Single(s => s.Username == $"legacy-admin-{i}");
            Assert.Equal(StaffRoles.Admin, old.Role);
            Assert.Equal($"preserved-hash-{i}", old.PasswordHash);
            Assert.Equal($"stamp-{i}", old.SecurityStamp);
            Assert.Equal(!inactive, old.IsActive);
        }
        var log = await verify.AuditLogs.SingleAsync(a => a.Action == "LegacySuperAdminEnrolled");
        Assert.Equal(all.Single(s => s.Role == StaffRoles.SuperAdmin).Id, log.EntityId);
        Assert.Contains("Owner Person", log.Details);
        Assert.Contains("Clinic owner", log.Details);
        Assert.Contains("personally authorize", log.Details);
        Assert.DoesNotContain("secure-enrollment-password", log.Details);
        Assert.Equal(ApplicationSetupStatuses.LegacyEnrollmentCompleted,
            (await verify.ApplicationSetupStates.SingleAsync()).State);

        if (adminCount > 0 && !inactive)
        {
            Staff originalAdmin = all.Single(s => s.Username == "legacy-admin-0");
            var session = new SessionService();
            session.StartSession(new UserSession(originalAdmin.Id, originalAdmin.Username,
                originalAdmin.Role, originalAdmin.SecurityStamp));
            var authorization = new AuthorizationService(session, new StaffRepository(database.Factory));
            await authorization.EnsureCanManageStaffAccountsAsync();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => authorization.EnsureCanManageAdminAccountsAsync());
        }
    }

    [Theory]
    [InlineData("", "Owner", true, "owner-user", "secure-enrollment-password", "secure-enrollment-password")]
    [InlineData("Owner", "", true, "owner-user", "secure-enrollment-password", "secure-enrollment-password")]
    [InlineData("Owner", "Owner", false, "owner-user", "secure-enrollment-password", "secure-enrollment-password")]
    [InlineData("Owner", "Owner", true, "owner-user", "short", "short")]
    [InlineData("Owner", "Owner", true, "owner-user", "secure-enrollment-password", "not-the-same-password")]
    public async Task Enrollment_RejectsMissingAttestationOrInvalidCredentials(
        string name, string capacity, bool attested, string username, string password, string confirmation)
    {
        await using var database = await TestDatabaseFile.CreateAsync();
        await PreparePendingAsync(database.Factory);
        var service = new LegacySuperAdminEnrollmentService(new StaffRepository(database.Factory));
        var result = await service.EnrollAsync(name, capacity, attested, username, password, confirmation);
        Assert.Equal(LegacySuperAdminEnrollmentStatus.Failed, result.Status);
        await using var db = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await db.StaffMembers.ToListAsync());
        Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(ApplicationSetupStatuses.LegacyEnrollmentPending,
            (await db.ApplicationSetupStates.SingleAsync()).State);
    }

    [Fact]
    public async Task AuditFailureRollsBackAndAllowsRetry()
    {
        await using var database = await TestDatabaseFile.CreateAsync();
        await PreparePendingAsync(database.Factory);
        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER FailEnrollmentAudit BEFORE INSERT ON AuditLogs " +
                "WHEN NEW.Action = 'LegacySuperAdminEnrolled' BEGIN " +
                "SELECT RAISE(ABORT, 'injected audit failure'); END;");
        }
        var service = new LegacySuperAdminEnrollmentService(new StaffRepository(database.Factory));
        var failed = await service.EnrollAsync("Owner", "Owner", true, "new-owner",
            "secure-enrollment-password", "secure-enrollment-password");
        Assert.Equal(LegacySuperAdminEnrollmentStatus.Failed, failed.Status);
        await using (var verify = await database.Factory.CreateDbContextAsync())
        {
            Assert.Empty(await verify.StaffMembers.ToListAsync());
            Assert.Empty(await verify.AuditLogs.ToListAsync());
            Assert.Equal(ApplicationSetupStatuses.LegacyEnrollmentPending,
                (await verify.ApplicationSetupStates.SingleAsync()).State);
            await verify.Database.ExecuteSqlRawAsync("DROP TRIGGER FailEnrollmentAudit;");
        }
        var retry = await service.EnrollAsync("Owner", "Owner", true, "new-owner",
            "secure-enrollment-password", "secure-enrollment-password");
        Assert.Equal(LegacySuperAdminEnrollmentStatus.Enrolled, retry.Status);
    }

    [Fact]
    public async Task RepeatedAndConcurrentEnrollmentCannotCreateSecondSuperAdmin()
    {
        await using var database = await TestDatabaseFile.CreateAsync();
        await PreparePendingAsync(database.Factory);
        var service1 = new LegacySuperAdminEnrollmentService(new StaffRepository(database.Factory));
        var service2 = new LegacySuperAdminEnrollmentService(new StaffRepository(database.Factory));
        Task<LegacySuperAdminEnrollmentResult> first = service1.EnrollAsync("Owner", "Owner", true,
            "owner-one", "secure-enrollment-password", "secure-enrollment-password");
        Task<LegacySuperAdminEnrollmentResult> second = service2.EnrollAsync("Owner", "Owner", true,
            "owner-two", "secure-enrollment-password", "secure-enrollment-password");
        LegacySuperAdminEnrollmentResult[] results = await Task.WhenAll(first, second);
        Assert.Single(results, r => r.Status == LegacySuperAdminEnrollmentStatus.Enrolled);
        Assert.Single(results, r => r.Status == LegacySuperAdminEnrollmentStatus.AlreadyCompleted);

        var repeated = await service1.EnrollAsync("Owner", "Owner", true, "owner-three",
            "secure-enrollment-password", "secure-enrollment-password");
        Assert.Equal(LegacySuperAdminEnrollmentStatus.AlreadyCompleted, repeated.Status);
        await using var db = await database.Factory.CreateDbContextAsync();
        Assert.Equal(1, await db.StaffMembers.CountAsync(s => s.Role == StaffRoles.SuperAdmin));
        Assert.Single(await db.AuditLogs.Where(a => a.Action == "LegacySuperAdminEnrolled").ToListAsync());
    }

    private static async Task PreparePendingAsync(TestClinicDbContextFactory factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.MigrateAsync(Migration);
        var state = await db.ApplicationSetupStates.SingleAsync();
        state.State = ApplicationSetupStatuses.LegacyEnrollmentPending;
        await db.SaveChangesAsync();
    }

    private sealed class TestDatabaseFile : IAsyncDisposable
    {
        private readonly string _path;
        public TestClinicDbContextFactory Factory { get; }
        private TestDatabaseFile(string path) { _path = path; Factory = new TestClinicDbContextFactory(path); }
        public static Task<TestDatabaseFile> CreateAsync() => Task.FromResult(new TestDatabaseFile(
            Path.Combine(Path.GetTempPath(), $"GoldiEnrollment_{Guid.NewGuid():N}.db")));
        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
                if (File.Exists(_path + suffix)) File.Delete(_path + suffix);
            return ValueTask.CompletedTask;
        }
    }
}
