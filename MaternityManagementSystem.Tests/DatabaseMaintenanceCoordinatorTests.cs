using System.Data;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class DatabaseMaintenanceCoordinatorTests
{
    [Fact]
    public async Task ConcurrentOperations_AreTrackedUntilEveryLeaseIsReleased()
    {
        using var fixture = CoordinatorFixture.Create();
        var ready = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        int readyCount = 0;

        Task[] operations = Enumerable.Range(0, 6).Select(index => Task.Run(async () =>
        {
            using var lease = fixture.Coordinator.EnterOperation($"operation-{index}");
            if (Interlocked.Increment(ref readyCount) == 6)
            {
                ready.TrySetResult();
            }

            await release.Task;
        })).ToArray();

        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(6, fixture.Coordinator.GetDiagnostics().OutstandingOperations.Count);
        release.TrySetResult();
        await Task.WhenAll(operations);
        Assert.Empty(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
    }

    [Fact]
    public async Task Maintenance_WaitsForActiveOperationsAndRejectsNewOnes()
    {
        using var fixture = CoordinatorFixture.Create();
        var operation = fixture.Coordinator.EnterOperation("held operation");
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> acquisition =
            StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromSeconds(5));
        await fixture.Coordinator.WaitForMaintenanceRequestAsync();

        Assert.False(acquisition.IsCompleted);
        Assert.Throws<DatabaseMaintenanceInProgressException>(
            () => fixture.Coordinator.EnterOperation("late operation"));
        Assert.Single(fixture.Coordinator.GetDiagnostics().OutstandingOperations);

        operation.Dispose();
        Assert.Empty(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
        var maintenance = await acquisition;
        Assert.True(fixture.Coordinator.GetDiagnostics().MaintenanceAcquired);
        Assert.Empty(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
        Assert.Throws<DatabaseMaintenanceInProgressException>(
            () => fixture.Coordinator.EnterOperation("during maintenance"));
        await maintenance.DisposeAsync();
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
    }

    [Fact]
    public async Task MaintenanceTimeout_ReopensAdmissionWithoutLeavingMarker()
    {
        using var fixture = CoordinatorFixture.Create();
        var operation = fixture.Coordinator.EnterOperation("held operation");
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> acquisition =
            StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromMilliseconds(250));
        await fixture.Coordinator.WaitForMaintenanceRequestAsync();

        await Assert.ThrowsAsync<TimeoutException>(() => acquisition);
        operation.Dispose();

        using var next = fixture.Coordinator.EnterOperation("after timeout");
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
        Assert.False(fixture.Coordinator.GetDiagnostics().RecoveryRequired);
    }

    [Fact]
    public async Task MaintenanceCancellation_ReopensAdmissionWithoutLeavingMarker()
    {
        using var fixture = CoordinatorFixture.Create();
        var operation = fixture.Coordinator.EnterOperation("held operation");
        using var cancellation = new CancellationTokenSource();
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> acquisition =
            StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromSeconds(10),
                cancellation.Token);
        await fixture.Coordinator.WaitForMaintenanceRequestAsync();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquisition);
        operation.Dispose();

        using var next = fixture.Coordinator.EnterOperation("after cancellation");
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
    }

    [Fact]
    public async Task ConcurrentMaintenanceRequests_OnlyAllowOneOwner()
    {
        using var fixture = CoordinatorFixture.Create();
        var operation = fixture.Coordinator.EnterOperation("held operation");
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> first =
            StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromSeconds(5));
        await fixture.Coordinator.WaitForMaintenanceRequestAsync();

        await Assert.ThrowsAsync<DatabaseMaintenanceInProgressException>(
            () => StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromSeconds(5)));

        operation.Dispose();
        await using var maintenance = await first;
    }

    [Fact]
    public async Task MaintenanceLease_ReleasesExactlyOnceAndOperationExceptionsReleaseLeases()
    {
        using var fixture = CoordinatorFixture.Create();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var maintenance = await fixture.Coordinator
                .AcquireMaintenanceAsync(TimeSpan.FromSeconds(2));
            maintenance.Dispose();
        });

        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
        Action throwingOperation = () =>
        {
            using var operation = fixture.Coordinator.EnterOperation("throwing operation");
            throw new InvalidOperationException("synthetic operation fault");
        };
        Assert.Throws<InvalidOperationException>(throwingOperation);
        Assert.Empty(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
    }

    [Fact]
    public async Task ContextLease_TracksUseAndDisposesSqliteConnection()
    {
        using var fixture = CoordinatorFixture.Create();
        string databasePath = Path.Combine(fixture.Path, "context.db");
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString())
            .Options;

        var context = new ClinicDbContext(options, fixture.Coordinator);
        Assert.Single(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
        await context.Database.OpenConnectionAsync();
        var connection = context.Database.GetDbConnection();
        Assert.Equal(ConnectionState.Open, connection.State);
        await context.DisposeAsync();

        Assert.Empty(fixture.Coordinator.GetDiagnostics().OutstandingOperations);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    [Fact]
    public void ContextOptionsConstructors_AreNotPublicCoordinationBypasses()
    {
        Assert.DoesNotContain(
            typeof(ClinicDbContext).GetConstructors(),
            constructor => constructor.GetParameters().Length > 0);
    }

    [Fact]
    public async Task ContextConnectionConfiguration_DisablesPooling()
    {
        using var fixture = CoordinatorFixture.Create();
        string databasePath = Path.Combine(fixture.Path, "pooling.db");
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString())
            .Options;
        await using var context = new ClinicDbContext(options, fixture.Coordinator);

        var connection = Assert.IsType<SqliteConnection>(context.Database.GetDbConnection());
        Assert.False(new SqliteConnectionStringBuilder(connection.ConnectionString).Pooling);
    }

    [Fact]
    public async Task WalCheckpoint_InspectsModeAndLeavesSidecarsToSqlite()
    {
        using var fixture = CoordinatorFixture.Create();
        string databasePath = Path.Combine(fixture.Path, "wal.db");
        var operation = fixture.Coordinator.EnterOperation("synthetic WAL setup");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = databasePath,
                   Pooling = false
               }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "PRAGMA journal_mode=WAL; CREATE TABLE Sample (Id INTEGER PRIMARY KEY); INSERT INTO Sample VALUES (1);";
            Assert.Equal("wal", await command.ExecuteScalarAsync());
        }
        operation.Dispose();

        await using var maintenance = await fixture.Coordinator
            .AcquireMaintenanceAsync(TimeSpan.FromSeconds(2));
        DatabaseJournalState state = await maintenance
            .InspectAndCheckpointWalAsync(databasePath);

        Assert.Equal("wal", state.JournalMode, ignoreCase: true);
        Assert.True(state.WalCheckpointCompleted);
        // The coordinator never deletes sidecars; SQLite owns their lifecycle.
        Assert.Equal(File.Exists(databasePath + "-wal"), state.WalSidecarRemains);
        Assert.Equal(File.Exists(databasePath + "-shm"), state.SharedMemorySidecarRemains);
    }

    [Fact]
    public async Task Worker_PausesForMaintenanceAndResumesAfterRelease()
    {
        using var fixture = CoordinatorFixture.Create();
        var firstCycleStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var finishFirstCycle = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondCycleStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        int cycleCount = 0;
        var worker = new AppointmentSmsReminderWorker(
            _ =>
            {
                if (Interlocked.Increment(ref cycleCount) == 1)
                {
                    firstCycleStarted.TrySetResult();
                    return finishFirstCycle.Task;
                }

                secondCycleStarted.TrySetResult();
                return Task.CompletedTask;
            },
            TimeSpan.FromMilliseconds(1),
            fixture.Coordinator);
        using var cancellation = new CancellationTokenSource();
        Task workerTask = worker.RunAsync(cancellation.Token);
        await firstCycleStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> acquisition =
            StartIndependentMaintenanceAsync(
                fixture.Coordinator,
                TimeSpan.FromSeconds(5));
        await fixture.Coordinator.WaitForMaintenanceRequestAsync();
        Assert.False(acquisition.IsCompleted);
        finishFirstCycle.SetResult();

        await using (var maintenance = await acquisition)
        {
            Assert.Equal(1, Volatile.Read(ref cycleCount));
        }

        await secondCycleStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await workerTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Shutdown_RejectsNewOperationsAndWaitsForExistingLease()
    {
        using var fixture = CoordinatorFixture.Create();
        var operation = fixture.Coordinator.EnterOperation("active before shutdown");
        fixture.Coordinator.BeginShutdown();

        Assert.Throws<DatabaseMaintenanceInProgressException>(
            () => fixture.Coordinator.EnterOperation("after shutdown"));
        Assert.False(fixture.Coordinator.WaitForOperationsToDrain(TimeSpan.Zero));
        operation.Dispose();
        Assert.True(fixture.Coordinator.WaitForOperationsToDrain(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task StartupGate_RejectsStaleMaintenanceMarker()
    {
        using var fixture = CoordinatorFixture.Create();
        string markerPath = Path.Combine(fixture.Path, "clinic.db.maintenance.pending");
        await File.WriteAllTextAsync(markerPath, "synthetic interrupted maintenance");

        Assert.Throws<DatabaseRecoveryRequiredException>(
            fixture.Coordinator.EnsureStartupAllowed);
        Assert.Throws<DatabaseRecoveryRequiredException>(
            () => fixture.Coordinator.EnterOperation("blocked by stale marker"));
    }

    [Fact]
    public async Task MaintenanceMarkerPersistenceFailureDoesNotAcquireMaintenance()
    {
        string path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"GolddieMaintenanceMarkerFailure_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        try
        {
            var coordinator = new DatabaseMaintenanceCoordinator(path);
            string markerPath = System.IO.Path.Combine(
                path,
                "clinic.db.maintenance.pending");
            Directory.CreateDirectory(markerPath);

            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => coordinator.AcquireMaintenanceAsync(
                TimeSpan.FromSeconds(1)));

            Assert.False(coordinator.GetDiagnostics().MaintenanceAcquired);
            Assert.Empty(coordinator.GetDiagnostics().OutstandingOperations);
            Assert.True(Directory.Exists(markerPath));
        }
        finally
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MaintenanceMarkerCleanupFailureRetainsFailClosedMarker()
    {
        string path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"GolddieMaintenanceMarkerCleanup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        var coordinator = new DatabaseMaintenanceCoordinator(path);
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance =
            await coordinator.AcquireMaintenanceAsync(TimeSpan.FromSeconds(1));
        string markerPath = System.IO.Path.Combine(
            path,
            "clinic.db.maintenance.pending");
        using var deletionBlocker = new FileStream(
            markerPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite);

        Assert.Throws<DatabaseRecoveryRequiredException>(() => maintenance.Dispose());
        Assert.True(File.Exists(markerPath));
        Assert.True(coordinator.GetDiagnostics().RecoveryRequired);

        deletionBlocker.Dispose();
        Directory.Delete(path, recursive: true);
    }

    [Fact]
    public async Task SeparateCoordinatorInstances_RespectCrossProcessMarkerAndOperationLocks()
    {
        using var fixture = CoordinatorFixture.Create();
        var otherProcessCoordinator = new DatabaseMaintenanceCoordinator(fixture.Path);
        var operation = fixture.Coordinator.EnterOperation("synthetic other-process operation");
        Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease> acquisition =
            StartIndependentMaintenanceAsync(
                otherProcessCoordinator,
                TimeSpan.FromSeconds(5));
        await otherProcessCoordinator.WaitForMaintenanceRequestAsync();

        Assert.Throws<DatabaseRecoveryRequiredException>(
            () => fixture.Coordinator.EnterOperation("during other-process maintenance"));
        operation.Dispose();
        await using var maintenance = await acquisition;
    }

    [Fact]
    public async Task SeparateProcesses_MaintenanceWaitsForOperationAndThenAcquires()
    {
        using var fixture = CoordinatorFixture.Create();
        using var operationProcess = MaintenanceProcess.Start("operation", fixture.Path);
        Assert.Equal("READY", await operationProcess.ReadLineAsync());

        using var maintenanceProcess = MaintenanceProcess.Start(
            "maintenance-request",
            fixture.Path);
        Assert.Equal("REQUESTED", await maintenanceProcess.ReadLineAsync());
        await maintenanceProcess.WriteLineAsync("check");
        Assert.Equal("PENDING", await maintenanceProcess.ReadLineAsync());

        await operationProcess.WriteLineAsync("release");
        Assert.Equal("RELEASED", await operationProcess.ReadLineAsync());
        Assert.Equal("ACQUIRED", await maintenanceProcess.ReadLineAsync());
        await maintenanceProcess.WriteLineAsync("release");
        Assert.Equal("RELEASED", await maintenanceProcess.ReadLineAsync());
        Assert.Equal(0, await operationProcess.WaitForExitAsync());
        Assert.Equal(0, await maintenanceProcess.WaitForExitAsync());
    }

    [Fact]
    public async Task SeparateProcesses_OnlyOneCanOwnMaintenance()
    {
        using var fixture = CoordinatorFixture.Create();
        using var owner = MaintenanceProcess.Start("maintenance", fixture.Path);
        Assert.Equal("ACQUIRED", await owner.ReadLineAsync());

        using var contender = MaintenanceProcess.Start("maintenance", fixture.Path);
        Assert.Equal("REJECTED", await contender.ReadLineAsync());
        Assert.Equal(4, await contender.WaitForExitAsync());

        await owner.WriteLineAsync("release");
        Assert.Equal("RELEASED", await owner.ReadLineAsync());
        Assert.Equal(0, await owner.WaitForExitAsync());
    }

    [Fact]
    public async Task ProcessTerminationDuringMaintenance_LeavesStartupBlocked()
    {
        using var fixture = CoordinatorFixture.Create();
        using var owner = MaintenanceProcess.Start("maintenance", fixture.Path);
        Assert.Equal("ACQUIRED", await owner.ReadLineAsync());

        owner.Kill();
        Assert.NotEqual(0, await owner.WaitForExitAsync());

        using var startup = MaintenanceProcess.Start("startup-check", fixture.Path);
        Assert.Equal("RECOVERY_REQUIRED", await startup.ReadLineAsync());
        Assert.Equal(5, await startup.WaitForExitAsync());

        using var operation = MaintenanceProcess.Start("operation", fixture.Path);
        Assert.Equal("BLOCKED", await operation.ReadLineAsync());
        Assert.Equal(3, await operation.WaitForExitAsync());
    }

    [Fact]
    public async Task SeparateProcesses_MaintenanceTimeoutReopensAdmission()
    {
        using var fixture = CoordinatorFixture.Create();
        using var operation = MaintenanceProcess.Start("operation", fixture.Path);
        Assert.Equal("READY", await operation.ReadLineAsync());

        using var maintenance = MaintenanceProcess.Start(
            "maintenance-timeout",
            fixture.Path);
        Assert.Equal("TIMEOUT_ADMISSION_OPEN", await maintenance.ReadLineAsync());
        Assert.Equal(0, await maintenance.WaitForExitAsync());

        await operation.WriteLineAsync("release");
        Assert.Equal("RELEASED", await operation.ReadLineAsync());
        Assert.Equal(0, await operation.WaitForExitAsync());
    }

    private sealed class CoordinatorFixture : IDisposable
    {
        public string Path { get; }
        public DatabaseMaintenanceCoordinator Coordinator { get; }

        private CoordinatorFixture(string path)
        {
            Path = path;
            Coordinator = new DatabaseMaintenanceCoordinator(path);
        }

        public static CoordinatorFixture Create()
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"GolddieMaintenanceTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return new CoordinatorFixture(path);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            DatabaseMaintenanceDiagnostics diagnostics = Coordinator.GetDiagnostics();
            if (diagnostics.OutstandingOperations.Count != 0 ||
                diagnostics.MaintenanceRequested)
            {
                throw new InvalidOperationException(
                    $"Test coordinator leaked a lease. Active={diagnostics.OutstandingOperations.Count}; Maintenance={diagnostics.MaintenanceRequested}.");
            }

            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private static Task<DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease>
        StartIndependentMaintenanceAsync(
            DatabaseMaintenanceCoordinator coordinator,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(() => coordinator.AcquireMaintenanceAsync(
                timeout,
                cancellationToken));
        }
    }

    private sealed class MaintenanceProcess : IDisposable
    {
        private readonly Process _process;

        private MaintenanceProcess(Process process)
        {
            _process = process;
        }

        public static MaintenanceProcess Start(string command, string directory)
        {
            string hostPath = Path.Combine(
                AppContext.BaseDirectory,
                "MaternityManagementSystem.MaintenanceProcessHost.dll");
            Assert.True(File.Exists(hostPath), $"Maintenance process host not found: {hostPath}");

            var startInfo = new ProcessStartInfo("dotnet")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(hostPath);
            startInfo.ArgumentList.Add(command);
            startInfo.ArgumentList.Add(directory);
            return new MaintenanceProcess(Process.Start(startInfo)!);
        }

        public async Task<string> ReadLineAsync()
        {
            string? line = await _process.StandardOutput.ReadLineAsync()
                .WaitAsync(TimeSpan.FromSeconds(30));
            if (line is not null)
            {
                return line;
            }

            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            string error = await _process.StandardError.ReadToEndAsync();
            throw new InvalidOperationException(
                $"Maintenance helper exited without output. ExitCode={_process.ExitCode}; Error={error}");
        }

        public async Task WriteLineAsync(string line)
        {
            await _process.StandardInput.WriteLineAsync(line);
            await _process.StandardInput.FlushAsync();
        }

        public async Task<int> WaitForExitAsync()
        {
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            return _process.ExitCode;
        }

        public void Kill()
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }

        public void Dispose()
        {
            Kill();
            _process.Dispose();
        }
    }
}
