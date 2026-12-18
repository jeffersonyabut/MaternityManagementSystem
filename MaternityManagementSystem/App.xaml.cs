
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Views;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Themes;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;

namespace MaternityManagementSystem;

public partial class App : Application
{
    private static readonly TimeSpan WorkerShutdownTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DatabaseDrainShutdownTimeout = TimeSpan.FromSeconds(30);
    private CancellationTokenSource? _reminderWorkerCancellation;
    private Task? _reminderWorkerTask;
    private SingleInstanceGuard? _singleInstanceGuard;
    private bool _databaseRuntimeInitialized;
    private AppointmentMissedDetectionService? _missedAppointmentDetectionService;
    private readonly DateTime _applicationStartedAtUtc = DateTime.UtcNow;
    private int _esp32SerialServiceDisposed;
    private const string NormalizedUsernameColumnMigration =
        "20261125035926_AddNormalizedUsernameColumn";

    private const string EnforceNormalizedUsernameMigration =
        "20261125041051_EnforceNormalizedUsername";

    public SessionService SessionService { get; } = new();

    public ThemeService ThemeService { get; private set; } = null!;

    public IEsp32SerialService Esp32SerialService { get; } =
        new Esp32SerialService();

    public RegionalSettingsService RegionalSettings { get; } =
        new(new SystemSettingRepository());

    public AppointmentSmsReminderService ReminderService { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        try
        {
            DatabaseDeploymentConfiguration deploymentConfiguration =
                DatabaseDeploymentConfiguration.Current;
            _databaseRuntimeInitialized = true;

            _singleInstanceGuard = new SingleInstanceGuard(
                SingleInstanceGuard.MutexName);
            if (!_singleInstanceGuard.IsFirstInstance)
            {
                MessageBox.Show(
                    "Goldi is already running. Please use the existing application window.",
                    "Goldi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown();
                return;
            }

            base.OnStartup(e);

            var startupAuthorization = new AuthorizationService(
                SessionService,
                new StaffRepository());
            var startupValidation = new DatabaseBackupValidationService(
                startupAuthorization);
            var startupRestore = new DatabaseRestoreService(
                startupAuthorization,
                startupValidation);
            DatabaseRestoreRecoveryResult recoveryResult = await startupRestore
                .RecoverAtStartupAsync(deploymentConfiguration.DatabasePath);
            if (!recoveryResult.DatabaseAccessAllowed)
            {
                throw new InvalidOperationException(recoveryResult.Message);
            }

            DatabaseMaintenanceCoordinator.Shared.EnsureStartupAllowed();

            ThemeService = new ThemeService(
                new ThemePreferenceStore(),
                new WindowsSystemThemeMonitor(Dispatcher),
                new WpfThemeResourceApplier(Resources));

            await InitializeDatabaseAsync();

            // Initialize missing system settings.
            var settingsInitializer = new SystemSettingInitializer();
            await settingsInitializer.InitializeAsync();

            await RegionalSettings.RefreshAsync();

            var reminderContextFactory = new ClinicDbContextFactory();
            ReminderService = new AppointmentSmsReminderService(
                new AppointmentSmsReminderRepository(reminderContextFactory),
                new SystemSettingRepository(reminderContextFactory),
                RegionalSettings,
                _applicationStartedAtUtc);

            _missedAppointmentDetectionService =
                new AppointmentMissedDetectionService(
                    new AppointmentRepository(new ClinicDbContextFactory()),
                    RegionalSettings);

            // Run a single catch-up reconciliation at startup. This schedules
            // and suppresses local records only; it does not contact UniSMS.
            Task reminderReconciliation = ReconcileRemindersSafelyAsync();
            await reminderReconciliation;

            // Fresh and legacy databases are distinguished by the persisted
            // setup state created by the Super Admin safeguards migration.
            var repository = new StaffRepository();
            string setupState = await repository.GetApplicationSetupStateAsync();

            if (setupState == ApplicationSetupStatuses.FreshSetupPending)
            {
                var setupService = new FirstAdminSetupService(repository);
                FirstAdminSetupResult reservationResult =
                    await setupService.AcquireReservationAsync();

                switch (reservationResult.Status)
                {
                    case FirstAdminSetupStatus.ReservationAcquired:
                    case FirstAdminSetupStatus.ReservationAcquiredAfterExpiration:
                    {
                        bool? setupCompleted = null;
                        try
                        {
                            var setupWindow = new AdminSetupWindow(
                                setupService,
                                reservationResult.Reservation!,
                                await new SystemSettingRepository()
                                    .GetClinicProfileAsync());
                            setupCompleted = setupWindow.ShowDialog();
                            setupCompleted = setupCompleted == true ||
                                setupWindow.SetupCompleted;
                        }
                        finally
                        {
                            await setupService.ReleaseReservationAsync(
                                reservationResult.Reservation);
                        }

                        if (setupCompleted != true)
                        {
                            Shutdown();
                            return;
                        }

                        break;
                    }
                    case FirstAdminSetupStatus.SetupAlreadyCompleted:
                        // A different process completed setup after the initial
                        // HasAnyStaffAsync check; continue to the normal Login.
                        break;
                    case FirstAdminSetupStatus.ReservationAlreadyOwnedByAnotherProcess:
                        MessageBox.Show(
                            "First-run setup is already open in another Goldi process. " +
                            "Close this instance and sign in after setup finishes.",
                            "Goldi | Setup In Progress",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        Shutdown();
                        return;
                    case FirstAdminSetupStatus.PersistenceFailure:
                        throw reservationResult.Error ??
                            new InvalidOperationException(
                                "Could not reserve Super Admin setup.");
                    default:
                        throw new InvalidOperationException(
                            $"Unexpected first-run setup result: " +
                            $"{reservationResult.Status}.");
                }
            }
            else if (setupState == ApplicationSetupStatuses.LegacyEnrollmentPending)
            {
                var enrollmentWindow = new LegacySuperAdminEnrollmentWindow(
                    new LegacySuperAdminEnrollmentService(repository));
                bool? enrollmentCompleted = enrollmentWindow.ShowDialog();
                if (enrollmentCompleted != true || !enrollmentWindow.EnrollmentCompleted)
                {
                    Shutdown();
                    return;
                }
            }
            else if (setupState is not (
                         ApplicationSetupStatuses.FreshSetupCompleted or
                         ApplicationSetupStatuses.LegacyEnrollmentPending or
                         ApplicationSetupStatuses.LegacyEnrollmentCompleted))
            {
                throw new InvalidOperationException(
                    $"The database has an unsupported setup state '{setupState}'.");
            }

            // Launch the main application.
            var mainWindow = new MainWindow();

            MainWindow = mainWindow;
            mainWindow.Show();

            StartReminderWorker(reminderReconciliation);
        }
        catch (DatabaseDeploymentConfigurationException ex)
        {
            MessageBox.Show(
                ex.Message,
                "Goldi | Deployment Configuration Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown();
        }
        catch (Exception ex)
        {
            SafeUserFacingErrors.TraceFailure("application startup", ex);
            MessageBox.Show(
                "Goldi could not start because the database could not be initialized. Contact support.",
                "Goldi | Database Initialization Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown();
        }
    }

    private async Task ReconcileRemindersSafelyAsync()
    {
        try
        {
            await new AppointmentSmsReminderRepository(
                    new ClinicDbContextFactory())
                .RecoverInterruptedSendingAsUnknownAsync();
            if (_missedAppointmentDetectionService is not null)
            {
                await _missedAppointmentDetectionService
                    .DetectMissedAppointmentsAsync();
            }
        }
        catch (Exception)
        {
            System.Diagnostics.Debug.WriteLine(
                "Missed appointment detection will be retried during the next worker cycle.");
        }

        try
        {
            await ReminderService.ReconcileAllAsync();
        }
        catch (Exception)
        {
            System.Diagnostics.Debug.WriteLine(
                "Appointment reminder reconciliation will be retried at the next application startup.");
        }
    }

    private void StartReminderWorker(Task reminderReconciliation)
    {
        var contextFactory = new ClinicDbContextFactory();
        var reminderRepository = new AppointmentSmsReminderRepository(contextFactory);
        var settingsRepository = new SystemSettingRepository(contextFactory);
        var schedulingService = new AppointmentSmsReminderService(
            reminderRepository,
            settingsRepository,
            RegionalSettings,
            _applicationStartedAtUtc);
        var authorizationService = new AuthorizationService(
            SessionService,
            new StaffRepository());
        var credentialService = new UniSmsCredentialService(authorizationService);
        var dispatchService = new AppointmentSmsReminderDispatchService(
            schedulingService,
            reminderRepository,
            settingsRepository,
            new UniSmsClient(credentialService));

        _reminderWorkerCancellation = new CancellationTokenSource();
        var worker = new AppointmentSmsReminderWorker(cancellationToken =>
            AppointmentSmsReminderWorker.RunMissedAppointmentCycleAsync(
                _missedAppointmentDetectionService,
                schedulingService,
                dispatchService,
                cancellationToken: cancellationToken));
        _reminderWorkerTask = Task.Run(() => worker.RunAfterReconciliationAsync(
            reminderReconciliation,
            _reminderWorkerCancellation.Token));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeEsp32SerialService();

        if (!_databaseRuntimeInitialized)
        {
            _singleInstanceGuard?.Dispose();
            _singleInstanceGuard = null;
            base.OnExit(e);
            return;
        }

        if (_singleInstanceGuard is { IsFirstInstance: false })
        {
            _singleInstanceGuard.Dispose();
            _singleInstanceGuard = null;
            base.OnExit(e);
            return;
        }

        DatabaseMaintenanceCoordinator coordinator =
            DatabaseMaintenanceCoordinator.Shared;
        coordinator.BeginShutdown();
        ThemeService?.Dispose();

        bool workerStopped = true;
        if (_reminderWorkerCancellation is not null && _reminderWorkerTask is not null)
        {
            workerStopped = AppointmentSmsReminderWorker.Stop(
                _reminderWorkerCancellation,
                _reminderWorkerTask,
                WorkerShutdownTimeout);
        }

        if (workerStopped)
        {
            _reminderWorkerCancellation?.Dispose();
        }

        bool maintenanceReleased = coordinator.WaitForMaintenanceToRelease(
            DatabaseDrainShutdownTimeout);
        bool databaseOperationsDrained = maintenanceReleased &&
            coordinator.WaitForOperationsToDrain(DatabaseDrainShutdownTimeout);
        if (databaseOperationsDrained)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
        else
        {
            System.Diagnostics.Debug.WriteLine(
                "Goldi shutdown timed out while maintenance or database operations were still active. No database maintenance or replacement may proceed until all leases and connections are confirmed closed.");
        }

        try
        {
            _singleInstanceGuard?.Dispose();
        }
        finally
        {
            _singleInstanceGuard = null;
        }

        base.OnExit(e);
    }

    private void DisposeEsp32SerialService()
    {
        if (Interlocked.Exchange(ref _esp32SerialServiceDisposed, 1) != 0)
        {
            return;
        }

        try
        {
            Esp32SerialService.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.WriteLine(
                $"ESP32 serial service shutdown failed; exceptionType={exception.GetType().FullName}");
        }
    }

    private static async Task InitializeDatabaseAsync()
    {
        await using var db = new ClinicDbContext();

        await ValidatePersistedStaffRolesAsync(db);

        var appliedMigrations =
            (await db.Database.GetAppliedMigrationsAsync()).ToHashSet();

        // If the final migration has already been applied,
        // the normalization process is complete.
        if (!appliedMigrations.Contains(EnforceNormalizedUsernameMigration))
        {
            // Apply Stage 1 only if it has not already been applied.
            if (!appliedMigrations.Contains(NormalizedUsernameColumnMigration))
            {
                await db.Database.MigrateAsync(
                    NormalizedUsernameColumnMigration);
            }

            // Backfill existing usernames before enforcing NOT NULL
            // and the unique normalized username index.
            var normalizationService =
                new UsernameNormalizationMigrationService();

            await normalizationService.BackfillAsync(db);

            // Apply Stage 2 and any remaining pending migrations.
            await db.Database.MigrateAsync();
        }
        else
        {
            // Normalization is already complete.
            // Apply any other migrations that may have been added later.
            await db.Database.MigrateAsync();
        }

        await StaffDatabaseSafeguards.EnsureAsync(db);
    }

    private static async Task ValidatePersistedStaffRolesAsync(
        ClinicDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();

        await using (var tableCommand = connection.CreateCommand())
        {
            tableCommand.CommandText =
                "SELECT 1 FROM sqlite_master " +
                "WHERE type = 'table' AND name = 'StaffMembers' LIMIT 1;";

            if (await tableCommand.ExecuteScalarAsync() is null)
            {
                return;
            }
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Role FROM StaffMembers ORDER BY Id;";

        await using var reader = await command.ExecuteReaderAsync();
        var invalidRoles = new List<string>();
        var superAdminIds = new List<int>();
        while (await reader.ReadAsync())
        {
            int staffId = reader.GetInt32(0);
            string role = reader.GetString(1);
            bool isCanonicalRole =
                role == StaffRoles.SuperAdmin ||
                role == StaffRoles.Admin ||
                role == StaffRoles.Staff;

            if (!isCanonicalRole)
            {
                invalidRoles.Add($"ID {staffId}: '{role}'");
            }

            if (role == StaffRoles.SuperAdmin)
            {
                superAdminIds.Add(staffId);
            }
        }

        if (invalidRoles.Count > 0)
        {
            throw new InvalidOperationException(
                "Database migration stopped because StaffMembers contains unsupported role values. " +
                "No account roles were changed. Review these rows before retrying: " +
                string.Join(", ", invalidRoles));
        }

        if (superAdminIds.Count > 1)
        {
            throw new InvalidOperationException(
                "Database migration stopped because more than one SuperAdmin account already exists. " +
                "No account roles were changed. Review Staff IDs: " +
                string.Join(", ", superAdminIds));
        }
    }
}
