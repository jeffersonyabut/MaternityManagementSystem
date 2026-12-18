using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class LoginThrottlingTests
{
    private const string Password = "synthetic-throttle-password";
    private const string ThrottlingMigration =
        "20261212160000_AddStaffLoginThrottling";
    private const string PreviousMigration =
        "20261212120000_AddAppointmentNoShowDetectionEligibility";

    [Fact]
    public async Task Authentication_FifthFailureLocksAndActiveAttemptsDoNotExtendExpiry()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 12, 2, 0, 0, TimeSpan.Zero));
        int staffId = await AddActiveStaffAsync(database, "threshold-user");
        var repository = new StaffRepository(database.Factory, clock);
        var authentication = new AuthenticationService(repository);

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            Assert.Null(await authentication.AuthenticateAsync(
                "threshold-user", "incorrect-synthetic-password"));
            Staff state = await GetStaffAsync(database, staffId);
            Assert.Equal(attempt, state.FailedLoginCount);
            Assert.Equal(attempt == 5, state.LockoutEndUtc is not null);
        }

        Staff locked = await GetStaffAsync(database, staffId);
        DateTime originalExpiry = Assert.IsType<DateTime>(locked.LockoutEndUtc);

        Assert.Null(await authentication.AuthenticateAsync(
            "threshold-user", "another-synthetic-password"));

        Staff afterLockedAttempt = await GetStaffAsync(database, staffId);
        Assert.Equal(5, afterLockedAttempt.FailedLoginCount);
        Assert.Equal(originalExpiry, afterLockedAttempt.LockoutEndUtc);
    }

    [Fact]
    public async Task Authentication_AfterLockoutExpiryStartsFreshFailureSequence()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 12, 2, 0, 0, TimeSpan.Zero));
        int staffId = await AddActiveStaffAsync(database, "expiry-user");
        var authentication = new AuthenticationService(
            new StaffRepository(database.Factory, clock));

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await authentication.AuthenticateAsync("expiry-user", "wrong-password");
        }

        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await authentication.AuthenticateAsync("expiry-user", "wrong-password"));

        Staff state = await GetStaffAsync(database, staffId);
        Assert.Equal(1, state.FailedLoginCount);
        Assert.Null(state.LockoutEndUtc);
    }

    [Fact]
    public async Task SuccessfulAuthentication_ResetsThrottleAcrossRepositoryContexts()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 12, 2, 0, 0, TimeSpan.Zero));
        int staffId = await AddActiveStaffAsync(database, "success-user");
        await using (var setup = await database.Factory.CreateDbContextAsync())
        {
            Staff staff = await setup.StaffMembers.SingleAsync(item => item.Id == staffId);
            staff.FailedLoginCount = 5;
            staff.LockoutEndUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(-1);
            await setup.SaveChangesAsync();
        }

        var authentication = new AuthenticationService(
            new StaffRepository(database.Factory, clock));
        Staff? authenticated = await authentication.AuthenticateAsync("success-user", Password);

        Assert.NotNull(authenticated);
        await using var verifyContext = await database.Factory.CreateDbContextAsync();
        Staff persisted = await verifyContext.StaffMembers.SingleAsync(item => item.Id == staffId);
        Assert.Equal(0, persisted.FailedLoginCount);
        Assert.Null(persisted.LockoutEndUtc);
    }

    [Fact]
    public async Task ConcurrentFailedAttempts_AreSerializedAndCannotExceedThreshold()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 12, 12, 2, 0, 0, TimeSpan.Zero));
        int staffId = await AddActiveStaffAsync(database, "concurrent-user");
        var authentication = new AuthenticationService(
            new StaffRepository(database.Factory, clock));
        var startGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        Task<Staff?>[] attempts = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(async () =>
            {
                await startGate.Task;
                return await authentication.AuthenticateAsync(
                    "concurrent-user", "wrong-synthetic-password");
            }))
            .ToArray();

        startGate.SetResult();
        await Task.WhenAll(attempts);

        Staff state = await GetStaffAsync(database, staffId);
        Assert.Equal(5, state.FailedLoginCount);
        Assert.NotNull(state.LockoutEndUtc);
        Assert.All(attempts, attempt => Assert.Null(attempt.Result));
    }

    [Fact]
    public async Task NonexistentInactiveAndUnsupportedAccounts_FailGenericallyWithoutArbitraryRecords()
    {
        await using var database = await TestDatabase.CreateAsync();
        int inactiveId = await AddActiveStaffAsync(database, "inactive-user");
        int unsupportedId = await AddActiveStaffAsync(
            database, "unsupported-user", role: "Unsupported");
        await using (var setup = await database.Factory.CreateDbContextAsync())
        {
            Staff inactive = await setup.StaffMembers.SingleAsync(item => item.Id == inactiveId);
            inactive.IsActive = false;
            await setup.SaveChangesAsync();
        }

        var viewModel = new LoginViewModel(
            new AuthenticationService(new StaffRepository(database.Factory)),
            new SessionService());
        foreach (string username in new[]
                 { "missing-user", "inactive-user", "unsupported-user" })
        {
            viewModel.Username = username;
            await viewModel.SignInCommand.ExecuteAsync("wrong-synthetic-password");
            Assert.Equal("Invalid username or password.", viewModel.Message);
            Assert.True(viewModel.IsMessageError);
        }

        await using var verifyContext = await database.Factory.CreateDbContextAsync();
        Assert.Equal(2, await verifyContext.StaffMembers.CountAsync());
        Assert.Equal(0, (await verifyContext.StaffMembers.SingleAsync(item => item.Id == inactiveId)).FailedLoginCount);
        Assert.Equal(0, (await verifyContext.StaffMembers.SingleAsync(item => item.Id == unsupportedId)).FailedLoginCount);
    }

    [Fact]
    public async Task HashUpgradeAndSuccessfulThrottleReset_WorkTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        const string oldPassword = "synthetic-old-throttle-password";
        string oldHash = CreatePbkdf2Hash(oldPassword, 150_000);
        string stamp = Guid.NewGuid().ToString("N");
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "legacy-throttle-user",
            PasswordHash = oldHash,
            SecurityStamp = stamp,
            Role = StaffRoles.Staff,
            FailedLoginCount = 3,
            IsActive = true
        });

        var authentication = new AuthenticationService(
            new StaffRepository(database.Factory));
        Staff? authenticated = await authentication.AuthenticateAsync(
            "legacy-throttle-user", oldPassword);

        Assert.NotNull(authenticated);
        Assert.False(PasswordHasher.NeedsRehash(authenticated.PasswordHash));
        Assert.Equal(stamp, authenticated.SecurityStamp);
        await using var verifyContext = await database.Factory.CreateDbContextAsync();
        Staff persisted = await verifyContext.StaffMembers.SingleAsync();
        Assert.Equal(0, persisted.FailedLoginCount);
        Assert.Null(persisted.LockoutEndUtc);
    }

    [Fact]
    public async Task Migration_AddsSafeDefaultsAndRollbackRemovesOnlyThrottleColumns()
    {
        await using var database = new TemporaryMigrationDatabase();
        await database.MigrateAsync(PreviousMigration);
        const string username = "migration-user";
        const string passwordHash = "synthetic-existing-password-hash";
        const string securityStamp = "synthetic-existing-security-stamp";
        await database.Context.Database.ExecuteSqlRawAsync(
            "INSERT INTO StaffMembers " +
            "(Username, NormalizedUsername, PasswordHash, SecurityStamp, Role, IsActive, CreatedAtUtc) " +
            "VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6})",
            username, username.ToUpperInvariant(), passwordHash, securityStamp,
            StaffRoles.Staff, true, DateTime.UtcNow);

        await database.MigrateAsync(ThrottlingMigration);
        Staff migrated = await database.Context.StaffMembers.SingleAsync();
        Assert.Equal(0, migrated.FailedLoginCount);
        Assert.Null(migrated.LockoutEndUtc);
        Assert.Equal(passwordHash, migrated.PasswordHash);
        Assert.Equal(StaffRoles.Staff, migrated.Role);
        Assert.Equal(securityStamp, migrated.SecurityStamp);

        await database.MigrateAsync(PreviousMigration);
        Assert.Equal(0, await database.Context.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('StaffMembers') " +
            "WHERE name IN ('FailedLoginCount', 'LockoutEndUtc')").SingleAsync());
        Assert.Equal(passwordHash, await database.Context.Database.SqlQueryRaw<string>(
            "SELECT PasswordHash AS Value FROM StaffMembers LIMIT 1").SingleAsync());

        await database.MigrateAsync(ThrottlingMigration);
        Staff restored = await database.Context.StaffMembers.SingleAsync();
        Assert.Equal(0, restored.FailedLoginCount);
        Assert.Null(restored.LockoutEndUtc);
        Assert.Equal(passwordHash, restored.PasswordHash);
        Assert.Equal(securityStamp, restored.SecurityStamp);
    }

    private static async Task<int> AddActiveStaffAsync(
        TestDatabase database,
        string username,
        string role = StaffRoles.Staff)
    {
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = username,
            PasswordHash = CreatePbkdf2Hash(Password, 100_000),
            Role = role,
            IsActive = true
        });

        await using var context = await database.Factory.CreateDbContextAsync();
        return await context.StaffMembers
            .Where(item => item.NormalizedUsername == username.ToUpperInvariant())
            .Select(item => item.Id)
            .SingleAsync();
    }

    private static async Task<Staff> GetStaffAsync(TestDatabase database, int staffId)
    {
        await using var context = await database.Factory.CreateDbContextAsync();
        return await context.StaffMembers.SingleAsync(item => item.Id == staffId);
    }

    private static string CreatePbkdf2Hash(string password, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] derived = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialTime) : TimeProvider
    {
        private DateTimeOffset _now = initialTime;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    private sealed class TemporaryMigrationDatabase : IAsyncDisposable
    {
        private readonly string _path = Path.Combine(
            Path.GetTempPath(), $"GoldiLoginThrottleMigration_{Guid.NewGuid():N}.db");

        public ClinicDbContext Context { get; }

        public TemporaryMigrationDatabase()
        {
            var options = new DbContextOptionsBuilder<ClinicDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = _path,
                    Pooling = false
                }.ToString())
                .Options;
            Context = new ClinicDbContext(options);
        }

        public Task MigrateAsync(string migrationId) =>
            Context.Database.MigrateAsync(migrationId);

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            SqliteConnection.ClearAllPools();
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" })
            {
                string file = _path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }
}
