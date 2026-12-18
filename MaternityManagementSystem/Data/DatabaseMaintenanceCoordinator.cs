using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace MaternityManagementSystem.Data;

public sealed class DatabaseMaintenanceCoordinator
{
    private static readonly AsyncLocal<OperationFlow?> AmbientOperation = new();
    private static readonly TimeSpan CrossProcessRetryInterval = TimeSpan.FromMilliseconds(40);
    private static readonly Lazy<DatabaseMaintenanceCoordinator> SharedCoordinator =
        CreateSharedCoordinator(() => DatabaseDeploymentConfiguration.Current);

    private readonly object _sync = new();
    private readonly string _coordinationDirectory;
    private readonly string _coordinationLockPath;
    private readonly string _maintenanceMarkerPath;
    private readonly Dictionary<Guid, DatabaseOperationInfo> _activeOperations = [];
    private TaskCompletionSource _operationsDrained = CompletedSource();
    private TaskCompletionSource _maintenanceReleased = CompletedSource();
    private TaskCompletionSource _maintenanceRequestedSignal = NewSource();
    private bool _maintenanceRequested;
    private bool _maintenanceAcquired;
    private bool _shutdown;
    private bool _recoveryRequired;
    private Guid? _maintenanceOwnerId;
    private int _maintenanceContextCount;
    private bool _maintenanceReleasing;

    public static DatabaseMaintenanceCoordinator Shared => SharedCoordinator.Value;

    internal string CoordinationDirectory => _coordinationDirectory;

    internal static Lazy<DatabaseMaintenanceCoordinator> CreateSharedCoordinator(
        Func<DatabaseDeploymentConfiguration> configurationProvider)
    {
        ArgumentNullException.ThrowIfNull(configurationProvider);
        return new Lazy<DatabaseMaintenanceCoordinator>(
            () => CreateForDatabasePath(configurationProvider().DatabasePath),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal static DatabaseMaintenanceCoordinator CreateForDatabasePath(
        string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        string? directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException(
                "The database path must include a directory.",
                nameof(databasePath));
        }

        return new DatabaseMaintenanceCoordinator(directory);
    }

    internal DatabaseMaintenanceCoordinator(string coordinationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coordinationDirectory);
        _coordinationDirectory = Path.GetFullPath(coordinationDirectory);
        _coordinationLockPath = Path.Combine(
            _coordinationDirectory,
            "clinic.db.coordination.lock");
        _maintenanceMarkerPath = Path.Combine(
            _coordinationDirectory,
            "clinic.db.maintenance.pending");
    }

    public DatabaseMaintenanceDiagnostics GetDiagnostics()
    {
        lock (_sync)
        {
            return new DatabaseMaintenanceDiagnostics(
                _maintenanceRequested,
                _maintenanceAcquired,
                _shutdown,
                _recoveryRequired ||
                    (File.Exists(_maintenanceMarkerPath) &&
                     !_maintenanceRequested &&
                     !_maintenanceAcquired),
                _activeOperations.Values
                    .OrderBy(operation => operation.StartedAtUtc)
                    .ToArray());
        }
    }

    public DatabaseOperationLease EnterOperation(string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);

        lock (_sync)
        {
            ThrowIfAdmissionClosed();
            Directory.CreateDirectory(_coordinationDirectory);

            FileStream coordinationHandle;
            try
            {
                coordinationHandle = new FileStream(
                    _coordinationLockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.ReadWrite);
            }
            catch (IOException) when (File.Exists(_maintenanceMarkerPath))
            {
                throw new DatabaseMaintenanceInProgressException(
                    "Database maintenance is active in another Goldi process.");
            }

            if (File.Exists(_maintenanceMarkerPath))
            {
                coordinationHandle.Dispose();
                throw new DatabaseMaintenanceInProgressException(
                    "Database maintenance is active or requires recovery.");
            }

            if (_activeOperations.Count == 0)
            {
                _operationsDrained = NewSource();
            }

            Guid operationId = Guid.NewGuid();
            var flow = new OperationFlow(this, operationId, AmbientOperation.Value);
            _activeOperations.Add(
                operationId,
                new DatabaseOperationInfo(
                    operationId,
                    operationName,
                    DateTime.UtcNow,
                    Environment.ProcessId));
            AmbientOperation.Value = flow;

            return new DatabaseOperationLease(
                this,
                flow,
                isNested: false,
                coordinationHandle);
        }
    }

    internal DatabaseOperationLease EnterContextOperation(string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        OperationFlow? ambient = AmbientOperation.Value;
        if (ambient is not null &&
            ReferenceEquals(ambient.Coordinator, this) &&
            Volatile.Read(ref ambient.IsActive) == 1)
        {
            Interlocked.Increment(ref ambient.NestedLeaseCount);
            return new DatabaseOperationLease(this, ambient, isNested: true);
        }

        return EnterOperation(operationName);
    }

    public async Task<DatabaseMaintenanceLease> AcquireMaintenanceAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        OperationFlow? ambient = AmbientOperation.Value;
        if (ambient is not null &&
            ReferenceEquals(ambient.Coordinator, this) &&
            Volatile.Read(ref ambient.IsActive) == 1)
        {
            throw new InvalidOperationException(
                "Maintenance cannot be acquired from inside an active database operation.");
        }

        Guid ownerId = Guid.NewGuid();
        FileStream markerHandle;
        Task drainTask;
        lock (_sync)
        {
            ThrowIfAdmissionClosed();
            Directory.CreateDirectory(_coordinationDirectory);

            try
            {
                markerHandle = new FileStream(
                    _maintenanceMarkerPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 256,
                    options: FileOptions.WriteThrough);
            }
            catch (IOException) when (File.Exists(_maintenanceMarkerPath))
            {
                throw new DatabaseMaintenanceInProgressException(
                    "Another Goldi process is maintaining the database or left a maintenance marker that requires recovery.");
            }

            try
            {
                byte[] markerBytes = System.Text.Encoding.UTF8.GetBytes(
                    $"Owner={ownerId:N}\r\nProcessId={Environment.ProcessId}\r\nStartedAtUtc={DateTime.UtcNow:O}\r\n");
                markerHandle.Write(markerBytes);
                markerHandle.Flush(flushToDisk: true);
            }
            catch
            {
                markerHandle.Dispose();
                try
                {
                    File.Delete(_maintenanceMarkerPath);
                }
                catch (IOException)
                {
                }

                throw;
            }

            _maintenanceRequested = true;
            _maintenanceAcquired = false;
            _maintenanceOwnerId = ownerId;
            _maintenanceReleased = NewSource();
            _maintenanceRequestedSignal.TrySetResult();
            drainTask = _activeOperations.Count == 0
                ? Task.CompletedTask
                : _operationsDrained.Task;
        }

        FileStream? exclusiveHandle = null;
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);

        try
        {
            await drainTask.WaitAsync(linkedSource.Token).ConfigureAwait(false);
            exclusiveHandle = await AcquireCrossProcessExclusiveAsync(
                timeout,
                linkedSource.Token).ConfigureAwait(false);

            lock (_sync)
            {
                if (!_maintenanceRequested || _shutdown)
                {
                    throw new DatabaseMaintenanceInProgressException(
                        "Database maintenance could not be acquired because database access is shutting down.");
                }

                _maintenanceAcquired = true;
            }

            // Production connections disable pooling. Clear any idle pools left by
            // older builds or explicitly configured callers after all Goldi leases drain.
            SqliteConnection.ClearAllPools();

            return new DatabaseMaintenanceLease(
                this,
                ownerId,
                markerHandle,
                exclusiveHandle);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await AbortMaintenanceRequestAsync(ownerId, markerHandle, exclusiveHandle)
                .ConfigureAwait(false);
            throw new TimeoutException(
                "Timed out waiting for active database operations to finish.");
        }
        catch
        {
            await AbortMaintenanceRequestAsync(ownerId, markerHandle, exclusiveHandle)
                .ConfigureAwait(false);
            throw;
        }
    }

    internal async Task<DatabaseMaintenanceLease> AcquireRecoveryMaintenanceAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        OperationFlow? ambient = AmbientOperation.Value;
        if (ambient is not null &&
            ReferenceEquals(ambient.Coordinator, this) &&
            Volatile.Read(ref ambient.IsActive) == 1)
        {
            throw new InvalidOperationException(
                "Recovery maintenance cannot be acquired from inside an active database operation.");
        }

        Guid ownerId = Guid.NewGuid();
        FileStream? markerHandle = null;
        bool markerWasCreated = false;
        Task drainTask;
        lock (_sync)
        {
            if (_shutdown || _maintenanceRequested || _maintenanceAcquired)
            {
                throw new DatabaseMaintenanceInProgressException();
            }

            Directory.CreateDirectory(_coordinationDirectory);
            if (!File.Exists(_maintenanceMarkerPath))
            {
                try
                {
                    markerHandle = CreateMaintenanceMarker(ownerId);
                    markerWasCreated = true;
                }
                catch (IOException) when (File.Exists(_maintenanceMarkerPath))
                {
                    // A process raced us to the marker. Leave it intact and
                    // acquire the cross-process lock before inspecting it.
                }
            }

            _maintenanceRequested = true;
            _maintenanceAcquired = false;
            _maintenanceOwnerId = ownerId;
            _maintenanceReleased = NewSource();
            _maintenanceRequestedSignal.TrySetResult();
            drainTask = _activeOperations.Count == 0
                ? Task.CompletedTask
                : _operationsDrained.Task;
        }

        FileStream? exclusiveHandle = null;
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            await drainTask.WaitAsync(linkedSource.Token).ConfigureAwait(false);
            exclusiveHandle = await AcquireCrossProcessExclusiveAsync(
                timeout,
                linkedSource.Token).ConfigureAwait(false);

            if (markerHandle is null)
            {
                markerHandle = new FileStream(
                    _maintenanceMarkerPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 256,
                    options: FileOptions.WriteThrough);
            }

            WriteMaintenanceMarker(markerHandle, ownerId);

            lock (_sync)
            {
                if (!_maintenanceRequested || _shutdown)
                {
                    throw new DatabaseMaintenanceInProgressException(
                        "Recovery maintenance could not be acquired because database access is shutting down.");
                }

                _recoveryRequired = false;
                _maintenanceAcquired = true;
            }

            SqliteConnection.ClearAllPools();
            return new DatabaseMaintenanceLease(
                this,
                ownerId,
                markerHandle,
                exclusiveHandle);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            markerHandle?.Dispose();
            exclusiveHandle?.Dispose();
            AbortRecoveryRequest(ownerId, markerWasCreated);
            throw new TimeoutException(
                "Timed out waiting for database access to drain for recovery.");
        }
        catch
        {
            markerHandle?.Dispose();
            exclusiveHandle?.Dispose();
            AbortRecoveryRequest(ownerId, markerWasCreated);
            throw;
        }
    }

    private FileStream CreateMaintenanceMarker(Guid ownerId)
    {
        var marker = new FileStream(
            _maintenanceMarkerPath,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.Read | FileShare.Delete,
            bufferSize: 256,
            options: FileOptions.WriteThrough);
        try
        {
            WriteMaintenanceMarker(marker, ownerId);
            return marker;
        }
        catch
        {
            marker.Dispose();
            throw;
        }
    }

    private static void WriteMaintenanceMarker(FileStream marker, Guid ownerId)
    {
        marker.SetLength(0);
        marker.Position = 0;
        byte[] markerBytes = System.Text.Encoding.UTF8.GetBytes(
            $"Owner={ownerId:N}\r\nProcessId={Environment.ProcessId}\r\nStartedAtUtc={DateTime.UtcNow:O}\r\n");
        marker.Write(markerBytes);
        marker.Flush(flushToDisk: true);
    }

    private void AbortRecoveryRequest(Guid ownerId, bool markerWasCreated)
    {
        if (markerWasCreated)
        {
            try
            {
                File.Delete(_maintenanceMarkerPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        lock (_sync)
        {
            if (_maintenanceOwnerId != ownerId)
            {
                throw new InvalidOperationException(
                    "The recovery maintenance request is not owned by this operation.");
            }

            _maintenanceRequested = false;
            _maintenanceAcquired = false;
            _maintenanceOwnerId = null;
            if (!markerWasCreated && File.Exists(_maintenanceMarkerPath))
            {
                _recoveryRequired = true;
            }

            _maintenanceRequestedSignal = NewSource();
            _maintenanceReleased.TrySetResult();
        }
    }

    public async Task WaitUntilAvailableAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task waitTask;
            lock (_sync)
            {
                if (_shutdown)
                {
                    throw new OperationCanceledException(
                        "Database access is shutting down.",
                        cancellationToken);
                }

                if (_recoveryRequired ||
                    (File.Exists(_maintenanceMarkerPath) &&
                     !_maintenanceRequested &&
                     !_maintenanceAcquired))
                {
                    throw new DatabaseRecoveryRequiredException(
                        _maintenanceMarkerPath,
                        "A previous database maintenance operation did not release its marker. Startup and database work are blocked pending recovery.");
                }

                if (!_maintenanceRequested && !_maintenanceAcquired)
                {
                    return;
                }

                waitTask = _maintenanceReleased.Task;
            }

            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task WaitForMaintenanceRequestAsync(
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_maintenanceRequested || _maintenanceAcquired)
            {
                return Task.CompletedTask;
            }

            return _maintenanceRequestedSignal.Task.WaitAsync(cancellationToken);
        }
    }

    public void EnsureStartupAllowed()
    {
        lock (_sync)
        {
            if (_recoveryRequired || File.Exists(_maintenanceMarkerPath))
            {
                throw new DatabaseRecoveryRequiredException(
                    _maintenanceMarkerPath,
                    "Goldi found an incomplete database maintenance marker. It will not open or migrate the clinic database until recovery is completed.");
            }
        }
    }

    public void BeginShutdown()
    {
        lock (_sync)
        {
            _shutdown = true;
        }
    }

    public bool WaitForMaintenanceToRelease(TimeSpan timeout)
    {
        Task releaseTask;
        lock (_sync)
        {
            releaseTask = _maintenanceRequested
                ? _maintenanceReleased.Task
                : Task.CompletedTask;
        }

        try
        {
            return releaseTask.Wait(timeout);
        }
        catch (AggregateException)
        {
            return false;
        }
    }

    public bool WaitForOperationsToDrain(TimeSpan timeout)
    {
        Task drainTask;
        lock (_sync)
        {
            drainTask = _activeOperations.Count == 0
                ? Task.CompletedTask
                : _operationsDrained.Task;
        }

        try
        {
            return drainTask.Wait(timeout);
        }
        catch (AggregateException)
        {
            return false;
        }
    }

    internal async Task<DatabaseJournalState> InspectAndCheckpointWalAsync(
        string databasePath,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        lock (_sync)
        {
            if (!_maintenanceAcquired || !_maintenanceRequested || _recoveryRequired)
            {
                throw new InvalidOperationException(
                    "SQLite journal inspection requires an active maintenance lease.");
            }
        }

        string fullPath = Path.GetFullPath(databasePath);
        string journalMode;
        bool checkpointed = false;
        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = fullPath,
                             Mode = SqliteOpenMode.ReadWrite,
                             Pooling = false
                         }.ToString()))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var modeCommand = connection.CreateCommand())
            {
                modeCommand.CommandText = "PRAGMA journal_mode;";
                journalMode = Convert.ToString(
                    await modeCommand.ExecuteScalarAsync(cancellationToken)
                        .ConfigureAwait(false),
                    CultureInfo.InvariantCulture) ?? "unknown";
            }

            if (string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                await using var checkpointCommand = connection.CreateCommand();
                checkpointCommand.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await using var reader = await checkpointCommand.ExecuteReaderAsync(
                    cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ||
                    reader.GetInt64(0) != 0)
                {
                    throw new IOException(
                        "SQLite could not complete a WAL checkpoint while maintenance was held.");
                }

                checkpointed = true;
            }
        }

        return new DatabaseJournalState(
            journalMode,
            checkpointed,
            File.Exists(fullPath + "-wal"),
            File.Exists(fullPath + "-shm"));
    }

    private async Task<FileStream> AcquireCrossProcessExclusiveAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    _coordinationLockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stopwatch.Elapsed >= timeout)
                {
                    throw new TimeoutException(
                        "Timed out waiting for other Goldi processes to release database access.",
                        exception);
                }

                await Task.Delay(CrossProcessRetryInterval, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task AbortMaintenanceRequestAsync(
        Guid ownerId,
        FileStream markerHandle,
        FileStream? exclusiveHandle)
    {
        exclusiveHandle?.Dispose();
        markerHandle.Dispose();

        bool markerRemoved = false;
        try
        {
            if (File.Exists(_maintenanceMarkerPath))
            {
                File.Delete(_maintenanceMarkerPath);
            }

            markerRemoved = true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        lock (_sync)
        {
            if (_maintenanceOwnerId != ownerId)
            {
                throw new InvalidOperationException(
                    "The maintenance request is not owned by this coordinator operation.");
            }

            if (!markerRemoved)
            {
                _recoveryRequired = true;
                return;
            }

            if (_maintenanceRequested)
            {
                _maintenanceRequested = false;
                _maintenanceAcquired = false;
                _maintenanceOwnerId = null;
                _maintenanceRequestedSignal = NewSource();
                _maintenanceReleased.TrySetResult();
            }
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private void ReleaseOperation(
        OperationFlow flow,
        FileStream? coordinationHandle,
        bool isNested)
    {
        if (isNested)
        {
            if (Interlocked.Decrement(ref flow.NestedLeaseCount) < 0)
            {
                throw new InvalidOperationException("A nested database lease was released more than once.");
            }

            return;
        }

        coordinationHandle?.Dispose();
        lock (_sync)
        {
            if (Volatile.Read(ref flow.NestedLeaseCount) != 0)
            {
                throw new InvalidOperationException(
                    "A database operation cannot finish while nested context leases remain active.");
            }

            if (!_activeOperations.Remove(flow.OperationId))
            {
                throw new InvalidOperationException("The database operation lease is not owned by this coordinator.");
            }

            Volatile.Write(ref flow.IsActive, 0);
            if (ReferenceEquals(AmbientOperation.Value, flow))
            {
                AmbientOperation.Value = flow.Parent;
            }

            if (_activeOperations.Count == 0)
            {
                _operationsDrained.TrySetResult();
            }
        }
    }

    private void ReleaseMaintenance(
        Guid ownerId,
        FileStream markerHandle,
        FileStream exclusiveHandle,
        bool preserveMarker)
    {
        lock (_sync)
        {
            if (!_maintenanceAcquired || !_maintenanceRequested)
            {
                throw new InvalidOperationException("The maintenance lease is not active.");
            }

            if (_maintenanceOwnerId != ownerId)
            {
                throw new InvalidOperationException(
                    "The maintenance lease is not owned by this coordinator operation.");
            }

            if (_maintenanceContextCount != 0)
            {
                throw new InvalidOperationException(
                    "All maintenance-owned database contexts must be disposed before releasing maintenance.");
            }
        }

        if (!preserveMarker)
        {
            exclusiveHandle.Dispose();
            markerHandle.Dispose();

            try
            {
                File.Delete(_maintenanceMarkerPath);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                lock (_sync)
                {
                    _recoveryRequired = true;
                    _maintenanceAcquired = false;
                    _maintenanceOwnerId = null;
                }

                throw new DatabaseRecoveryRequiredException(
                    _maintenanceMarkerPath,
                    "The maintenance marker could not be removed. Database access remains blocked until the marker is reviewed.",
                    exception);
            }
        }
        else
        {
            markerHandle.Dispose();
            exclusiveHandle.Dispose();
        }

        lock (_sync)
        {
            _maintenanceRequested = false;
            _maintenanceAcquired = false;
            _maintenanceOwnerId = null;
            _recoveryRequired = preserveMarker;
            _maintenanceReleasing = false;
            _maintenanceRequestedSignal = NewSource();
            _maintenanceReleased.TrySetResult();
        }
    }

    private void BeginMaintenanceRelease(Guid ownerId)
    {
        lock (_sync)
        {
            if (!_maintenanceAcquired || _maintenanceOwnerId != ownerId)
            {
                throw new InvalidOperationException("The maintenance lease is not owned by this operation.");
            }

            if (_maintenanceContextCount != 0)
            {
                throw new InvalidOperationException(
                    "All maintenance-owned database contexts must be disposed before releasing maintenance.");
            }

            _maintenanceReleasing = true;
        }
    }

    private IDisposable EnterMaintenanceContext(Guid ownerId)
    {
        lock (_sync)
        {
            if (!_maintenanceAcquired || _maintenanceReleasing || _maintenanceOwnerId != ownerId)
            {
                throw new InvalidOperationException(
                    "A maintenance-owned database context requires the active owning lease.");
            }

            _maintenanceContextCount++;
        }

        return new DelegateLease(() =>
        {
            lock (_sync)
            {
                if (_maintenanceContextCount <= 0)
                {
                    throw new InvalidOperationException(
                        "A maintenance database context lease was released more than once.");
                }

                _maintenanceContextCount--;
            }
        });
    }

    private void ThrowIfAdmissionClosed()
    {
        if (_shutdown)
        {
            throw new DatabaseMaintenanceInProgressException(
                "Goldi is shutting down and is no longer accepting database operations.");
        }

        if (_maintenanceRequested || _maintenanceAcquired)
        {
            throw new DatabaseMaintenanceInProgressException();
        }

        if (_recoveryRequired || File.Exists(_maintenanceMarkerPath))
        {
            throw new DatabaseRecoveryRequiredException(
                _maintenanceMarkerPath,
                "Database access is blocked because maintenance is active or requires recovery.");
        }
    }

    private static TaskCompletionSource NewSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TaskCompletionSource CompletedSource()
    {
        var source = NewSource();
        source.SetResult();
        return source;
    }

    private sealed class DelegateLease(Action release) : IDisposable
    {
        private Action? _release = release;

        public void Dispose()
        {
            Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    public sealed class DatabaseOperationLease : IDisposable
    {
        private readonly DatabaseMaintenanceCoordinator _coordinator;
        private readonly OperationFlow _flow;
        private readonly bool _isNested;
        private FileStream? _coordinationHandle;
        private int _disposed;

        internal DatabaseOperationLease(
            DatabaseMaintenanceCoordinator coordinator,
            OperationFlow flow,
            bool isNested,
            FileStream? coordinationHandle = null)
        {
            _coordinator = coordinator;
            _flow = flow;
            _isNested = isNested;
            _coordinationHandle = coordinationHandle;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                throw new InvalidOperationException("The database operation lease was already released.");
            }

            _coordinator.ReleaseOperation(
                _flow,
                Interlocked.Exchange(ref _coordinationHandle, null),
                _isNested);
        }
    }

    public sealed class DatabaseMaintenanceLease : IAsyncDisposable, IDisposable
    {
        private readonly DatabaseMaintenanceCoordinator _coordinator;
        private readonly Guid _ownerId;
        private FileStream? _markerHandle;
        private FileStream? _exclusiveHandle;
        private int _disposed;
        private int _preserveMarker;

        internal DatabaseMaintenanceLease(
            DatabaseMaintenanceCoordinator coordinator,
            Guid ownerId,
            FileStream markerHandle,
            FileStream exclusiveHandle)
        {
            _coordinator = coordinator;
            _ownerId = ownerId;
            _markerHandle = markerHandle;
            _exclusiveHandle = exclusiveHandle;
        }

        public Task<DatabaseJournalState> InspectAndCheckpointWalAsync(
            string databasePath,
            CancellationToken cancellationToken = default) =>
            _coordinator.InspectAndCheckpointWalAsync(databasePath, cancellationToken);

        internal bool BelongsTo(DatabaseMaintenanceCoordinator coordinator) =>
            ReferenceEquals(_coordinator, coordinator) &&
            Volatile.Read(ref _disposed) == 0;

        internal IDisposable EnterContext() =>
            _coordinator.EnterMaintenanceContext(_ownerId);

        internal void PreserveRecoveryMarker() =>
            Interlocked.Exchange(ref _preserveMarker, 1);

        public void Dispose()
        {
            _coordinator.BeginMaintenanceRelease(_ownerId);
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                throw new InvalidOperationException("The maintenance lease was already released.");
            }

            _coordinator.ReleaseMaintenance(
                _ownerId,
                Interlocked.Exchange(ref _markerHandle, null)!,
                Interlocked.Exchange(ref _exclusiveHandle, null)!,
                Volatile.Read(ref _preserveMarker) == 1);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class OperationFlow(
        DatabaseMaintenanceCoordinator coordinator,
        Guid operationId,
        OperationFlow? parent)
    {
        public DatabaseMaintenanceCoordinator Coordinator { get; } = coordinator;
        public Guid OperationId { get; } = operationId;
        public OperationFlow? Parent { get; } = parent;
        public int IsActive = 1;
        public int NestedLeaseCount;
    }
}

public sealed record DatabaseOperationInfo(
    Guid OperationId,
    string OperationName,
    DateTime StartedAtUtc,
    int ProcessId);

public sealed record DatabaseMaintenanceDiagnostics(
    bool MaintenanceRequested,
    bool MaintenanceAcquired,
    bool ShuttingDown,
    bool RecoveryRequired,
    IReadOnlyList<DatabaseOperationInfo> OutstandingOperations);

public sealed record DatabaseJournalState(
    string JournalMode,
    bool WalCheckpointCompleted,
    bool WalSidecarRemains,
    bool SharedMemorySidecarRemains);

public sealed class DatabaseMaintenanceInProgressException : InvalidOperationException
{
    public DatabaseMaintenanceInProgressException(string? message = null)
        : base(message ?? "Database maintenance is in progress. New database operations are temporarily blocked.")
    {
    }
}

public sealed class DatabaseRecoveryRequiredException : IOException
{
    public DatabaseRecoveryRequiredException(
        string markerPath,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        MarkerPath = markerPath;
    }

    public string MarkerPath { get; }
}
