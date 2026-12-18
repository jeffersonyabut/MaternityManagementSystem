using MaternityManagementSystem.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

if (args.Length < 2)
{
    return 2;
}

var coordinator = new DatabaseMaintenanceCoordinator(args[1]);
switch (args[0])
{
    case "operation":
        try
        {
            using (coordinator.EnterOperation("cross-process test operation"))
            {
                Console.WriteLine("READY");
                await Console.In.ReadLineAsync();
            }

            Console.WriteLine("RELEASED");
            return 0;
        }
        catch (DatabaseRecoveryRequiredException)
        {
            Console.WriteLine("BLOCKED");
            return 3;
        }
        catch (DatabaseMaintenanceInProgressException)
        {
            Console.WriteLine("BLOCKED");
            return 3;
        }

    case "maintenance":
        try
        {
            await using (var lease = await coordinator.AcquireMaintenanceAsync(
                             TimeSpan.FromSeconds(15)))
            {
                Console.WriteLine("ACQUIRED");
                await Console.In.ReadLineAsync();
            }

            Console.WriteLine("RELEASED");
            return 0;
        }
        catch (DatabaseMaintenanceInProgressException)
        {
            Console.WriteLine("REJECTED");
            return 4;
        }
        catch (DatabaseRecoveryRequiredException)
        {
            Console.WriteLine("REJECTED");
            return 4;
        }

    case "maintenance-request":
        try
        {
            Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> pending =
                coordinator.AcquireMaintenanceAsync(TimeSpan.FromSeconds(15));
            Console.WriteLine("REQUESTED");
            await Console.In.ReadLineAsync();

            if (!pending.IsCompleted)
            {
                Console.WriteLine("PENDING");
            }
            else
            {
                Console.WriteLine("ACQUIRED_EARLY");
            }

            await using (var lease = await pending)
            {
                Console.WriteLine("ACQUIRED");
                await Console.In.ReadLineAsync();
            }

            Console.WriteLine("RELEASED");
            return 0;
        }
        catch (DatabaseMaintenanceInProgressException)
        {
            Console.WriteLine("REJECTED");
            return 4;
        }

    case "maintenance-timeout":
        try
        {
            await using var lease = await coordinator.AcquireMaintenanceAsync(
                TimeSpan.FromMilliseconds(500));
            Console.WriteLine("ACQUIRED");
            return 0;
        }
        catch (TimeoutException)
        {
            using var operation = coordinator.EnterOperation("after timeout");
            Console.WriteLine("TIMEOUT_ADMISSION_OPEN");
            return 0;
        }

    case "startup-check":
        try
        {
            coordinator.EnsureStartupAllowed();
            Console.WriteLine("STARTUP_ALLOWED");
            return 0;
        }
        catch (DatabaseRecoveryRequiredException)
        {
            Console.WriteLine("RECOVERY_REQUIRED");
            return 5;
        }

    case "restore-crash-after-activation":
    case "restore-crash-at-fault":
    {
        bool legacyActivationGate = args[0] == "restore-crash-after-activation";
        string targetPath = args[2];
        string backupPath = args[3];
        DatabaseRestoreFaultPoint blockingPoint = legacyActivationGate
            ? DatabaseRestoreFaultPoint.AfterActivation
            : Enum.Parse<DatabaseRestoreFaultPoint>(args[4], ignoreCase: false);
        DatabaseRestoreFaultPoint? throwingPoint = !legacyActivationGate && args.Length > 5
            ? Enum.Parse<DatabaseRestoreFaultPoint>(args[5], ignoreCase: false)
            : null;
        var factory = new ProcessClinicDbContextFactory(targetPath, coordinator);
        int staffId;
        string username;
        string stamp;
        await using (var context = await factory.CreateDbContextAsync())
        {
            Staff staff = await context.StaffMembers.SingleAsync(
                item => item.Role == StaffRoles.Admin && item.IsActive);
            staffId = staff.Id;
            username = staff.Username;
            stamp = staff.SecurityStamp;
        }

        var session = new SessionService();
        session.StartSession(new UserSession(staffId, username, StaffRoles.Admin, stamp));
        var authorization = new AuthorizationService(session, new StaffRepository(factory));
        var validation = new DatabaseBackupValidationService(authorization, factory, coordinator);
        var restore = new DatabaseRestoreService(
            authorization,
            validation,
            factory,
            coordinator,
            async (point, _) =>
            {
                if (point == throwingPoint)
                {
                    throw new IOException($"Injected child-process failure at {point}.");
                }

                if (point == blockingPoint)
                {
                    Console.WriteLine(legacyActivationGate ? "ACTIVATED" : $"FAULT:{point}");
                    await Console.In.ReadLineAsync();
                }
            });

        _ = await restore.RestoreAtExplicitPathAsync(
            targetPath,
            backupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });
        Console.WriteLine("RESTORE_RETURNED");
        return 0;
    }
    default:
        return 2;
}

internal sealed class ProcessClinicDbContextFactory : IDbContextFactory<ClinicDbContext>
{
    private readonly DbContextOptions<ClinicDbContext> _options;
    private readonly DatabaseMaintenanceCoordinator _coordinator;

    public ProcessClinicDbContextFactory(
        string path,
        DatabaseMaintenanceCoordinator coordinator)
    {
        _coordinator = coordinator;
        _options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false
            }.ToString())
            .Options;
    }

    public ClinicDbContext CreateDbContext() => new(_options, _coordinator);

    public Task<ClinicDbContext> CreateDbContextAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(CreateDbContext());
    }
}
