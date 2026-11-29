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
    private readonly SemaphoreSlim _backupGate = new(1, 1);

    public DatabaseBackupService(
        AuthorizationService authorizationService)
        : this(authorizationService, null)
    {
    }

    public DatabaseBackupService(
        AuthorizationService authorizationService,
        IDbContextFactory<ClinicDbContext>? contextFactory)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);

        _authorizationService = authorizationService;
        _contextFactory = contextFactory;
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
                    exception);
            }

            if (!artifact.ManifestCreated)
            {
                throw new DatabaseBackupMetadataException(
                    artifact.BackupPath,
                    artifact.ManifestError);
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

    private BackupArtifactResult CreateBackupFiles(
        string destinationDirectory,
        CancellationToken cancellationToken)
    {
        string? temporaryBackupPath = null;
        string? temporaryManifestPath = null;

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
            string fileName = $"Golddie_Backup_{timestamp}_{backupId}.db";
            string finalBackupPath = Path.Combine(
                fullDestinationDirectory,
                fileName);
            string finalManifestPath = GetManifestPath(finalBackupPath);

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
            bool manifestCreated = false;
            Exception? manifestError = null;

            try
            {
                string manifestJson = JsonSerializer.Serialize(
                    manifest,
                    ManifestJsonOptions);
                File.WriteAllText(temporaryManifestPath, manifestJson);
            }
            catch (Exception exception)
            {
                manifestError = exception;
                TryDeleteTemporaryFile(temporaryManifestPath);
                temporaryManifestPath = null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryBackupPath, finalBackupPath);
            temporaryBackupPath = null;

            if (temporaryManifestPath is not null)
            {
                try
                {
                    File.Move(temporaryManifestPath, finalManifestPath);
                    temporaryManifestPath = null;
                    manifestCreated = true;
                }
                catch (Exception exception)
                {
                    manifestError = exception;
                }
            }

            return new BackupArtifactResult(
                finalBackupPath,
                manifestCreated,
                manifestError,
                createdAtUtc);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new IOException(BackupFailureMessage, exception);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryBackupPath);
            TryDeleteTemporaryFile(temporaryManifestPath);
        }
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
                : $"Created database backup '{Path.GetFileName(artifact.BackupPath)}'. Outcome: SuccessWithMetadataWarning.",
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
        DateTime CreatedAtUtc);

    private sealed record MigrationHistoryState(
        bool IsAvailable,
        IReadOnlyList<DatabaseMigrationInfo> Migrations);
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
}

public sealed class DatabaseBackupAuditException : IOException
{
    public DatabaseBackupAuditException(
        string backupPath,
        bool manifestCreated,
        Exception innerException)
        : base("The database backup was created, but its audit entry could not be saved.", innerException)
    {
        BackupPath = backupPath;
        ManifestCreated = manifestCreated;
    }

    public string BackupPath { get; }

    public bool ManifestCreated { get; }
}
