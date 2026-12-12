using System.Diagnostics;
using MaternityManagementSystem.Data;

namespace MaternityManagementSystem.Services;

/// <summary>Runs reminder dispatch passes while the WPF application is alive.</summary>
public sealed class AppointmentSmsReminderWorker
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);

    private readonly Func<CancellationToken, Task> _dispatchCycle;
    private readonly TimeSpan _interval;
    private readonly DatabaseMaintenanceCoordinator _maintenanceCoordinator;

    public AppointmentSmsReminderWorker(
        AppointmentSmsReminderDispatchService dispatchService,
        TimeSpan? interval = null,
        DatabaseMaintenanceCoordinator? maintenanceCoordinator = null)
        : this(
            cancellationToken => dispatchService.DispatchDueRemindersAsync(
                cancellationToken: cancellationToken),
            interval,
            maintenanceCoordinator)
    {
        ArgumentNullException.ThrowIfNull(dispatchService);
    }

    public AppointmentSmsReminderWorker(
        Func<CancellationToken, Task> dispatchCycle,
        TimeSpan? interval = null,
        DatabaseMaintenanceCoordinator? maintenanceCoordinator = null)
    {
        ArgumentNullException.ThrowIfNull(dispatchCycle);
        _dispatchCycle = dispatchCycle;
        _interval = interval ?? DefaultInterval;
        _maintenanceCoordinator = maintenanceCoordinator ??
            DatabaseMaintenanceCoordinator.Shared;
        if (_interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval));
        }
    }

    /// <summary>
    /// Runs the regular reminder cycle in detection, reconciliation, and
    /// dispatch order. Detection failures are logged and retried next cycle;
    /// reconciliation and dispatch retain the worker's existing failure path.
    /// </summary>
    public static async Task RunMissedAppointmentCycleAsync(
        AppointmentMissedDetectionService? detectionService,
        AppointmentSmsReminderService schedulingService,
        AppointmentSmsReminderDispatchService dispatchService,
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedulingService);
        ArgumentNullException.ThrowIfNull(dispatchService);

        if (detectionService is not null)
        {
            try
            {
                await detectionService.DetectMissedAppointmentsAsync(
                    nowUtc,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                Debug.WriteLine(
                    "Missed appointment detection failed; the next worker cycle will retry.");
            }
        }

        await schedulingService.ReconcileAllAsync(nowUtc, cancellationToken);
        await dispatchService.DispatchDueRemindersAfterReconciliationAsync(
            nowUtc,
            cancellationToken);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _maintenanceCoordinator.WaitUntilAvailableAsync(
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                if (_maintenanceCoordinator.GetDiagnostics().ShuttingDown)
                {
                    break;
                }

                continue;
            }
            catch (DatabaseRecoveryRequiredException)
            {
                Debug.WriteLine(
                    "Appointment reminder worker stopped because database recovery is required.");
                break;
            }

            try
            {
                using var operation = _maintenanceCoordinator.EnterOperation(
                    "Appointment SMS reminder dispatch cycle");
                await _dispatchCycle(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (DatabaseMaintenanceInProgressException)
            {
                continue;
            }
            catch (Exception)
            {
                Debug.WriteLine("Appointment reminder dispatch cycle failed; polling will continue.");
            }

            try
            {
                await Task.Delay(_interval, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task RunAfterReconciliationAsync(
        Task reconciliation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reconciliation);
        await reconciliation;
        await RunAsync(cancellationToken);
    }

    public static bool Stop(
        CancellationTokenSource cancellation,
        Task workerTask,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(cancellation);
        ArgumentNullException.ThrowIfNull(workerTask);
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        cancellation.Cancel();
        try
        {
            return workerTask.Wait(timeout);
        }
        catch (AggregateException)
        {
            if (workerTask.IsFaulted)
            {
                Debug.WriteLine("Appointment reminder worker stopped after an unexpected failure.");
            }
            return true;
        }
    }
}
