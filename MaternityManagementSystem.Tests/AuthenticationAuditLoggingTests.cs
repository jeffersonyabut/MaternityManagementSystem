using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class AuthenticationAuditLoggingTests
{
    private const string Password = "synthetic-auth-audit-password";

    [Fact]
    public async Task SuccessfulLogin_WritesFixedUtcEventForAuthenticatedAccount()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, string passwordHash, string stamp) =
            await AddAccountAsync(database, "audited-login");
        DateTime before = DateTime.UtcNow;

        Staff? authenticated = await CreateAuthentication(database)
            .AuthenticateAsync(username, Password);

        DateTime after = DateTime.UtcNow;
        Assert.NotNull(authenticated);
        AuditLog log = await GetSingleAuditAsync(database);
        Assert.Equal(staffId, log.StaffId);
        Assert.Equal(staffId, log.EntityId);
        Assert.Equal(username, log.Username);
        Assert.Equal(AuditEventIdentifiers.LoginSucceeded, log.Action);
        Assert.Equal(AuditEventIdentifiers.AuthenticationEntity, log.EntityType);
        Assert.Equal(AuditEventIdentifiers.LoginSucceededDetails, log.Details);
        Assert.InRange(log.OccurredAtUtc, before, after);

        string serialized = JsonSerializer.Serialize(log);
        Assert.DoesNotContain(Password, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain(passwordHash, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain(stamp, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("patient", serialized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedAttemptsForKnownAccount_AreRecordedWithoutSecrets()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, string passwordHash, string stamp) =
            await AddAccountAsync(database, "audited-failure");

        Assert.Null(await CreateAuthentication(database)
            .AuthenticateAsync(username, "synthetic-wrong-password"));

        await using var verify = await database.Factory.CreateDbContextAsync();
        AuditLog log = await verify.AuditLogs.SingleAsync();
        Staff state = await verify.StaffMembers.SingleAsync(item => item.Id == staffId);
        Assert.Equal(1, state.FailedLoginCount);
        Assert.Equal(staffId, log.StaffId);
        Assert.Equal(username, log.Username);
        Assert.Equal(AuditEventIdentifiers.LoginFailed, log.Action);
        Assert.Equal(AuditEventIdentifiers.LoginFailedDetails, log.Details);

        string serialized = JsonSerializer.Serialize(log);
        Assert.DoesNotContain(Password, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-wrong-password", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain(passwordHash, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain(stamp, serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("patient", serialized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NonexistentUsername_DoesNotCreateAuthenticationAuditEntry()
    {
        await using var database = await TestDatabase.CreateAsync();

        Assert.Null(await CreateAuthentication(database)
            .AuthenticateAsync("unknown-synthetic-account", "synthetic-password"));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task FifthFailure_RecordsOneLockoutAndActiveAttemptsDoNotDuplicateIt()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, _) = await AddAccountAsync(database, "audited-lockout");
        var authentication = CreateAuthentication(database);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            Assert.Null(await authentication.AuthenticateAsync(username, "synthetic-wrong-password"));
        }

        Assert.Null(await authentication.AuthenticateAsync(username, "another-synthetic-password"));

        await using var verify = await database.Factory.CreateDbContextAsync();
        List<AuditLog> events = await verify.AuditLogs
            .Where(item => item.StaffId == staffId)
            .ToListAsync();
        Assert.Equal(5, events.Count(item => item.Action == AuditEventIdentifiers.LoginFailed));
        Assert.Single(events, item => item.Action == AuditEventIdentifiers.AccountLocked);
        Assert.Equal(6, events.Count);
    }

    [Fact]
    public async Task SuccessfulLogin_ResetsThrottleAndWritesOnlyOneSuccessEvent()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, _) = await AddAccountAsync(database, "audited-reset");
        var authentication = CreateAuthentication(database);
        await authentication.AuthenticateAsync(username, "synthetic-wrong-password");
        await authentication.AuthenticateAsync(username, "synthetic-wrong-password");

        Assert.NotNull(await authentication.AuthenticateAsync(username, Password));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Staff staff = await verify.StaffMembers.SingleAsync(item => item.Id == staffId);
        Assert.Equal(0, staff.FailedLoginCount);
        Assert.Null(staff.LockoutEndUtc);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(item =>
            item.StaffId == staffId && item.Action == AuditEventIdentifiers.LoginSucceeded));
    }

    [Fact]
    public async Task Logout_WritesFixedEventForCurrentGoldiAccount()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, string stamp) = await AddAccountAsync(database, "logout-user");
        var session = new SessionService();
        session.StartSession(new UserSession(staffId, username, StaffRoles.Staff, stamp));
        var authorization = new AuthorizationService(session, new StaffRepository(database.Factory));
        var audit = new AuditLogService(
            new AuditLogRepository(database.Factory),
            session,
            authorization,
            new RegionalSettingsService(new SystemSettingRepository(database.Factory)));

        await audit.LogAsync(AuthenticatedAuditEvent.Logout);

        AuditLog log = await GetSingleAuditAsync(database);
        Assert.Equal(staffId, log.StaffId);
        Assert.Equal(username, log.Username);
        Assert.Equal(AuditEventIdentifiers.Logout, log.Action);
        Assert.Equal(AuditEventIdentifiers.AuthenticationEntity, log.EntityType);
        Assert.Equal(AuditEventIdentifiers.LogoutDetails, log.Details);
    }

    [Fact]
    public async Task LogoutAuditWriter_RejectsUnauthenticatedAndUnsupportedEvents()
    {
        await using var database = await TestDatabase.CreateAsync();
        var session = new SessionService();
        var authorization = new AuthorizationService(session, new StaffRepository(database.Factory));
        var audit = new AuditLogService(
            new AuditLogRepository(database.Factory),
            session,
            authorization,
            new RegionalSettingsService(new SystemSettingRepository(database.Factory)));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => audit.LogAsync(AuthenticatedAuditEvent.Logout));
        await using var verify = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await verify.AuditLogs.ToListAsync());

        (int staffId, string username, _, string stamp) =
            await AddAccountAsync(database, "invalid-audit-event-user");
        session.StartSession(new UserSession(staffId, username, StaffRoles.Staff, stamp));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => audit.LogAsync((AuthenticatedAuditEvent)int.MaxValue));
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task AuditQueries_RejectUnauthenticatedAndStaffCallers()
    {
        await using var database = await TestDatabase.CreateAsync();
        var session = new SessionService();
        var authorization = new AuthorizationService(session, new StaffRepository(database.Factory));
        var audit = new AuditLogService(
            new AuditLogRepository(database.Factory),
            session,
            authorization,
            new RegionalSettingsService(new SystemSettingRepository(database.Factory)));
        var query = new AuditLogQuery { Page = 1, PageSize = 10 };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => audit.GetPageAsync(query));

        (int staffId, string username, _, string stamp) = await AddAccountAsync(database, "audit-staff");
        session.StartSession(new UserSession(staffId, username, StaffRoles.Staff, stamp));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => audit.GetPageAsync(query));
    }

    [Theory]
    [InlineData(StaffRoles.Admin)]
    [InlineData(StaffRoles.SuperAdmin)]
    public async Task AuditQueries_AllowAdministratorRoles(string role)
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, string stamp) =
            await AddAccountAsync(database, $"audit-{role}", role);
        await using (var setup = await database.Factory.CreateDbContextAsync())
        {
            setup.AuditLogs.Add(new AuditLog
            {
                StaffId = staffId,
                Username = username,
                Action = "Synthetic event",
                EntityType = "Synthetic",
                Details = "Temporary test row.",
                OccurredAtUtc = DateTime.UtcNow
            });
            await setup.SaveChangesAsync();
        }

        var session = new SessionService();
        session.StartSession(new UserSession(staffId, username, role, stamp));
        AuditLogService audit = CreateAuditService(database, session);

        AuditLogPage page = await audit.GetPageAsync(
            new AuditLogQuery { Page = 1, PageSize = 10 });

        Assert.Single(page.Items);
        Assert.Equal("Synthetic event", page.Items[0].Action);
    }

    [Fact]
    public async Task LogoutAuditWriter_RejectsEndedSession()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, string stamp) =
            await AddAccountAsync(database, "ended-session-user");
        var session = new SessionService();
        session.StartSession(new UserSession(staffId, username, StaffRoles.Staff, stamp));
        AuditLogService audit = CreateAuditService(database, session);
        session.EndSession();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => audit.LogAsync(AuthenticatedAuditEvent.Logout));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    [Theory]
    [InlineData("SecurityStamp")]
    [InlineData("Inactive")]
    public async Task LogoutAuditWriter_RejectsInvalidatedAccount(string invalidation)
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, string stamp) =
            await AddAccountAsync(database, $"invalidated-{invalidation}");
        var session = new SessionService();
        session.StartSession(new UserSession(staffId, username, StaffRoles.Staff, stamp));
        AuditLogService audit = CreateAuditService(database, session);

        await using (var update = await database.Factory.CreateDbContextAsync())
        {
            Staff account = await update.StaffMembers.SingleAsync(item => item.Id == staffId);
            if (invalidation == "SecurityStamp")
            {
                account.SecurityStamp = Guid.NewGuid().ToString("N");
            }
            else
            {
                account.IsActive = false;
            }
            await update.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => audit.LogAsync(AuthenticatedAuditEvent.Logout));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await verify.AuditLogs.ToListAsync());
        Assert.Null(session.CurrentUser);
    }

    [Fact]
    public async Task AuditInsertionFailure_RollsBackThrottleAndPreventsAuthentication()
    {
        await using var database = await TestDatabase.CreateAsync();
        (int staffId, string username, _, _) = await AddAccountAsync(database, "audit-failure-user");
        await using (var setup = await database.Factory.CreateDbContextAsync())
        {
            await setup.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER RejectAuthenticationAudit
                BEFORE INSERT ON AuditLogs
                WHEN NEW.EntityType = 'Authentication'
                BEGIN
                    SELECT RAISE(ABORT, 'synthetic audit failure');
                END;
                """);
        }

        await Assert.ThrowsAsync<DbUpdateException>(() => CreateAuthentication(database)
            .AuthenticateAsync(username, "synthetic-wrong-password"));
        await Assert.ThrowsAsync<DbUpdateException>(() => CreateAuthentication(database)
            .AuthenticateAsync(username, Password));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Staff state = await verify.StaffMembers.SingleAsync(item => item.Id == staffId);
        Assert.Equal(0, state.FailedLoginCount);
        Assert.Null(state.LockoutEndUtc);
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    private static AuthenticationService CreateAuthentication(TestDatabase database) =>
        new(new StaffRepository(database.Factory));

    private static async Task<(int Id, string Username, string PasswordHash, string SecurityStamp)> AddAccountAsync(
        TestDatabase database,
        string username,
        string role = StaffRoles.Staff)
    {
        string passwordHash = PasswordHasher.HashPassword(Password);
        string stamp = Guid.NewGuid().ToString("N");
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = username,
            PasswordHash = passwordHash,
            SecurityStamp = stamp,
            Role = role,
            IsActive = true
        });

        await using var verify = await database.Factory.CreateDbContextAsync();
        int id = await verify.StaffMembers
            .Where(item => item.NormalizedUsername == username.ToUpperInvariant())
            .Select(item => item.Id)
            .SingleAsync();
        return (id, username, passwordHash, stamp);
    }

    private static async Task<AuditLog> GetSingleAuditAsync(TestDatabase database)
    {
        await using var verify = await database.Factory.CreateDbContextAsync();
        return await verify.AuditLogs.SingleAsync();
    }

    private static AuditLogService CreateAuditService(
        TestDatabase database,
        SessionService session)
    {
        var authorization = new AuthorizationService(
            session,
            new StaffRepository(database.Factory));
        return new AuditLogService(
            new AuditLogRepository(database.Factory),
            session,
            authorization,
            new RegionalSettingsService(
                new SystemSettingRepository(database.Factory)));
    }
}
