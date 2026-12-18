using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class DatabaseBackupValidationServiceTests
{
    [Fact]
    public async Task ValidateAsync_WhenDeadlineExpires_InterruptsActiveSqliteStatement()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        connection.Open();
        var enteredProgressHandler = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var progressHandler = new SQLitePCL.delegate_progress(_ =>
        {
            enteredProgressHandler.TrySetResult();
            return 0;
        });
        SQLitePCL.raw.sqlite3_progress_handler(
            connection.Handle,
            1,
            progressHandler,
            null);
        using var deadline = new CancellationTokenSource();
        using var interrupt = DatabaseBackupValidationService.RegisterSqliteInterrupt(
            connection,
            deadline.Token);

        Task<SqliteException> query = Task.Run(async () =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "WITH RECURSIVE values_to_sum(value) AS (SELECT 1 UNION ALL SELECT value + 1 FROM values_to_sum WHERE value < 1000000000) SELECT sum(value) FROM values_to_sum;";
            SqliteException exception = await Assert.ThrowsAsync<SqliteException>(
                () => command.ExecuteScalarAsync());
            return exception;
        });

        await enteredProgressHandler.Task.WaitAsync(TimeSpan.FromSeconds(5));
        deadline.Cancel();

        SqliteException interrupted = await query.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(9, interrupted.SqliteErrorCode);
        SQLitePCL.raw.sqlite3_progress_handler(connection.Handle, 0, null!, null);
    }

    [Fact]
    public async Task ValidateAsync_WhenConfiguredDeadlineExpires_ReturnsTimeoutAndReleasesFile()
    {
        using var package = await BackupPackage.CreateAsync();
        await using var validator = await CreateValidatorAsync(
            new DatabaseBackupValidationOptions { ValidationTimeout = TimeSpan.FromTicks(1) });

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.ValidationTimedOut, result.Status);
        using var exclusiveAccess = new FileStream(
            package.BackupPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
    }

    [Fact]
    public async Task ValidateAsync_BackupSizeLimitHonorsBelowAtAndAboveBoundaries()
    {
        using var package = await BackupPackage.CreateAsync();
        long size = new FileInfo(package.BackupPath).Length;

        await using (var below = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumBackupSizeBytes = size - 1 }))
        {
            Assert.Equal(DatabaseBackupValidationStatus.BackupTooLarge,
                (await below.ValidateAsync(package.BackupPath)).Status);
        }

        await using (var at = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumBackupSizeBytes = size }))
        {
            Assert.True((await at.ValidateAsync(package.BackupPath)).IsEligible);
        }

        await using (var above = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumBackupSizeBytes = size + 1 }))
        {
            Assert.True((await above.ValidateAsync(package.BackupPath)).IsEligible);
        }
    }

    [Fact]
    public async Task ValidateAsync_ManifestSizeLimitHonorsBelowAtAndAboveBoundaries()
    {
        using var package = await BackupPackage.CreateAsync();
        long size = new FileInfo(package.ManifestPath).Length;

        await using (var below = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumManifestSizeBytes = size - 1 }))
        {
            Assert.Equal(DatabaseBackupValidationStatus.ManifestTooLarge,
                (await below.ValidateAsync(package.BackupPath)).Status);
        }

        await using (var at = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumManifestSizeBytes = size }))
        {
            Assert.True((await at.ValidateAsync(package.BackupPath)).IsEligible);
        }

        await using (var above = await CreateValidatorAsync(
                         new DatabaseBackupValidationOptions { MaximumManifestSizeBytes = size + 1 }))
        {
            Assert.True((await above.ValidateAsync(package.BackupPath)).IsEligible);
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenPackageIsValid_ReturnsEligible()
    {
        using var package = await BackupPackage.CreateAsync();
        await using var validator = await CreateValidatorAsync();

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.Eligible, result.Status);
        Assert.True(result.IsEligible);
        Assert.Equal(Path.GetFileName(package.BackupPath), result.BackupFileName);
        Assert.True(result.AppliedMigrationCount > 0);
    }

    [Fact]
    public async Task ValidateAsync_WhenBackupIsMissing_ReturnsNotFound()
    {
        using var package = await BackupPackage.CreateAsync();
        File.Delete(package.BackupPath);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.BackupFileNotFound, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenBackupIsEmpty_ReturnsEmptyFile()
    {
        using var package = await BackupPackage.CreateAsync();
        await File.WriteAllBytesAsync(package.BackupPath, []);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.EmptyBackupFile, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestIsMissing_ReturnsMissingManifest()
    {
        using var package = await BackupPackage.CreateAsync();
        File.Delete(package.ManifestPath);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MissingManifest, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestIsMalformed_ReturnsMalformedManifest()
    {
        using var package = await BackupPackage.CreateAsync();
        await File.WriteAllTextAsync(package.ManifestPath, "{ not json }");
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MalformedManifest, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestNamesAnotherBackup_ReturnsInvalidManifest()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.WriteManifestAsync(manifest => manifest with
        {
            BackupFileName = "another-backup.db"
        });
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.InvalidManifest, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestOmitsRequiredMetadata_ReturnsIncompletePackage()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.WriteManifestAsync(manifest => manifest with
        {
            MigrationHistoryAvailable = false
        });
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.IncompleteBackupPackage, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenFileExtensionIsUnsupported_ReturnsInvalidFileType()
    {
        using var package = await BackupPackage.CreateAsync();
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.ManifestPath);

        Assert.Equal(DatabaseBackupValidationStatus.InvalidFileType, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestNamesAnotherProvider_ReturnsIncompatibleDatabaseVersion()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.WriteManifestAsync(manifest => manifest with
        {
            DatabaseProvider = "OtherProvider"
        });
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.IncompatibleDatabaseVersion, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestMigrationMetadataDiffersFromDatabase_RejectsPackage()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.WriteManifestAsync(manifest => manifest with
        {
            AppliedMigrations = manifest.AppliedMigrations
                .Select((migration, index) => index == 0
                    ? migration with { ProductVersion = "9.0.0" }
                    : migration)
                .ToArray()
        });
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.InvalidManifest, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenFileIsNotSqlite_ReturnsInvalidSqlite()
    {
        using var package = await BackupPackage.CreateAsync();
        await File.WriteAllTextAsync(package.BackupPath, "synthetic non-SQLite content");
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.InvalidSqliteDatabase, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenDatabasePageIsCorrupt_ReturnsIntegrityFailure()
    {
        using var package = await BackupPackage.CreateAsync();
        byte[] bytes = await File.ReadAllBytesAsync(package.BackupPath);
        Assert.True(bytes.Length > 100);
        bytes[100] = 0xFF;
        await File.WriteAllBytesAsync(package.BackupPath, bytes);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.DatabaseIntegrityFailure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenForeignKeyViolationExists_ReturnsForeignKeyFailure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = package.BackupPath,
                             Pooling = false
                         }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "PRAGMA foreign_keys=OFF; " +
                "CREATE TABLE TestParent (Id INTEGER PRIMARY KEY); " +
                "CREATE TABLE TestChild (Id INTEGER PRIMARY KEY, ParentId INTEGER NOT NULL REFERENCES TestParent(Id)); " +
                "INSERT INTO TestChild (Id, ParentId) VALUES (1, 999);";
            await command.ExecuteNonQueryAsync();
        }
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.ForeignKeyIntegrityFailure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenGoldiMigrationHistoryIsMissing_ReturnsMissingStructure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using (var connection = await OpenPackageConnectionAsync(package))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE __EFMigrationsHistory;";
            await command.ExecuteNonQueryAsync();
        }
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MissingGoldiStructure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenRecordedMigrationTablesAreMissing_ReturnsMissingStructure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using (var connection = await OpenPackageConnectionAsync(package))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE Patients;";
            await command.ExecuteNonQueryAsync();
        }
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MissingGoldiStructure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenExpectedColumnIsMissing_ReturnsMissingStructure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using (var connection = await OpenPackageConnectionAsync(package))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE Patients DROP COLUMN MiddleName;";
            await command.ExecuteNonQueryAsync();
        }
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MissingGoldiStructure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenExpectedIndexIsMissing_ReturnsMissingStructure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using (var connection = await OpenPackageConnectionAsync(package))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP INDEX IX_Patients_PatientNumber;";
            await command.ExecuteNonQueryAsync();
        }
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.MissingGoldiStructure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenOlderInstalledMigrationPrefixIsPresent_ReturnsEligible()
    {
        using var package = await BackupPackage.CreateAsync(olderMigrationOnly: true);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.Eligible, result.Status);
        Assert.Equal(1, result.AppliedMigrationCount);
    }

    [Fact]
    public async Task ValidateAsync_WhenFutureMigrationIsRecorded_RejectsState()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.AppendMigrationAsync("99999999999999_FutureMigration");
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.IncompatibleMigrationState, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenMigrationIdentifierIsMalformed_RejectsManifest()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.ReplaceMigrationAsync(0, "not-a-migration-id");
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.InvalidManifest, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenDatabaseIsInUse_ReturnsFileAccessFailure()
    {
        using var package = await BackupPackage.CreateAsync();
        await using var fileLock = new FileStream(
            package.BackupPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.FileAccessFailure, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_DoesNotModifyBackupOrManifest()
    {
        using var package = await BackupPackage.CreateAsync();
        byte[] databaseHash = SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath));
        byte[] manifestHash = SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath));
        await using var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.True(result.IsEligible);
        Assert.Equal(databaseHash, SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath)));
        Assert.Equal(manifestHash, SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath)));
    }

    [Fact]
    public async Task ValidateAsync_DoesNotCreateSidecarsBesideBackup()
    {
        using var package = await BackupPackage.CreateAsync();
        string[] sidecarPaths = GetSidecarPaths(package.BackupPath);
        Assert.All(sidecarPaths, path => Assert.False(File.Exists(path)));
        byte[] databaseHash = SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath));
        byte[] manifestHash = SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath));
        await using var validator = await CreateValidatorAsync();

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.True(result.IsEligible);
        Assert.All(sidecarPaths, path => Assert.False(File.Exists(path)));
        Assert.Equal(databaseHash, SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath)));
        Assert.Equal(manifestHash, SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath)));
    }

    [Fact]
    public async Task ValidateAsync_PendingFinalizationMarkerRejectsPackageAndPreservesFiles()
    {
        using var package = await BackupPackage.CreateAsync();
        string markerPath = DatabaseBackupService.GetPendingFinalizationPath(package.BackupPath);
        byte[] marker = System.Text.Encoding.UTF8.GetBytes("synthetic interrupted package finalization");
        await File.WriteAllBytesAsync(markerPath, marker);
        byte[] databaseHash = SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath));
        byte[] manifestHash = SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath));
        await using var validator = await CreateValidatorAsync();

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.IncompleteBackupPackage, result.Status);
        Assert.Contains("pending finalization", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(databaseHash, SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath)));
        Assert.Equal(manifestHash, SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath)));
        Assert.Equal(marker, await File.ReadAllBytesAsync(markerPath));
    }

    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public async Task ValidateAsync_PreExistingSidecarsAreRejectedAndPreserved(string suffix)
    {
        using var package = await BackupPackage.CreateAsync();
        string sidecarPath = package.BackupPath + suffix;
        byte[] sidecarBytes = [0x47, 0x4f, 0x4c, 0x44, 0x49];
        await File.WriteAllBytesAsync(sidecarPath, sidecarBytes);
        byte[] databaseHash = SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath));
        byte[] manifestHash = SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath));
        await using var validator = await CreateValidatorAsync();

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.IncompleteBackupPackage, result.Status);
        Assert.Contains("sidecar", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(databaseHash, SHA256.HashData(await File.ReadAllBytesAsync(package.BackupPath)));
        Assert.Equal(manifestHash, SHA256.HashData(await File.ReadAllBytesAsync(package.ManifestPath)));
        Assert.Equal(sidecarBytes, await File.ReadAllBytesAsync(sidecarPath));
    }

    [Fact]
    public async Task ValidateAsync_CleansTemporaryDirectoryAfterSuccess()
    {
        using var package = await BackupPackage.CreateAsync();
        var temporaryDirectories = new List<string>();
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: CreateTrackedValidationDirectory);

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.True(result.IsEligible);
        Assert.Single(temporaryDirectories);
        Assert.False(Directory.Exists(temporaryDirectories[0]));

        string CreateTrackedValidationDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"GoldiValidationTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            temporaryDirectories.Add(path);
            return path;
        }
    }

    [Fact]
    public async Task ValidateAsync_TemporaryCleanupIsIdempotentAcrossRepeatedRuns()
    {
        using var package = await BackupPackage.CreateAsync();
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(), $"GoldiValidationIdempotency_{Guid.NewGuid():N}");
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: CreateTemporaryDirectory);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

            Assert.True(result.IsEligible, result.Message);
            Assert.False(Directory.Exists(temporaryDirectory));
        }

        string CreateTemporaryDirectory()
        {
            Directory.CreateDirectory(temporaryDirectory);
            return temporaryDirectory;
        }
    }

    [Fact]
    public async Task ValidateAsync_CleansTemporaryDirectoryAfterValidationFailure()
    {
        using var package = await BackupPackage.CreateAsync();
        byte[] bytes = await File.ReadAllBytesAsync(package.BackupPath);
        bytes[100] = 0xff;
        await File.WriteAllBytesAsync(package.BackupPath, bytes);
        var temporaryDirectories = new List<string>();
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: CreateTrackedValidationDirectory);

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.DatabaseIntegrityFailure, result.Status);
        Assert.Single(temporaryDirectories);
        Assert.False(Directory.Exists(temporaryDirectories[0]));

        string CreateTrackedValidationDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"GoldiValidationTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            temporaryDirectories.Add(path);
            return path;
        }
    }

    [Fact]
    public async Task ValidateAsync_RepeatedCleanupPreservesUnrelatedFilesInSelectedDirectory()
    {
        using var package = await BackupPackage.CreateAsync();
        string unrelatedPath = Path.Combine(Path.GetDirectoryName(package.BackupPath)!, "keep-this.txt");
        byte[] unrelatedBytes = "unrelated operator file"u8.ToArray();
        await File.WriteAllBytesAsync(unrelatedPath, unrelatedBytes);
        string existingSidecarPath = Path.Combine(
            Path.GetDirectoryName(package.BackupPath)!, "validation-copy.db-wal");
        byte[] existingSidecarBytes = [0x47, 0x4f, 0x4c, 0x44, 0x49];
        await File.WriteAllBytesAsync(existingSidecarPath, existingSidecarBytes);
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: () => Path.GetDirectoryName(package.BackupPath)!);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

            Assert.Equal(DatabaseBackupValidationStatus.FileAccessFailure, result.Status);
            Assert.Equal(unrelatedBytes, await File.ReadAllBytesAsync(unrelatedPath));
            Assert.Equal(existingSidecarBytes, await File.ReadAllBytesAsync(existingSidecarPath));
            Assert.True(File.Exists(package.BackupPath));
            Assert.True(File.Exists(package.ManifestPath));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(package.BackupPath)!, "validation-copy.db")));
        }
    }

    [Fact]
    public async Task ValidateAsync_CancellationCleansTemporaryDirectory()
    {
        using var package = await BackupPackage.CreateAsync();
        var temporaryDirectories = new List<string>();
        using var cancellation = new CancellationTokenSource();
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: CreateTrackedValidationDirectory);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            validator.ValidateAsync(package.BackupPath, cancellation.Token));

        Assert.Single(temporaryDirectories);
        Assert.False(Directory.Exists(temporaryDirectories[0]));

        string CreateTrackedValidationDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"GoldiValidationTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            temporaryDirectories.Add(path);
            cancellation.Cancel();
            return path;
        }
    }

    [Fact]
    public async Task ValidateAsync_CleanupFailureDoesNotMaskDatabaseValidationFailure()
    {
        using var package = await BackupPackage.CreateAsync();
        byte[] bytes = await File.ReadAllBytesAsync(package.BackupPath);
        bytes[100] = 0xff;
        await File.WriteAllBytesAsync(package.BackupPath, bytes);
        string? temporaryDirectory = null;
        FileStream? cleanupBlocker = null;
        await using var validator = await CreateValidatorAsync(
            validationTempDirectoryFactory: CreateBlockedValidationDirectory);

        DatabaseBackupValidationResult result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.DatabaseIntegrityFailure, result.Status);
        Assert.Contains("could not be removed", result.Message, StringComparison.OrdinalIgnoreCase);
        cleanupBlocker?.Dispose();
        if (temporaryDirectory is not null && Directory.Exists(temporaryDirectory))
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }

        string CreateBlockedValidationDirectory()
        {
            temporaryDirectory = Path.Combine(Path.GetTempPath(), $"GoldiValidationTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(temporaryDirectory);
            string blockerPath = Path.Combine(temporaryDirectory, "cleanup-blocker.tmp");
            File.WriteAllText(blockerPath, "temporary cleanup test");
            cleanupBlocker = new FileStream(
                blockerPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.None);
            return temporaryDirectory;
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenManifestFormatIsUnknown_RejectsFormat()
    {
        using var package = await BackupPackage.CreateAsync();
        await package.WriteManifestAsync(manifest => manifest with { FormatVersion = 2 });
        var validator = await CreateValidatorAsync();

        var result = await validator.ValidateAsync(package.BackupPath);

        Assert.Equal(DatabaseBackupValidationStatus.UnsupportedBackupFormat, result.Status);
    }

    private static async Task<ValidatorHandle> CreateValidatorAsync(
        DatabaseBackupValidationOptions? options = null,
        Func<string>? validationTempDirectoryFactory = null)
    {
        var authDatabase = await TestDatabase.CreateAsync();
        return await ValidatorHandle.CreateAsync(
            authDatabase,
            options,
            validationTempDirectoryFactory);
    }

    private static string[] GetSidecarPaths(string databasePath) =>
        [databasePath + "-wal", databasePath + "-shm", databasePath + "-journal"];

    private static async Task<SqliteConnection> OpenPackageConnectionAsync(BackupPackage package)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = package.BackupPath,
                Pooling = false
            }.ToString());
        await connection.OpenAsync();
        return connection;
    }

    private sealed class ValidatorHandle : IAsyncDisposable
    {
        private readonly TestDatabase _database;
        private readonly DatabaseBackupValidationService _validator;
        private readonly string _coordinationDirectory;

        private ValidatorHandle(
            TestDatabase database,
            DatabaseBackupValidationService validator,
            string coordinationDirectory)
        {
            _database = database;
            _validator = validator;
            _coordinationDirectory = coordinationDirectory;
        }

        public Task<DatabaseBackupValidationResult> ValidateAsync(
            string backupPath,
            CancellationToken cancellationToken = default) =>
            _validator.ValidateAsync(backupPath, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            await _database.DisposeAsync();
            if (Directory.Exists(_coordinationDirectory))
            {
                Directory.Delete(_coordinationDirectory, recursive: true);
            }
        }

        public static async Task<ValidatorHandle> CreateAsync(
            TestDatabase database,
            DatabaseBackupValidationOptions? options = null,
            Func<string>? validationTempDirectoryFactory = null)
        {
            int staffId;
            string username = $"restore-validation-{Guid.NewGuid():N}";
            string stamp;
            await using (var context = await database.Factory.CreateDbContextAsync())
            {
                var staff = new Staff
                {
                    Username = username,
                    NormalizedUsername = UsernameNormalizer.Normalize(username),
                    PasswordHash = "test-only",
                    Role = StaffRoles.Admin,
                    IsActive = true
                };
                context.StaffMembers.Add(staff);
                await context.SaveChangesAsync();
                staffId = staff.Id;
                stamp = staff.SecurityStamp;
            }

            var session = new SessionService();
            session.StartSession(new UserSession(staffId, username, StaffRoles.Admin, stamp));
            string coordinationDirectory = Path.Combine(
                Path.GetTempPath(),
                $"GolddieRestoreValidationCoordinator_{Guid.NewGuid():N}");
            Directory.CreateDirectory(coordinationDirectory);
            var authorization = new AuthorizationService(
                session,
                new StaffRepository(database.Factory));
            var maintenanceCoordinator =
                new DatabaseMaintenanceCoordinator(coordinationDirectory);
            DatabaseBackupValidationService validator =
                validationTempDirectoryFactory is null
                    ? new DatabaseBackupValidationService(
                        authorization,
                        database.Factory,
                        maintenanceCoordinator,
                        options)
                    : new DatabaseBackupValidationService(
                        authorization,
                        database.Factory,
                        maintenanceCoordinator,
                        options,
                        validationTempDirectoryFactory);
            return new ValidatorHandle(
                database,
                validator,
                coordinationDirectory);
        }
    }

    private sealed class BackupPackage : IDisposable
    {
        private readonly string _directory;
        private readonly TestClinicDbContextFactory _factory;

        public string BackupPath { get; }
        public string ManifestPath => DatabaseBackupService.GetManifestPath(BackupPath);

        private BackupPackage(string directory, bool olderMigrationOnly)
        {
            _directory = directory;
            BackupPath = Path.Combine(directory, "Golddie_Backup_test.db");
            _factory = new TestClinicDbContextFactory(BackupPath);
        }

        public static async Task<BackupPackage> CreateAsync(bool olderMigrationOnly = false)
        {
            string directory = Path.Combine(
                Path.GetTempPath(),
                $"GolddieRestoreValidation_{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var package = new BackupPackage(directory, olderMigrationOnly);
            try
            {
                await using (var context = await package._factory.CreateDbContextAsync())
                {
                    if (olderMigrationOnly)
                    {
                        string firstMigration = context.Database.GetMigrations().First();
                        await context.Database.MigrateAsync(firstMigration);
                    }
                    else
                    {
                        await context.Database.EnsureCreatedAsync();
                        IReadOnlyList<string> migrations = context.Database.GetMigrations().ToArray();
                        await context.Database.OpenConnectionAsync();
                        await using var command = context.Database.GetDbConnection().CreateCommand();
                        command.CommandText =
                            "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL);";
                        await command.ExecuteNonQueryAsync();
                        foreach (string migration in migrations)
                        {
                            await using var insert = context.Database.GetDbConnection().CreateCommand();
                            insert.CommandText =
                                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ($id, '10.0.14');";
                            insert.Parameters.Add(new SqliteParameter("$id", migration));
                            await insert.ExecuteNonQueryAsync();
                        }
                    }
                }
                SqliteConnection.ClearAllPools();
                await package.RefreshManifestAsync();
                return package;
            }
            catch
            {
                package.Dispose();
                throw;
            }
        }

        public async Task AppendMigrationAsync(string id)
        {
            await using var connection = await OpenPackageConnectionAsync(this);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ($id, '10.0.14');";
            command.Parameters.Add(new SqliteParameter("$id", id));
            await command.ExecuteNonQueryAsync();
            await RefreshManifestAsync();
        }

        public async Task ReplaceMigrationAsync(int index, string id)
        {
            IReadOnlyList<string> migrations = await ReadMigrationIdsAsync();
            await using var connection = await OpenPackageConnectionAsync(this);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE __EFMigrationsHistory SET MigrationId = $id WHERE MigrationId = $old;";
            command.Parameters.Add(new SqliteParameter("$id", id));
            command.Parameters.Add(new SqliteParameter("$old", migrations[index]));
            await command.ExecuteNonQueryAsync();
            await RefreshManifestAsync();
        }

        public async Task WriteManifestAsync(Func<DatabaseBackupManifest, DatabaseBackupManifest> update)
        {
            DatabaseBackupManifest current = await CreateManifestAsync();
            await File.WriteAllTextAsync(
                ManifestPath,
                JsonSerializer.Serialize(update(current), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }

        private async Task RefreshManifestAsync()
        {
            DatabaseBackupManifest manifest = await CreateManifestAsync();
            await File.WriteAllTextAsync(
                ManifestPath,
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }

        private async Task<DatabaseBackupManifest> CreateManifestAsync()
        {
            var migrations = new List<DatabaseMigrationInfo>();
            await using var connection = await OpenPackageConnectionAsync(this);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId;";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                migrations.Add(new DatabaseMigrationInfo(reader.GetString(0), reader.GetString(1)));
            }

            return new DatabaseBackupManifest
            {
                BackupFileName = Path.GetFileName(BackupPath),
                BackupCreatedAtUtc = DateTime.UtcNow,
                ApplicationVersion = "1.0.0-test",
                MigrationHistoryAvailable = migrations.Count > 0,
                AppliedMigrations = migrations
            };
        }

        private async Task<IReadOnlyList<string>> ReadMigrationIdsAsync()
        {
            var ids = new List<string>();
            await using var connection = await OpenPackageConnectionAsync(this);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) ids.Add(reader.GetString(0));
            return ids;
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
    }
}
