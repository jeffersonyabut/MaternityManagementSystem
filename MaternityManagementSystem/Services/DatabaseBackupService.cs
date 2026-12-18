using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Services;

public sealed class DatabaseBackupService
{
    private const string MigrationHistoryTable = "__EFMigrationsHistory";
    private const string BackupFailureMessage =
        "The database backup could not be completed. Check the selected folder and available disk space.";

    private static readonly JsonSerializerOptions ManifestJsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        };

    private readonly AuthorizationService _authorizationService;
    private readonly IDbContextFactory<ClinicDbContext>? _contextFactory;
    private readonly Action<BackupFinalizationStage>? _finalizationFaultInjector;
    private readonly SemaphoreSlim _backupGate = new(1, 1);

    public DatabaseBackupService(
        AuthorizationService authorizationService)
        : this(authorizationService, null)
    {
    }

    public DatabaseBackupService(
        AuthorizationService authorizationService,
        IDbContextFactory<ClinicDbContext>? contextFactory)
        : this(authorizationService, contextFactory, null)
    {
    }

    internal DatabaseBackupService(
        AuthorizationService authorizationService,
        IDbContextFactory<ClinicDbContext>? contextFactory,
        Action<BackupFinalizationStage>? finalizationFaultInjector)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);

        _authorizationService = authorizationService;
        _contextFactory = contextFactory;
        _finalizationFaultInjector = finalizationFaultInjector;
    }

    public async Task<string> CreateBackupAsync(
        string destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();

        if (!_backupGate.Wait(0))
        {
            throw new DatabaseBackupInProgressException();
        }

        try
        {
            UserSession actor = _authorizationService.CurrentUser
                ?? throw new UnauthorizedAccessException(
                    "You must be logged in to create database backups.");

            BackupArtifactResult artifact = await Task.Run(
                () => CreateBackupFiles(destinationDirectory, cancellationToken),
                cancellationToken).ConfigureAwait(false);

            try
            {
                await WriteBackupAuditAsync(
                    artifact,
                    actor).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // The validated backup must remain available even if the
                // separate audit write fails after file creation.
                throw new DatabaseBackupAuditException(
                    artifact.BackupPath,
                    artifact.ManifestCreated,
                    artifact.PendingMarkerPath,
                    exception);
            }

            if (!artifact.ManifestCreated)
            {
                throw new DatabaseBackupMetadataException(
                    artifact.BackupPath,
                    artifact.ManifestError)
                {
                    PendingMarkerPath = artifact.PendingMarkerPath
                };
            }

            return artifact.BackupPath;
        }
        finally
        {
            _backupGate.Release();
        }
    }

    public static string GetManifestPath(string backupPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        return Path.GetFullPath(backupPath) + ".manifest.json";
    }

    public static string GetPendingFinalizationPath(string backupPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        return Path.GetFullPath(backupPath) + ".pending";
    }

    private BackupArtifactResult CreateBackupFiles(
        string destinationDirectory,
        CancellationToken cancellationToken)
    {
        string? temporaryBackupPath = null;
        string? temporaryManifestPath = null;
        string? finalBackupPath = null;
        string? pendingMarkerPath = null;
        bool pendingMarkerCreated = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

            string fullDestinationDirectory =
                Path.GetFullPath(destinationDirectory);

            if (!Directory.Exists(fullDestinationDirectory))
            {
                throw new DirectoryNotFoundException();
            }

            DateTime createdAtUtc = DateTime.UtcNow;
            string timestamp = createdAtUtc.ToString(
                "yyyyMMdd_HHmmss_fff",
                CultureInfo.InvariantCulture);

            string backupId = Guid.NewGuid().ToString("N");
            string fileName = $"Goldi_Backup_{timestamp}_{backupId}.db";
            finalBackupPath = Path.Combine(
                fullDestinationDirectory,
                fileName);
            string finalManifestPath = GetManifestPath(finalBackupPath);
            pendingMarkerPath = GetPendingFinalizationPath(finalBackupPath);

            temporaryBackupPath = Path.Combine(
                fullDestinationDirectory,
                $".{fileName}.{Guid.NewGuid():N}.tmp");
            temporaryManifestPath = Path.Combine(
                fullDestinationDirectory,
                $".{fileName}.{Guid.NewGuid():N}.manifest.tmp");

            DatabaseBackupManifest manifest;
            using (ClinicDbContext dbContext = _contextFactory is null
                       ? new ClinicDbContext()
                       : _contextFactory.CreateDbContext())
            {
                if (dbContext.Database.GetDbConnection()
                    is not SqliteConnection sourceConnection)
                {
                    throw new InvalidOperationException(
                        "The configured database is not SQLite.");
                }

                sourceConnection.Open();

                string destinationConnectionString =
                    new SqliteConnectionStringBuilder
                    {
                        DataSource = temporaryBackupPath,
                        Mode = SqliteOpenMode.ReadWriteCreate,
                        Pooling = false
                    }.ToString();

                using var destinationConnection =
                    new SqliteConnection(destinationConnectionString);
                destinationConnection.Open();

                sourceConnection.BackupDatabase(destinationConnection);
                cancellationToken.ThrowIfCancellationRequested();

                ValidateBackup(
                    destinationConnection,
                    dbContext.Model.GetEntityTypes()
                        .Select(entityType => entityType.GetTableName())
                        .Where(tableName => !string.IsNullOrWhiteSpace(tableName))
                        .Select(tableName => tableName!)
                        .Distinct(StringComparer.Ordinal));

                MigrationHistoryState migrationHistory =
                    ReadMigrationHistory(destinationConnection);

                manifest = new DatabaseBackupManifest
                {
                    BackupFileName = fileName,
                    BackupCreatedAtUtc = createdAtUtc,
                    ApplicationVersion = GetApplicationVersion(),
                    MigrationHistoryAvailable = migrationHistory.IsAvailable,
                    AppliedMigrations = migrationHistory.Migrations
                };
            }

            cancellationToken.ThrowIfCancellationRequested();
            // If marker creation is interrupted after creating the file, retain
            // all associated artifacts for deterministic inspection.
            pendingMarkerCreated = true;
            WritePendingFinalizationMarker(
                pendingMarkerPath,
                fileName,
                Path.GetFileName(finalManifestPath),
                Path.GetFileName(temporaryBackupPath),
                Path.GetFileName(temporaryManifestPath),
                createdAtUtc);
            _finalizationFaultInjector?.Invoke(
                BackupFinalizationStage.AfterPendingMarkerCreated);

            bool manifestCreated = false;
            Exception? manifestError = null;
            try
            {
                _finalizationFaultInjector?.Invoke(
                    BackupFinalizationStage.BeforeManifestTemporaryWrite);
                string manifestJson = JsonSerializer.Serialize(
                    manifest,
                    ManifestJsonOptions);
                WriteDurableNewFile(temporaryManifestPath, manifestJson);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                manifestError = exception;
                TryDeleteTemporaryFile(temporaryManifestPath);
                temporaryManifestPath = null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryBackupPath, finalBackupPath);
            temporaryBackupPath = null;
            _finalizationFaultInjector?.Invoke(
                BackupFinalizationStage.AfterDatabaseFinalized);

            if (temporaryManifestPath is not null)
            {
                try
                {
                    _finalizationFaultInjector?.Invoke(
                        BackupFinalizationStage.BeforeManifestFinalization);
                    File.Move(temporaryManifestPath, finalManifestPath);
                    temporaryManifestPath = null;
                    manifestCreated = true;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    manifestError = exception;
                }
            }

            if (manifestCreated)
            {
                _finalizationFaultInjector?.Invoke(
                    BackupFinalizationStage.AfterManifestFinalized);
                _finalizationFaultInjector?.Invoke(
                    BackupFinalizationStage.BeforePendingMarkerRemoval);
                File.Delete(pendingMarkerPath);
                pendingMarkerCreated = false;
            }

            return new BackupArtifactResult(
                finalBackupPath,
                manifestCreated,
                manifestError,
                createdAtUtc,
                manifestCreated ? null : pendingMarkerPath);
        }
        catch (OperationCanceledException) when (!pendingMarkerCreated)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (pendingMarkerCreated && finalBackupPath is not null && pendingMarkerPath is not null)
            {
                throw new DatabaseBackupFinalizationException(
                    finalBackupPath,
                    pendingMarkerPath,
                    exception);
            }

            throw new IOException(BackupFailureMessage, exception);
        }
        finally
        {
            if (!pendingMarkerCreated)
            {
                TryDeleteTemporaryFile(temporaryBackupPath);
                if (temporaryBackupPath is not null)
                {
                    foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
                    {
                        TryDeleteTemporaryFile(temporaryBackupPath + suffix);
                    }
                }
                TryDeleteTemporaryFile(temporaryManifestPath);
            }
        }
    }

    private static void WritePendingFinalizationMarker(
        string path,
        string databaseFileName,
        string manifestFileName,
        string temporaryDatabaseFileName,
        string temporaryManifestFileName,
        DateTime createdAtUtc)
    {
        byte[] marker = JsonSerializer.SerializeToUtf8Bytes(new
        {
            FormatVersion = 1,
            Protocol = "GoldiBackupPackageFinalization",
            DatabaseFileName = databaseFileName,
            ManifestFileName = manifestFileName,
            TemporaryDatabaseFileName = temporaryDatabaseFileName,
            TemporaryManifestFileName = temporaryManifestFileName,
            CreatedAtUtc = createdAtUtc
        }, ManifestJsonOptions);
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.WriteThrough);
        stream.Write(marker);
        stream.Flush(flushToDisk: true);
    }

    private static void WriteDurableNewFile(string path, string contents)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(contents);
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private async Task WriteBackupAuditAsync(
        BackupArtifactResult artifact,
        UserSession actor)
    {
        await using ClinicDbContext dbContext = _contextFactory is null
            ? new ClinicDbContext()
            : await _contextFactory.CreateDbContextAsync(
                CancellationToken.None).ConfigureAwait(false);

        dbContext.AuditLogs.Add(new AuditLog
        {
            StaffId = actor.StaffId,
            Username = actor.Username,
            Action = "BackupCreated",
            EntityType = "DatabaseBackup",
            Details = artifact.ManifestCreated
                ? $"Created database backup '{Path.GetFileName(artifact.BackupPath)}'. Outcome: Success."
                : $"Created database file '{Path.GetFileName(artifact.BackupPath)}', but package finalization is pending. Preserve marker '{Path.GetFileName(artifact.PendingMarkerPath)}'.",
            OccurredAtUtc = DateTime.UtcNow
        });

        await dbContext.SaveChangesAsync(CancellationToken.None)
            .ConfigureAwait(false);
    }

    private static void ValidateBackup(
        SqliteConnection connection,
        IEnumerable<string> expectedTables)
    {
        using (var integrityCommand = connection.CreateCommand())
        {
            integrityCommand.CommandText = "PRAGMA integrity_check;";
            object? integrityResult = integrityCommand.ExecuteScalar();

            if (!string.Equals(
                    integrityResult as string,
                    "ok",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "The database backup did not pass SQLite integrity validation.");
            }
        }

        using (var foreignKeyCommand = connection.CreateCommand())
        {
            foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
            using var foreignKeyReader = foreignKeyCommand.ExecuteReader();

            if (foreignKeyReader.Read())
            {
                throw new InvalidDataException(
                    "The database backup contains a foreign-key violation.");
            }
        }

        var actualTables = new HashSet<string>(StringComparer.Ordinal);
        using (var tableCommand = connection.CreateCommand())
        {
            tableCommand.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var tableReader = tableCommand.ExecuteReader();
            while (tableReader.Read())
            {
                actualTables.Add(tableReader.GetString(0));
            }
        }

        string[] missingTables = expectedTables
            .Where(tableName => !actualTables.Contains(tableName))
            .ToArray();

        if (missingTables.Length > 0)
        {
            throw new InvalidDataException(
                "The database backup is missing required Goldi tables.");
        }

        if (!actualTables.Contains(MigrationHistoryTable))
        {
            throw new InvalidDataException(
                "The database backup has no EF Core migration history.");
        }
    }

    private static MigrationHistoryState ReadMigrationHistory(
        SqliteConnection connection)
    {
        var migrations = new List<DatabaseMigrationInfo>();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT MigrationId, ProductVersion FROM {MigrationHistoryTable} ORDER BY MigrationId;";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            migrations.Add(new DatabaseMigrationInfo(
                reader.GetString(0),
                reader.GetString(1)));
        }

        if (migrations.Count == 0)
        {
            throw new InvalidDataException(
                "The database backup has no applied Goldi migration history.");
        }

        return new MigrationHistoryState(true, migrations);
    }

    private static string GetApplicationVersion()
    {
        Assembly assembly = typeof(DatabaseBackupService).Assembly;
        string? informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        return informationalVersion ??
            assembly.GetName().Version?.ToString() ??
            "unknown";
    }

    private static void TryDeleteTemporaryFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Do not expose file-system details from temporary cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Do not expose file-system details from temporary cleanup.
        }
        catch (System.Security.SecurityException)
        {
            // Do not expose file-system details from temporary cleanup.
        }
    }

    private sealed record BackupArtifactResult(
        string BackupPath,
        bool ManifestCreated,
        Exception? ManifestError,
        DateTime CreatedAtUtc,
        string? PendingMarkerPath);

    private sealed record MigrationHistoryState(
        bool IsAvailable,
        IReadOnlyList<DatabaseMigrationInfo> Migrations);
}

internal enum BackupFinalizationStage
{
    AfterPendingMarkerCreated,
    BeforeManifestTemporaryWrite,
    AfterDatabaseFinalized,
    BeforeManifestFinalization,
    AfterManifestFinalized,
    BeforePendingMarkerRemoval
}

public sealed class DatabaseBackupInProgressException : InvalidOperationException
{
    public DatabaseBackupInProgressException()
        : base("A database backup is already in progress.")
    {
    }
}

public sealed class DatabaseBackupMetadataException : IOException
{
    public DatabaseBackupMetadataException(
        string backupPath,
        Exception? innerException)
        : base("The database backup was created, but its compatibility manifest could not be finalized.", innerException)
    {
        BackupPath = backupPath;
    }

    public string BackupPath { get; }

    public string? PendingMarkerPath { get; init; }
}

public sealed class DatabaseBackupFinalizationException : IOException
{
    public DatabaseBackupFinalizationException(
        string backupPath,
        string pendingMarkerPath,
        Exception innerException)
        : base(
            "Backup finalization was interrupted. Preserve the pending marker and every named temporary or final artifact for review.",
            innerException)
    {
        BackupPath = backupPath;
        PendingMarkerPath = pendingMarkerPath;
    }

    public string BackupPath { get; }

    public string PendingMarkerPath { get; }
}

public sealed class DatabaseBackupAuditException : IOException
{
    public DatabaseBackupAuditException(
        string backupPath,
        bool manifestCreated,
        string? pendingMarkerPath,
        Exception innerException)
        : base("The database backup was created, but its audit entry could not be saved.", innerException)
    {
        BackupPath = backupPath;
        ManifestCreated = manifestCreated;
        PendingMarkerPath = pendingMarkerPath;
    }

    public string BackupPath { get; }

    public bool ManifestCreated { get; }

    public string? PendingMarkerPath { get; }
}
