using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class SuperAdminAuthorizationTests
{
    [Theory]
    [InlineData(StaffRoles.SuperAdmin, true)]
    [InlineData(StaffRoles.Admin, true)]
    [InlineData(StaffRoles.Staff, true)]
    [InlineData("unknown", false)]
    public void StaffRoles_RecognizesOnlyTheThreeSupportedRoles(
        string role,
        bool expected)
    {
        Assert.Equal(expected, StaffRoles.IsValid(role));
    }

    [Fact]
    public async Task AuthenticationService_RejectsAccountsWithUnknownRoles()
    {
        await using var database = await TestDatabase.CreateAsync();
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "unknown-role",
            PasswordHash = PasswordHasher.HashPassword("valid-test-password"),
            Role = "Unknown"
        });

        var authentication = new AuthenticationService(
            new StaffRepository(database.Factory));

        Assert.Null(await authentication.AuthenticateAsync(
            "unknown-role",
            "valid-test-password"));
    }

    [Fact]
    public async Task EnsureAuthenticatedAsync_RejectsUnknownPersistedRole()
    {
        await using var harness = await Harness.CreateAsync("Unknown");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => harness.Authorization.EnsureAuthenticatedAsync());
        Assert.False(harness.Session.IsAuthenticated);
    }

    [Theory]
    [InlineData(StaffRoles.SuperAdmin, true, true, true)]
    [InlineData(StaffRoles.Admin, true, false, true)]
    [InlineData(StaffRoles.Staff, false, false, false)]
    public void AuthorizationService_ExposesRolePermissions(
        string role,
        bool canManageStaff,
        bool canManageAdmins,
        bool canManageSystem)
    {
        var session = new SessionService();
        session.StartSession(new UserSession(1, "user", role, "stamp"));
        var authorization = new AuthorizationService(session);

        Assert.Equal(canManageStaff, authorization.CanManageStaffAccounts);
        Assert.Equal(canManageAdmins, authorization.CanManageAdminAccounts);
        Assert.Equal(canManageSystem, authorization.CanManageSystemSettings);
    }

    [Theory]
    [InlineData(StaffRoles.SuperAdmin, true, false)]
    [InlineData(StaffRoles.Admin, false, true)]
    [InlineData(StaffRoles.Staff, false, false)]
    public void UserSession_IdentifiesRoleAndAdministrativeCapabilities(
        string role,
        bool isSuperAdmin,
        bool isAdmin)
    {
        var session = new UserSession(1, "user", role, "stamp");

        Assert.Equal(isSuperAdmin, session.IsSuperAdmin);
        Assert.Equal(isAdmin, session.IsAdmin);
        Assert.Equal(isSuperAdmin || isAdmin, session.IsAdministrator);
    }

    [Theory]
    [InlineData(StaffRoles.Admin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.Admin, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Admin, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Staff, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.SuperAdmin, false)]
    public async Task CreateStaffAsync_EnforcesActorAndRequestedRole(
        string actorRole,
        string requestedRole,
        bool allowed)
    {
        await using var harness = await Harness.CreateAsync(actorRole);

        if (!allowed)
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                harness.Service.CreateStaffAsync(
                    "new-account",
                    "long-enough-password",
                    requestedRole));
            return;
        }

        await harness.Service.CreateStaffAsync(
            "new-account",
            "long-enough-password",
            requestedRole);

        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        Assert.Equal(
            requestedRole,
            await db.StaffMembers.Where(s => s.Username == "new-account")
                .Select(s => s.Role)
                .SingleAsync());
    }

    [Theory]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Admin, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.Admin, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Staff, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.SuperAdmin, false)]
    public async Task UpdateStaffAsync_EnforcesActorAndTargetRole(
        string actorRole,
        string targetRole,
        bool allowed)
    {
        await using var harness = await Harness.CreateAsync(actorRole, targetRole);

        if (!allowed)
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                harness.Service.UpdateStaffAsync(
                    harness.TargetId,
                    "target-renamed",
                    targetRole));
            return;
        }

        await harness.Service.UpdateStaffAsync(
            harness.TargetId,
            "target-renamed",
            targetRole);

        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        Assert.Equal(
            "target-renamed",
            (await db.StaffMembers.SingleAsync(s => s.Id == harness.TargetId)).Username);
    }

    [Theory]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Admin, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.Admin, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Staff, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.SuperAdmin, false)]
    public async Task SetStaffStatusAsync_EnforcesActorAndTargetRole(
        string actorRole,
        string targetRole,
        bool allowed)
    {
        await using var harness = await Harness.CreateAsync(actorRole, targetRole);

        if (!allowed)
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                harness.Service.SetStaffStatusAsync(harness.TargetId, false));
            return;
        }

        await harness.Service.SetStaffStatusAsync(harness.TargetId, false);

        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        Assert.False((await db.StaffMembers.SingleAsync(s => s.Id == harness.TargetId)).IsActive);
    }

    [Theory]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.Admin, true)]
    [InlineData(StaffRoles.SuperAdmin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.Staff, true)]
    [InlineData(StaffRoles.Admin, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Admin, StaffRoles.SuperAdmin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Staff, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.Admin, false)]
    [InlineData(StaffRoles.Staff, StaffRoles.SuperAdmin, false)]
    public async Task ResetStaffPasswordAsync_EnforcesActorAndTargetRole(
        string actorRole,
        string targetRole,
        bool allowed)
    {
        await using var harness = await Harness.CreateAsync(actorRole, targetRole);

        if (!allowed)
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                harness.Service.ResetStaffPasswordAsync(
                    harness.TargetId,
                    "replacement-password"));
            return;
        }

        await harness.Service.ResetStaffPasswordAsync(
            harness.TargetId,
            "replacement-password");

        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        var target = await db.StaffMembers.SingleAsync(s => s.Id == harness.TargetId);
        Assert.NotEqual("test-hash", target.PasswordHash);
    }

    [Fact]
    public async Task RepositoryDirectWrites_RejectsDemotionDeactivationAndResetOfSuperAdmin()
    {
        await using var harness = await Harness.CreateAsync(
            StaffRoles.SuperAdmin,
            StaffRoles.SuperAdmin);
        var repository = new StaffRepository(harness.Database.Factory);

        await AssertRejectedWritePreservesStateAsync<InvalidOperationException>(harness, () =>
            repository.UpdateWithAuditAsync(
                harness.TargetId,
                "protected-owner",
                StaffRoles.Staff,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
        await AssertRejectedWritePreservesStateAsync<InvalidOperationException>(harness, () =>
            repository.UpdateStatusWithAuditAsync(
                harness.TargetId,
                false,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
        await AssertRejectedWritePreservesStateAsync<InvalidOperationException>(harness, () =>
            repository.ResetPasswordWithAuditAsync(
                harness.TargetId,
                "new-hash",
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsAdminCreatingAdmin()
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Admin);
        var repository = new StaffRepository(harness.Database.Factory);
        var admin = new Staff
        {
            Username = "second-admin",
            PasswordHash = "test-hash",
            Role = StaffRoles.Admin
        };
        var audit = CreateAudit(harness);
        audit.Action = "Created";

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.AddWithAuditAsync(admin, audit, harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsAdminUpdatingAdmin()
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Admin, StaffRoles.Admin);
        var repository = new StaffRepository(harness.Database.Factory);

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.UpdateWithAuditAsync(
                harness.TargetId,
                "renamed-admin",
                StaffRoles.Admin,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsAdminChangingAdminStatus()
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Admin, StaffRoles.Admin);
        var repository = new StaffRepository(harness.Database.Factory);

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.UpdateStatusWithAuditAsync(
                harness.TargetId,
                false,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsAdminResettingAdminPassword()
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Admin, StaffRoles.Admin);
        var repository = new StaffRepository(harness.Database.Factory);

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.ResetPasswordWithAuditAsync(
                harness.TargetId,
                "replacement-hash",
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    private static AuditLog CreateAudit(Harness harness) => new()
    {
        StaffId = harness.ActorId,
        Username = "actor",
        Action = "Updated",
        EntityType = "Staff",
        OccurredAtUtc = DateTime.UtcNow
    };

    [Fact]
    public async Task SuperAdminRoleTransition_IsAuditedWithOldAndNewRoles()
    {
        await using var harness = await Harness.CreateAsync(
            StaffRoles.SuperAdmin,
            StaffRoles.Staff);

        await harness.Service.UpdateStaffAsync(
            harness.TargetId,
            "target",
            StaffRoles.Admin);

        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        var audit = await db.AuditLogs.SingleAsync(log =>
            log.EntityType == "Staff" && log.EntityId == harness.TargetId);

        Assert.Equal("Role Changed", audit.Action);
        Assert.Equal(harness.ActorId, audit.StaffId);
        Assert.Equal("actor", audit.Username);
        Assert.Contains("Staff", audit.Details);
        Assert.Contains("Admin", audit.Details);
        Assert.DoesNotContain("password", audit.Details!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsStaffActorCreatingAdmin()
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Staff);
        var repository = new StaffRepository(harness.Database.Factory);

        var staff = new Staff
        {
            Username = "escalated-admin",
            PasswordHash = "test-hash",
            Role = StaffRoles.Admin
        };
        var audit = CreateAudit(harness);
        audit.Action = "Created";
        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.AddWithAuditAsync(staff, audit, harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsAdminPromotingStaffToAdmin()
    {
        await using var harness = await Harness.CreateAsync(
            StaffRoles.Admin,
            StaffRoles.Staff);
        var repository = new StaffRepository(harness.Database.Factory);

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () =>
            repository.UpdateWithAuditAsync(
                harness.TargetId,
                "target",
                StaffRoles.Admin,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsInactiveActorSession()
    {
        await using var harness = await Harness.CreateAsync(
            StaffRoles.Admin,
            StaffRoles.Staff);
        var repository = new StaffRepository(harness.Database.Factory);

        await using (var db = await harness.Database.Factory.CreateDbContextAsync())
        {
            var actor = await db.StaffMembers.SingleAsync(
                staff => staff.Id == harness.ActorId);
            actor.IsActive = false;
            await db.SaveChangesAsync();
        }

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.UpdateStatusWithAuditAsync(
                harness.TargetId,
                false,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    [Fact]
    public async Task RepositoryDirectWrite_RejectsStaleActorSession()
    {
        await using var harness = await Harness.CreateAsync(
            StaffRoles.Admin,
            StaffRoles.Staff);
        var repository = new StaffRepository(harness.Database.Factory);

        await using (var db = await harness.Database.Factory.CreateDbContextAsync())
        {
            var actor = await db.StaffMembers.SingleAsync(
                staff => staff.Id == harness.ActorId);
            actor.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
        }

        await AssertRejectedWritePreservesStateAsync<UnauthorizedAccessException>(
            harness,
            () => repository.UpdateStatusWithAuditAsync(
                harness.TargetId,
                false,
                CreateAudit(harness),
                harness.Session.CurrentUser!));
    }

    private static async Task AssertRejectedWritePreservesStateAsync<TException>(
        Harness harness,
        Func<Task> rejectedWrite)
        where TException : Exception
    {
        var before = await CapturePersistenceStateAsync(harness);
        await Assert.ThrowsAsync<TException>(rejectedWrite);
        var after = await CapturePersistenceStateAsync(harness);

        Assert.Equal(before.Staff, after.Staff);
        Assert.Equal(before.AuditLogs, after.AuditLogs);
    }

    private static async Task<PersistenceSnapshot> CapturePersistenceStateAsync(Harness harness)
    {
        await using var db = await harness.Database.Factory.CreateDbContextAsync();
        var staff = (await db.StaffMembers.AsNoTracking().OrderBy(item => item.Id).ToListAsync())
            .Select(item => new StaffSnapshot(
                item.Id,
                item.Username,
                item.NormalizedUsername,
                item.PasswordHash,
                item.Role,
                item.IsActive,
                item.SecurityStamp,
                item.CreatedAtUtc))
            .ToArray();
        var auditLogs = (await db.AuditLogs.AsNoTracking().OrderBy(item => item.Id).ToListAsync())
            .Select(item => new AuditSnapshot(
                item.Id,
                item.StaffId,
                item.Username,
                item.Action,
                item.EntityType,
                item.EntityId,
                item.Details,
                item.Reason,
                item.OccurredAtUtc))
            .ToArray();
        return new PersistenceSnapshot(staff, auditLogs);
    }

    private sealed record PersistenceSnapshot(
        StaffSnapshot[] Staff,
        AuditSnapshot[] AuditLogs);

    private sealed record StaffSnapshot(
        int Id,
        string Username,
        string NormalizedUsername,
        string PasswordHash,
        string Role,
        bool IsActive,
        string SecurityStamp,
        DateTime CreatedAtUtc);

    private sealed record AuditSnapshot(
        int Id,
        int? StaffId,
        string Username,
        string Action,
        string EntityType,
        int? EntityId,
        string? Details,
        string? Reason,
        DateTime OccurredAtUtc);

    [Theory]
    [InlineData("role")]
    [InlineData("stamp")]
    public async Task EnsureAuthenticatedAsync_InvalidatesSessionAfterIdentityChange(
        string changedValue)
    {
        await using var harness = await Harness.CreateAsync(StaffRoles.Admin);

        await using (var db = await harness.Database.Factory.CreateDbContextAsync())
        {
            var actor = await db.StaffMembers.SingleAsync(s => s.Id == harness.ActorId);
            if (changedValue == "role")
            {
                actor.Role = StaffRoles.SuperAdmin;
            }
            else
            {
                actor.SecurityStamp = Guid.NewGuid().ToString("N");
            }
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => harness.Authorization.EnsureAuthenticatedAsync());
        Assert.False(harness.Session.IsAuthenticated);
    }

    private sealed class Harness : IAsyncDisposable
    {
        public TestDatabase Database { get; }
        public SessionService Session { get; }
        public AuthorizationService Authorization { get; }
        public StaffManagementService Service { get; }
        public int ActorId { get; }
        public int TargetId { get; }

        private Harness(
            TestDatabase database,
            SessionService session,
            AuthorizationService authorization,
            StaffManagementService service,
            int actorId,
            int targetId)
        {
            Database = database;
            Session = session;
            Authorization = authorization;
            Service = service;
            ActorId = actorId;
            TargetId = targetId;
        }

        public static async Task<Harness> CreateAsync(
            string actorRole,
            string? targetRole = null)
        {
            var database = await TestDatabase.CreateAsync();
            int actorId;
            int targetId = 0;
            string stamp = Guid.NewGuid().ToString("N");

            await using (var db = await database.Factory.CreateDbContextAsync())
            {
                var actor = new Staff
                {
                    Username = "actor",
                    NormalizedUsername = "ACTOR",
                    PasswordHash = "test-hash",
                    SecurityStamp = stamp,
                    Role = actorRole,
                    IsActive = true
                };
                db.StaffMembers.Add(actor);

                if (targetRole is not null &&
                    !(actorRole == StaffRoles.SuperAdmin &&
                      targetRole == StaffRoles.SuperAdmin))
                {
                    db.StaffMembers.Add(new Staff
                    {
                        Username = "target",
                        NormalizedUsername = "TARGET",
                        PasswordHash = "test-hash",
                        Role = targetRole,
                        IsActive = true
                    });
                }

                await db.SaveChangesAsync();
                actorId = actor.Id;
                if (targetRole is not null)
                {
                    targetId = actorRole == StaffRoles.SuperAdmin &&
                        targetRole == StaffRoles.SuperAdmin
                        ? actor.Id
                        : await db.StaffMembers
                            .Where(s => s.Username == "target")
                            .Select(s => s.Id)
                            .SingleAsync();
                }
            }

            var session = new SessionService();
            session.StartSession(new UserSession(actorId, "actor", actorRole, stamp));
            var repository = new StaffRepository(database.Factory);
            var authorization = new AuthorizationService(session, repository);
            var audit = new AuditLogService(
                new AuditLogRepository(database.Factory),
                session,
                authorization,
                new RegionalSettingsService(new SystemSettingRepository(database.Factory)));
            var service = new StaffManagementService(
                repository,
                authorization,
                audit,
                session);

            return new Harness(
                database,
                session,
                authorization,
                service,
                actorId,
                targetId);
        }

        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }
}
