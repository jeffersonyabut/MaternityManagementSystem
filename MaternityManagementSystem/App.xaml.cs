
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

    public AppointmentSmsReminderService ReminderService { get; } = new(
        new AppointmentSmsReminderRepository(new ClinicDbContextFactory()),
        new SystemSettingRepository(new ClinicDbContextFactory()));

    protected override async void OnStartup(StartupEventArgs e)
    {
        try
        {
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
                .RecoverAtStartupAsync(ClinicDbContext.GetDefaultDatabasePath());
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

            // Run a single catch-up reconciliation at startup. This schedules
            // and suppresses local records only; it does not contact UniSMS.
            Task reminderReconciliation = ReconcileRemindersSafelyAsync();
            await reminderReconciliation;

            // Check whether an administrator/staff account exists.
            var repository = new StaffRepository();
            bool hasStaff = await repository.HasAnyStaffAsync();

            // Show initial admin setup if no staff exists.
            if (!hasStaff)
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
                                "Could not reserve first-run setup.");
                    default:
                        throw new InvalidOperationException(
                            $"Unexpected first-run setup result: " +
                            $"{reservationResult.Status}.");
                }
            }

            // Launch the main application.
            var mainWindow = new MainWindow();

            MainWindow = mainWindow;
            mainWindow.Show();

            StartReminderWorker(reminderReconciliation);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.ToString(),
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
            settingsRepository);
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
        var worker = new AppointmentSmsReminderWorker(dispatchService);
        _reminderWorkerTask = Task.Run(() => worker.RunAfterReconciliationAsync(
            reminderReconciliation,
            _reminderWorkerCancellation.Token));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DisposeEsp32SerialService();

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
                $"ESP32 serial service shutdown failed: {exception}");
        }
    }

    private static async Task InitializeDatabaseAsync()
    {
        await using var db = new ClinicDbContext();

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
    }
}
