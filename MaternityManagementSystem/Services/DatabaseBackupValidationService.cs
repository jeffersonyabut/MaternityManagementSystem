using System.IO;
using System.Diagnostics;
using System.Security;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Metadata;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;

namespace MaternityManagementSystem.Services;

/// <summary>
/// Inspects a Goldi backup package without applying migrations or changing its files.
/// </summary>
public sealed class DatabaseBackupValidationService
{
    private const int SupportedManifestFormatVersion = 1;
    private const string MigrationHistoryTable = "__EFMigrationsHistory";

    private static readonly JsonSerializerOptions ManifestJsonOptions =
        new(JsonSerializerDefaults.Web);

    private static readonly Regex MigrationIdPattern = new(
        @"^\d{14}_[A-Za-z0-9_]+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly AuthorizationService _authorizationService;
    private readonly DatabaseMaintenanceCoordinator _maintenanceCoordinator;
    private readonly DatabaseBackupValidationOptions _options;
    private readonly Func<string> _validationTempDirectoryFactory;

    public DatabaseBackupValidationService(
        AuthorizationService authorizationService,
        IDbContextFactory<ClinicDbContext>? contextFactory = null,
        DatabaseMaintenanceCoordinator? maintenanceCoordinator = null,
        DatabaseBackupValidationOptions? options = null)
        : this(
            authorizationService,
            contextFactory,
            maintenanceCoordinator,
            options,
            CreateValidationTempDirectory)
    {
    }

    internal DatabaseBackupValidationService(
        AuthorizationService authorizationService,
        IDbContextFactory<ClinicDbContext>? contextFactory,
        DatabaseMaintenanceCoordinator? maintenanceCoordinator,
        DatabaseBackupValidationOptions? options,
        Func<string> validationTempDirectoryFactory)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(validationTempDirectoryFactory);
        _authorizationService = authorizationService;
        _maintenanceCoordinator = maintenanceCoordinator ??
            DatabaseMaintenanceCoordinator.Shared;
        _options = options ?? new DatabaseBackupValidationOptions();
        _validationTempDirectoryFactory = validationTempDirectoryFactory;
        if (_options.MaximumBackupSizeBytes <= 0 ||
            _options.MaximumManifestSizeBytes <= 0 ||
            _options.ValidationTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
    }

    public async Task<DatabaseBackupValidationResult> ValidateAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();
        cancellationToken.ThrowIfCancellationRequested();
        using var operation = _maintenanceCoordinator.EnterOperation(
            "Backup package validation");

        return await ValidatePackageCoreAsync(backupPath, cancellationToken)
            .ConfigureAwait(false);
    }

    internal Task<DatabaseBackupValidationResult> ValidateUnderMaintenanceAsync(
        string backupPath,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(maintenance);
        if (!maintenance.BelongsTo(_maintenanceCoordinator))
        {
            throw new InvalidOperationException(
                "Backup validation during maintenance requires its owning maintenance lease.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ValidatePackageCoreAsync(backupPath, cancellationToken);
    }

    internal async Task<DatabaseBackupValidationResult> ValidateDatabaseUnderMaintenanceAsync(
        string databasePath,
        DatabaseBackupManifest manifest,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(maintenance);
        if (!maintenance.BelongsTo(_maintenanceCoordinator))
        {
            throw new InvalidOperationException(
                "Database verification requires the owning maintenance lease.");
        }

        string fullPath = Path.GetFullPath(databasePath);
        string fileName = Path.GetFileName(fullPath);
        if (!File.Exists(fullPath))
        {
            return Result(
                DatabaseBackupValidationStatus.BackupFileNotFound,
                "The database file could not be found for verification.",
                fileName);
        }

        if (new FileInfo(fullPath).Length > _options.MaximumBackupSizeBytes)
        {
            return Result(
                DatabaseBackupValidationStatus.BackupTooLarge,
                "The database exceeds Goldi's configured size limit.",
                fileName);
        }

        using var timeoutSource = new CancellationTokenSource(_options.ValidationTimeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            return await Task.Run(
                () => ValidateDatabase(
                    fullPath,
                    fileName,
                    manifest,
                    linkedSource.Token),
                linkedSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result(
                DatabaseBackupValidationStatus.ValidationTimedOut,
                "Database verification exceeded the configured time limit.",
                fileName);
        }
    }

    private async Task<DatabaseBackupValidationResult> ValidatePackageCoreAsync(
        string backupPath,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(_options.ValidationTimeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            return await ValidatePackageWithTokenAsync(
                backupPath,
                linkedSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result(
                DatabaseBackupValidationStatus.ValidationTimedOut,
                "Backup validation exceeded the configured time limit.",
                Path.GetFileName(backupPath));
        }
    }

    private async Task<DatabaseBackupValidationResult> ValidatePackageWithTokenAsync(
        string backupPath,
        CancellationToken cancellationToken)
    {

        string? backupFileName = null;
        try
        {
            if (string.IsNullOrWhiteSpace(backupPath))
            {
                return Result(
                    DatabaseBackupValidationStatus.InvalidFileType,
                    "Select a Goldi .db backup file.");
            }

            string fullBackupPath = Path.GetFullPath(backupPath);
            backupFileName = Path.GetFileName(fullBackupPath);

            if (!string.Equals(
                    Path.GetExtension(fullBackupPath),
                    ".db",
                    StringComparison.OrdinalIgnoreCase))
            {
                return Result(
                    DatabaseBackupValidationStatus.InvalidFileType,
                    "The selected file must use the .db backup extension.",
                    backupFileName);
            }

            string pendingFinalizationPath =
                DatabaseBackupService.GetPendingFinalizationPath(fullBackupPath);
            if (File.Exists(pendingFinalizationPath))
            {
                return Result(
                    DatabaseBackupValidationStatus.IncompleteBackupPackage,
                    "This backup has a pending finalization marker. Preserve the database, manifest, marker, and named temporary files for review; it is not a usable restore point.",
                    backupFileName);
            }

            if (!File.Exists(fullBackupPath))
            {
                return Result(
                    DatabaseBackupValidationStatus.BackupFileNotFound,
                    "The selected backup file could not be found.",
                    backupFileName);
            }

            string? sidecar = FindSqliteSidecar(fullBackupPath);
            if (sidecar is not null)
            {
                return Result(
                    DatabaseBackupValidationStatus.IncompleteBackupPackage,
                    $"The selected backup has an adjacent SQLite sidecar file ('{sidecar}'). Preserve the package and select a standalone database backup.",
                    backupFileName);
            }

            if (new FileInfo(fullBackupPath).Length > _options.MaximumBackupSizeBytes)
            {
                return Result(
                    DatabaseBackupValidationStatus.BackupTooLarge,
                    "The selected backup exceeds Goldi's configured size limit.",
                    backupFileName);
            }

            using (var backupProbe = new FileStream(
                       fullBackupPath,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.Read))
            {
                if (backupProbe.Length == 0)
                {
                    return Result(
                        DatabaseBackupValidationStatus.EmptyBackupFile,
                        "The selected backup file is empty.",
                        backupFileName);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            string manifestPath = DatabaseBackupService.GetManifestPath(fullBackupPath);
            if (!File.Exists(manifestPath))
            {
                return Result(
                    DatabaseBackupValidationStatus.MissingManifest,
                    "The backup manifest is missing. This package cannot be verified for restore.",
                    backupFileName);
            }

            if (new FileInfo(manifestPath).Length > _options.MaximumManifestSizeBytes)
            {
                return Result(
                    DatabaseBackupValidationStatus.ManifestTooLarge,
                    "The backup manifest exceeds Goldi's configured size limit.",
                    backupFileName);
            }

            DatabaseBackupManifest? manifest;
            try
            {
                await using var manifestStream = new FileStream(
                    manifestPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize: 4096,
                    useAsync: true);
                manifest = await JsonSerializer.DeserializeAsync<DatabaseBackupManifest>(
                    manifestStream,
                    ManifestJsonOptions,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Result(
                    DatabaseBackupValidationStatus.MalformedManifest,
                    "The backup manifest is not valid JSON or does not match the supported manifest structure.",
                    backupFileName);
            }

            if (manifest is null)
            {
                return Result(
                    DatabaseBackupValidationStatus.MalformedManifest,
                    "The backup manifest is empty or invalid.",
                    backupFileName);
            }

            DatabaseBackupValidationResult? manifestResult =
                ValidateManifest(manifest, backupFileName);
            if (manifestResult is not null)
            {
                return manifestResult;
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(
                () => ValidateDatabase(
                    fullBackupPath,
                    backupFileName,
                    manifest,
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (FileNotFoundException)
        {
            return Result(
                DatabaseBackupValidationStatus.BackupFileNotFound,
                "The selected backup file or manifest could not be found.",
                backupFileName);
        }
        catch (UnauthorizedAccessException)
        {
            return Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not read the selected backup package. Check file permissions.",
                backupFileName);
        }
        catch (SecurityException)
        {
            return Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not access the selected backup package.",
                backupFileName);
        }
        catch (IOException)
        {
            return Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not read the selected backup package.",
                backupFileName);
        }
        catch (ArgumentException)
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidFileType,
                "The selected backup path is invalid.",
                backupFileName);
        }
        catch (NotSupportedException)
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidFileType,
                "The selected backup path is not supported.",
                backupFileName);
        }
    }

    private DatabaseBackupValidationResult? ValidateManifest(
        DatabaseBackupManifest manifest,
        string backupFileName)
    {
        if (manifest.FormatVersion != SupportedManifestFormatVersion)
        {
            return Result(
                DatabaseBackupValidationStatus.UnsupportedBackupFormat,
                "This backup manifest format is not supported by this Goldi version.",
                backupFileName);
        }

        if (!string.Equals(manifest.Product, "Goldi", StringComparison.Ordinal) ||
            !string.Equals(manifest.DatabaseProvider, "SQLite", StringComparison.Ordinal))
        {
            return Result(
                DatabaseBackupValidationStatus.IncompatibleDatabaseVersion,
                "The backup package was not created for a compatible Goldi SQLite database.",
                backupFileName);
        }

        if (!string.Equals(
                manifest.BackupFileName,
                backupFileName,
                StringComparison.Ordinal))
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidManifest,
                "The backup manifest does not belong to the selected database file.",
                backupFileName);
        }

        if (string.IsNullOrWhiteSpace(manifest.ApplicationVersion) ||
            manifest.BackupCreatedAtUtc == default ||
            manifest.BackupCreatedAtUtc.Kind != DateTimeKind.Utc ||
            !manifest.MigrationHistoryAvailable ||
            manifest.AppliedMigrations is null ||
            manifest.AppliedMigrations.Count == 0)
        {
            return Result(
                DatabaseBackupValidationStatus.IncompleteBackupPackage,
                "The backup manifest is missing required package metadata.",
                backupFileName);
        }

        if (manifest.AppliedMigrations.Any(migration =>
                migration is null ||
                string.IsNullOrWhiteSpace(migration.MigrationId) ||
                !MigrationIdPattern.IsMatch(migration.MigrationId) ||
                string.IsNullOrWhiteSpace(migration.ProductVersion)) ||
            manifest.AppliedMigrations
                .Select(migration => migration.MigrationId)
                .Distinct(StringComparer.Ordinal)
                .Count() != manifest.AppliedMigrations.Count)
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidManifest,
                "The backup manifest contains invalid migration metadata.",
                backupFileName);
        }

        return null;
    }

    private DatabaseBackupValidationResult ValidateDatabase(
        string backupPath,
        string backupFileName,
        DatabaseBackupManifest manifest,
        CancellationToken cancellationToken)
    {
        string? temporaryDirectory = null;
        HashSet<string>? preExistingValidationArtifacts = null;
        DatabaseBackupValidationResult? result = null;
        Exception? cleanupFailure = null;

        try
        {
            temporaryDirectory = _validationTempDirectoryFactory();
            if (!Directory.Exists(temporaryDirectory))
            {
                throw new IOException(
                    "The temporary validation directory could not be created.");
            }

            temporaryDirectory = Path.GetFullPath(temporaryDirectory);
            string[] validationArtifactPaths = GetValidationArtifactPaths(temporaryDirectory);
            preExistingValidationArtifacts = new HashSet<string>(
                validationArtifactPaths.Where(File.Exists),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            if (preExistingValidationArtifacts.Count > 0)
            {
                throw new IOException(
                    "A validation temporary file already exists; existing files were preserved.");
            }

            string validationCopyPath = Path.Combine(
                temporaryDirectory,
                "validation-copy.db");
            CopyDatabaseForValidation(
                backupPath,
                validationCopyPath,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            result = ValidateDatabaseFile(
                validationCopyPath,
                backupFileName,
                manifest,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            result = Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not create or read an isolated temporary copy of the selected database.",
                backupFileName);
            Trace.TraceWarning(
                "Backup validation could not prepare an isolated copy: {0}",
                exception);
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                try
                {
                    // ValidateDatabaseFile disposes its SQLite connection first.
                    // Remove only this operation's known database files; leave
                    // unrelated files untouched and delete the directory only
                    // when it is empty.
                    CleanupValidationTempArtifacts(
                        temporaryDirectory,
                        preExistingValidationArtifacts ?? new HashSet<string>());
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or SecurityException)
                {
                    cleanupFailure = exception;
                    Trace.TraceError(
                        "Temporary backup validation files could not be removed: {0}",
                        exception);
                }
            }
        }

        if (cleanupFailure is not null)
        {
            Trace.TraceError(
                "Temporary backup validation files could not be removed: {0}",
                cleanupFailure);
            string cleanupMessage =
                " Temporary validation files could not be removed; review the system temporary directory.";
            result = result is { IsEligible: true }
                ? new DatabaseBackupValidationResult(
                    DatabaseBackupValidationStatus.FileAccessFailure,
                    "The backup passed validation, but Goldi could not remove the isolated temporary copy." + cleanupMessage,
                    backupFileName,
                    null,
                    null,
                    null)
                : result! with { Message = result!.Message + cleanupMessage };
        }

        return result!;
    }

    private static string[] GetValidationArtifactPaths(string directory)
    {
        string databasePath = Path.Combine(directory, "validation-copy.db");
        return
        [
            databasePath,
            databasePath + "-wal",
            databasePath + "-shm",
            databasePath + "-journal"
        ];
    }

    private static void CleanupValidationTempArtifacts(
        string directory,
        IReadOnlySet<string> preExistingArtifacts)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        string fullDirectory = Path.GetFullPath(directory);
        string tempRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        string? parent = Path.GetDirectoryName(fullDirectory);
        if (parent is null || !string.Equals(
                Path.TrimEndingDirectorySeparator(parent),
                tempRoot,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            (File.GetAttributes(fullDirectory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(
                "The temporary validation directory is outside the expected temporary location.");
        }

        foreach (string artifactPath in GetValidationArtifactPaths(fullDirectory))
        {
            if (!preExistingArtifacts.Contains(artifactPath) && File.Exists(artifactPath))
            {
                File.Delete(artifactPath);
            }
        }

        Directory.Delete(fullDirectory, recursive: false);
    }

    private static void CopyDatabaseForValidation(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1024 * 1024,
            FileOptions.SequentialScan);
        using var destination = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1024 * 1024,
            FileOptions.WriteThrough);
        byte[] buffer = new byte[1024 * 1024];
        int bytesRead;
        while ((bytesRead = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, bytesRead);
        }

        cancellationToken.ThrowIfCancellationRequested();
        destination.Flush(flushToDisk: true);
    }

    private DatabaseBackupValidationResult ValidateDatabaseFile(
        string backupPath,
        string backupFileName,
        DatabaseBackupManifest manifest,
        CancellationToken cancellationToken)
    {
        try
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder
                {
                    DataSource = backupPath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                }.ToString());
            connection.Open();

            // ExecuteReader/Read are synchronous in Microsoft.Data.Sqlite. Its
            // SqliteCommand.Cancel() is intentionally a no-op, so interrupt the
            // exact native SQLite connection when the caller deadline expires.
            // SQLite's sqlite3_interrupt() is safe to call from another thread
            // and causes the currently running SQLite operation to abort.
            using CancellationTokenRegistration interruptRegistration =
                RegisterSqliteInterrupt(connection, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            DatabaseBackupValidationResult? sqliteResult =
                ValidateSqliteIntegrity(connection, backupFileName);
            if (sqliteResult is not null)
            {
                return sqliteResult;
            }

            DatabaseBackupValidationResult? schemaResult =
                ValidateMigrationState(
                    connection,
                    manifest,
                    backupFileName,
                    cancellationToken);
            if (schemaResult is not null)
            {
                return schemaResult;
            }

            return new DatabaseBackupValidationResult(
                DatabaseBackupValidationStatus.Eligible,
                "The backup package passed integrity, structure, manifest, and migration compatibility checks.",
                backupFileName,
                manifest.BackupCreatedAtUtc.ToString("O"),
                manifest.ApplicationVersion,
                manifest.AppliedMigrations.Count);
        }
        catch (SqliteException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 26)
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidSqliteDatabase,
                "The selected file is not a readable, valid SQLite database.",
                backupFileName);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 11)
        {
            return Result(
                DatabaseBackupValidationStatus.DatabaseIntegrityFailure,
                "The SQLite database is corrupted and failed validation.",
                backupFileName);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 14)
        {
            return Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not read the selected backup database. Check file permissions or whether it is in use.",
                backupFileName);
        }
        catch (SqliteException)
        {
            return Result(
                DatabaseBackupValidationStatus.MissingGoldiStructure,
                "The SQLite database is missing or has malformed Goldi database structures.",
                backupFileName);
        }
        catch (IOException)
        {
            return Result(
                DatabaseBackupValidationStatus.FileAccessFailure,
                "Goldi could not read the selected backup database.",
                backupFileName);
        }
    }

    internal static string? FindSqliteSidecar(string databasePath)
    {
        foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (File.Exists(databasePath + suffix))
            {
                return suffix;
            }
        }

        return null;
    }

    private static string CreateValidationTempDirectory()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            $"GoldiBackupValidation_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    internal static CancellationTokenRegistration RegisterSqliteInterrupt(
        SqliteConnection connection,
        CancellationToken cancellationToken) =>
        cancellationToken.Register(
            static state =>
            {
                var handle = (SQLitePCL.sqlite3)state!;
                SQLitePCL.raw.sqlite3_interrupt(handle);
            },
            connection.Handle);

    private DatabaseBackupValidationResult? ValidateSqliteIntegrity(
        SqliteConnection connection,
        string backupFileName)
    {
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check;";
            using var reader = command.ExecuteReader();
            if (!reader.Read() ||
                !string.Equals(reader.GetString(0), "ok", StringComparison.OrdinalIgnoreCase) ||
                reader.Read())
            {
                return Result(
                    DatabaseBackupValidationStatus.DatabaseIntegrityFailure,
                    "The SQLite database failed its integrity check.",
                    backupFileName);
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_key_check;";
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return Result(
                    DatabaseBackupValidationStatus.ForeignKeyIntegrityFailure,
                    "The SQLite database contains foreign-key violations.",
                    backupFileName);
            }
        }

        return null;
    }

    private DatabaseBackupValidationResult? ValidateMigrationState(
        SqliteConnection connection,
        DatabaseBackupManifest manifest,
        string backupFileName,
        CancellationToken cancellationToken)
    {
        var databaseMigrations = new List<DatabaseMigrationInfo>();
        var tables = new HashSet<string>(StringComparer.Ordinal);

        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        if (!tables.Contains(MigrationHistoryTable))
        {
            return Result(
                DatabaseBackupValidationStatus.MissingGoldiStructure,
                "The SQLite database does not contain Goldi migration history.",
                backupFileName);
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                databaseMigrations.Add(new DatabaseMigrationInfo(
                    reader.GetString(0),
                    reader.GetString(1)));
            }
        }

        if (databaseMigrations.Count == 0 ||
            databaseMigrations.Any(migration =>
                string.IsNullOrWhiteSpace(migration.MigrationId) ||
                !MigrationIdPattern.IsMatch(migration.MigrationId) ||
                string.IsNullOrWhiteSpace(migration.ProductVersion)) ||
            databaseMigrations.Select(migration => migration.MigrationId)
                .Distinct(StringComparer.Ordinal).Count() != databaseMigrations.Count)
        {
            return Result(
                DatabaseBackupValidationStatus.IncompatibleMigrationState,
                "The database migration history is empty, malformed, or duplicated.",
                backupFileName);
        }

        if (!databaseMigrations.SequenceEqual(
                manifest.AppliedMigrations,
                DatabaseMigrationComparer.Instance))
        {
            return Result(
                DatabaseBackupValidationStatus.InvalidManifest,
                "The manifest migration metadata does not match the selected database.",
                backupFileName);
        }

        var metadataOptions = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite("Data Source=:memory:;Pooling=False")
            .Options;
        using ClinicDbContext context = new(metadataOptions);
        IMigrationsAssembly migrationsAssembly =
            context.GetService<IMigrationsAssembly>();
        string[] installedMigrationIds = migrationsAssembly.Migrations.Keys.ToArray();

        if (databaseMigrations.Count > installedMigrationIds.Length)
        {
            return Result(
                DatabaseBackupValidationStatus.IncompatibleMigrationState,
                "The backup was created from a newer or unrecognized Goldi migration state.",
                backupFileName);
        }

        for (int index = 0; index < databaseMigrations.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(
                    databaseMigrations[index].MigrationId,
                    installedMigrationIds[index],
                    StringComparison.Ordinal))
            {
                return Result(
                    DatabaseBackupValidationStatus.IncompatibleMigrationState,
                    "The backup migration history is not a supported sequence of installed Goldi migrations.",
                    backupFileName);
            }
        }

        string activeProvider = context.Database.ProviderName ?? "";
        Migration installedStateMigration = migrationsAssembly.CreateMigration(
            migrationsAssembly.Migrations[databaseMigrations[^1].MigrationId],
            activeProvider);
        if (!HasExpectedGoldiStructure(
                connection,
                installedStateMigration.TargetModel,
                tables))
        {
            return Result(
                DatabaseBackupValidationStatus.MissingGoldiStructure,
                "The database is missing or has malformed tables, columns, or indexes required by its recorded Goldi migration state.",
                backupFileName);
        }

        return null;
    }

    private static bool HasExpectedGoldiStructure(
        SqliteConnection connection,
        Microsoft.EntityFrameworkCore.Metadata.IModel model,
        HashSet<string> actualTables)
    {
        if (!actualTables.Contains(MigrationHistoryTable) ||
            !HasColumns(
                connection,
                MigrationHistoryTable,
                ["MigrationId", "ProductVersion"]))
        {
            return false;
        }

        foreach (IEntityType entityType in model.GetEntityTypes())
        {
            string? tableName = entityType.GetTableName();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                continue;
            }

            if (!actualTables.Contains(tableName))
            {
                return false;
            }

            StoreObjectIdentifier storeObject = StoreObjectIdentifier.Table(
                tableName,
                entityType.GetSchema());
            string[] expectedColumns = entityType.GetProperties()
                .Select(property => property.GetColumnName(storeObject))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (!HasColumns(connection, tableName, expectedColumns))
            {
                return false;
            }

            var expectedIndexes = entityType.GetIndexes()
                .Select(index => new
                {
                    Name = index.GetDatabaseName(storeObject),
                    index.IsUnique,
                    Columns = index.Properties
                        .Select(property => property.GetColumnName(storeObject))
                        .ToArray()
                })
                .Where(index => !string.IsNullOrWhiteSpace(index.Name))
                .ToArray();
            if (expectedIndexes.Length > 0)
            {
                var actualIndexes = ReadIndexes(connection, tableName);
                if (expectedIndexes.Any(expected =>
                        !actualIndexes.TryGetValue(
                            expected.Name!,
                            out DatabaseIndexInfo? actualIndex) ||
                        actualIndex.IsUnique != expected.IsUnique ||
                        expected.Columns.Any(column => column is null) ||
                        !actualIndex.Columns.SequenceEqual(
                            expected.Columns.Select(column => column!),
                            StringComparer.Ordinal)))
                {
                    return false;
                }
            }

            foreach (IForeignKey foreignKey in entityType.GetForeignKeys())
            {
                string? principalTable = foreignKey.PrincipalEntityType.GetTableName();
                if (string.IsNullOrWhiteSpace(principalTable))
                {
                    continue;
                }

                StoreObjectIdentifier principalStoreObject = StoreObjectIdentifier.Table(
                    principalTable,
                    foreignKey.PrincipalEntityType.GetSchema());
                string[] dependentColumns = foreignKey.Properties
                    .Select(property => property.GetColumnName(storeObject))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .ToArray();
                string[] principalColumns = foreignKey.PrincipalKey.Properties
                    .Select(property => property.GetColumnName(principalStoreObject))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .ToArray();

                if (dependentColumns.Length == 0 ||
                    dependentColumns.Length != principalColumns.Length ||
                    !HasForeignKey(
                        connection,
                        tableName,
                        principalTable,
                        dependentColumns,
                        principalColumns))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool HasColumns(
        SqliteConnection connection,
        string tableName,
        IEnumerable<string> expectedColumns)
    {
        string quotedTableName = tableName.Replace("\"", "\"\"", StringComparison.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{quotedTableName}\");";
        using var reader = command.ExecuteReader();
        var actualColumns = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            actualColumns.Add(reader.GetString(1));
        }

        return expectedColumns.All(actualColumns.Contains);
    }

    private static Dictionary<string, DatabaseIndexInfo> ReadIndexes(
        SqliteConnection connection,
        string tableName)
    {
        string quotedTableName = tableName.Replace("\"", "\"\"", StringComparison.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA index_list(\"{quotedTableName}\");";
        using var reader = command.ExecuteReader();
        var indexHeaders = new Dictionary<string, bool>(StringComparer.Ordinal);
        while (reader.Read())
        {
            indexHeaders[reader.GetString(1)] = reader.GetInt64(2) != 0;
        }

        var indexes = new Dictionary<string, DatabaseIndexInfo>(StringComparer.Ordinal);
        foreach ((string indexName, bool isUnique) in indexHeaders)
        {
            string quotedIndexName = indexName.Replace("\"", "\"\"", StringComparison.Ordinal);
            using var indexCommand = connection.CreateCommand();
            indexCommand.CommandText = $"PRAGMA index_info(\"{quotedIndexName}\");";
            using var indexReader = indexCommand.ExecuteReader();
            var columns = new List<string>();
            while (indexReader.Read())
            {
                if (!indexReader.IsDBNull(2))
                {
                    columns.Add(indexReader.GetString(2));
                }
            }

            indexes[indexName] = new DatabaseIndexInfo(isUnique, columns);
        }

        return indexes;
    }

    private static bool HasForeignKey(
        SqliteConnection connection,
        string tableName,
        string principalTable,
        IReadOnlyList<string> dependentColumns,
        IReadOnlyList<string> principalColumns)
    {
        string quotedTableName = tableName.Replace("\"", "\"\"", StringComparison.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA foreign_key_list(\"{quotedTableName}\");";
        using var reader = command.ExecuteReader();
        var foundForeignKeys = new Dictionary<
            int,
            SortedDictionary<int, (string From, string To)>>();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(2), principalTable, StringComparison.Ordinal))
            {
                int foreignKeyId = reader.GetInt32(0);
                if (!foundForeignKeys.TryGetValue(foreignKeyId, out var columns))
                {
                    columns = new SortedDictionary<int, (string From, string To)>();
                    foundForeignKeys.Add(foreignKeyId, columns);
                }

                columns[reader.GetInt32(1)] = (
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    reader.IsDBNull(4) ? string.Empty : reader.GetString(4));
            }
        }

        foreach (SortedDictionary<int, (string From, string To)> foreignKey in foundForeignKeys.Values)
        {
            var ordered = foreignKey.Values.ToArray();
            if (ordered.Length == dependentColumns.Count &&
                ordered.Select(pair => pair.From).SequenceEqual(dependentColumns, StringComparer.Ordinal) &&
                ordered.Select(pair => pair.To).SequenceEqual(principalColumns, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record DatabaseIndexInfo(
        bool IsUnique,
        IReadOnlyList<string> Columns);

    private static DatabaseBackupValidationResult Result(
        DatabaseBackupValidationStatus status,
        string message,
        string? backupFileName = null) =>
        new(status, message, backupFileName, null, null, null);

    private sealed class DatabaseMigrationComparer
        : IEqualityComparer<DatabaseMigrationInfo>
    {
        public static DatabaseMigrationComparer Instance { get; } = new();

        public bool Equals(DatabaseMigrationInfo? x, DatabaseMigrationInfo? y) =>
            x is not null && y is not null &&
            string.Equals(x.MigrationId, y.MigrationId, StringComparison.Ordinal) &&
            string.Equals(x.ProductVersion, y.ProductVersion, StringComparison.Ordinal);

        public int GetHashCode(DatabaseMigrationInfo obj) =>
            HashCode.Combine(obj.MigrationId, obj.ProductVersion);
    }
}
