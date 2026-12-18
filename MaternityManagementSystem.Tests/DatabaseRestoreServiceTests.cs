using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class DatabaseRestoreServiceTests
{
    [Fact]
    public async Task RestoreAsync_ValidAcknowledgedBackupRestoresSyntheticClinicData()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Completed, result.Outcome);
        Assert.Equal(DatabaseRestoreState.Completed, result.State);
        Assert.Equal(BackupAuthenticityStatus.Unverified, result.Authenticity);
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
        var clinicalCounts = await fixture.ReadSyntheticClinicalCountsAsync();
        Assert.Equal(1, clinicalCounts.Patients);
        Assert.Equal(1, clinicalCounts.Staff);
        Assert.Equal(1, clinicalCounts.Appointments);
        Assert.Equal(1, clinicalCounts.Pregnancies);
        Assert.Equal(1, clinicalCounts.PrenatalVisits);
        Assert.Equal(1, clinicalCounts.VitalSigns);
        Assert.Equal(1, clinicalCounts.LaboratoryResults);
        Assert.True(clinicalCounts.SystemSettings >= 1);
        Assert.True(clinicalCounts.AuditEntries >= 1);
        Assert.True(File.Exists(result.SafetyBackupPath));
        Assert.True(File.Exists(result.RecoveryJournalPath));
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);

        DatabaseBackupValidationResult safety = await fixture.Validator.ValidateAsync(
            result.SafetyBackupPath!);
        Assert.True(safety.IsEligible);
    }

    [Fact]
    public async Task RestoreAsync_UsesExplicitTargetAndCandidateOutsideConfiguredLivePath()
    {
        string configurationRoot = Path.Combine(
            Path.GetTempPath(),
            $"GoldiRestorePathConfig_{Guid.NewGuid():N}");
        string executableDirectory = Path.Combine(configurationRoot, "app");
        Directory.CreateDirectory(executableDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(executableDirectory, DatabaseDeploymentConfiguration.ManifestFileName),
            "{\"environment\":\"Production\"}");
        DatabaseDeploymentConfiguration configuration =
            DatabaseDeploymentConfiguration.LoadFromDirectory(
                executableDirectory,
                Path.Combine(configurationRoot, "local"),
                Path.Combine(configurationRoot, "common"));

        try
        {
            await using var fixture = await RestoreFixture.CreateAsync();
            Assert.NotEqual(configuration.DatabasePath, fixture.TargetPath);
            Assert.NotEqual(configuration.DatabasePath, fixture.BackupPath);

            DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
                fixture.TargetPath,
                fixture.BackupPath,
                new DatabaseRestoreOptions
                {
                    AcknowledgeUnverifiedBackup = true
                });

            Assert.Equal(DatabaseRestoreOutcome.Completed, result.Outcome);
            Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
            Assert.False(File.Exists(configuration.DatabasePath));
        }
        finally
        {
            if (Directory.Exists(configurationRoot))
            {
                Directory.Delete(configurationRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RestoreAsync_RejectsUnexpectedTargetWithoutChangingDatabase()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string before = await HashAsync(fixture.TargetPath);
        string unexpectedPath = fixture.TargetPath + ".unexpected";
        await File.WriteAllTextAsync(unexpectedPath, "preserve-this-file");
        string unexpectedBefore = await HashAsync(unexpectedPath);
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAsync(
            unexpectedPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Equal(before, await HashAsync(fixture.TargetPath));
        Assert.Equal(unexpectedBefore, await HashAsync(unexpectedPath));
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(unexpectedPath)));
    }

    [Fact]
    public async Task RestoreAsync_UsesConfiguredDevelopmentDatabase()
    {
        await using var fixture = await RestoreFixture.CreateDevelopmentAsync();
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Completed, result.Outcome);
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public void RestoreTargetComparisonAcceptsConfiguredDevelopmentAndProductionPathsOnly()
    {
        string root = Path.Combine(Path.GetTempPath(), $"GoldiRestoreCompare_{Guid.NewGuid():N}");
        string app = Path.Combine(root, "app");
        Directory.CreateDirectory(app);
        try
        {
            foreach ((string environment, string dataRoot) in new[]
                     {
                         ("Production", Path.Combine(root, "common", "Goldi")),
                         ("Development", Path.Combine(root, "local", "Goldi-Fresh"))
                     })
            {
                File.WriteAllText(Path.Combine(app, DatabaseDeploymentConfiguration.ManifestFileName),
                    $"{{\"environment\":\"{environment}\"}}");
                DatabaseDeploymentConfiguration configuration =
                    DatabaseDeploymentConfiguration.LoadFromDirectory(app,
                        Path.Combine(root, "local"), Path.Combine(root, "common"));
                Assert.Equal(Path.Combine(dataRoot, "clinic.db"), configuration.DatabasePath);
                Assert.True(DatabaseRestoreService.IsExpectedRestoreTarget(
                    configuration.DatabasePath.Replace(Path.DirectorySeparatorChar, '/'),
                    configuration.DatabasePath));
                Assert.False(DatabaseRestoreService.IsExpectedRestoreTarget(
                    Path.Combine(Path.GetDirectoryName(configuration.DatabasePath)!, "clinic.db.evil"),
                    configuration.DatabasePath));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ValidateAsync_ThenRestoreAsync_AcceptsSameValidPackage()
    {
        await using var fixture = await RestoreFixture.CreateAsync();

        DatabaseBackupValidationResult validation = await fixture.Validator
            .ValidateAsync(fixture.BackupPath);
        Assert.True(validation.IsEligible);
        Assert.False(File.Exists(fixture.BackupPath + "-wal"));
        Assert.False(File.Exists(fixture.BackupPath + "-shm"));
        Assert.False(File.Exists(fixture.BackupPath + "-journal"));

        DatabaseRestoreResult restored = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.True(
            restored.Outcome == DatabaseRestoreOutcome.Completed,
            $"Restore failed after successful validation: {restored.Message}");
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public async Task RestoreAsync_JournalPersistenceFailureBlocksAndPreservesOriginalEvidence()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string originalHash = await HashAsync(fixture.TargetPath);
        string journalPath = DatabaseRestoreService.GetJournalPath(fixture.TargetPath);
        Directory.CreateDirectory(journalPath);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RecoveryRequired, result.Outcome);
        Assert.Equal(originalHash, await HashAsync(fixture.TargetPath));
        Assert.True(Directory.Exists(journalPath));
        Assert.True(File.Exists(Path.Combine(
            fixture.CoordinatorDirectory,
            "clinic.db.maintenance.pending")));
        Assert.NotEmpty(Directory.GetFiles(
            Path.GetDirectoryName(journalPath)!,
            Path.GetFileName(journalPath) + ".*.tmp"));
        Assert.ThrowsAny<Exception>(() =>
            fixture.Coordinator.EnterOperation("blocked after journal persistence failure"));
    }

    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public async Task RestoreAsync_PreExistingCandidateSidecarsAreRejectedAndPreserved(
        string suffix)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string sidecarPath = fixture.BackupPath + suffix;
        byte[] sidecarBytes = [0x47, 0x4f, 0x4c, 0x44, 0x49];
        await File.WriteAllBytesAsync(sidecarPath, sidecarBytes);
        string databaseHash = await HashAsync(fixture.BackupPath);
        string manifestHash = await HashAsync(
            DatabaseBackupService.GetManifestPath(fixture.BackupPath));

        DatabaseBackupValidationResult validation = await fixture.Validator
            .ValidateAsync(fixture.BackupPath);
        DatabaseRestoreResult restored = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseBackupValidationStatus.IncompleteBackupPackage, validation.Status);
        Assert.Equal(DatabaseRestoreOutcome.Rejected, restored.Outcome);
        Assert.Equal(databaseHash, await HashAsync(fixture.BackupPath));
        Assert.Equal(manifestHash, await HashAsync(
            DatabaseBackupService.GetManifestPath(fixture.BackupPath)));
        Assert.Equal(sidecarBytes, await File.ReadAllBytesAsync(sidecarPath));
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public async Task RestoreAsync_PendingFinalizationPackageIsRejectedAndPreserved()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string markerPath = DatabaseBackupService.GetPendingFinalizationPath(fixture.BackupPath);
        byte[] marker = System.Text.Encoding.UTF8.GetBytes("synthetic interrupted finalization");
        await File.WriteAllBytesAsync(markerPath, marker);
        string backupHash = await HashAsync(fixture.BackupPath);
        string manifestHash = await HashAsync(DatabaseBackupService.GetManifestPath(fixture.BackupPath));

        DatabaseBackupValidationResult validation = await fixture.Validator
            .ValidateAsync(fixture.BackupPath);
        DatabaseRestoreResult restored = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseBackupValidationStatus.IncompleteBackupPackage, validation.Status);
        Assert.Equal(DatabaseRestoreOutcome.Rejected, restored.Outcome);
        Assert.Equal(backupHash, await HashAsync(fixture.BackupPath));
        Assert.Equal(manifestHash, await HashAsync(DatabaseBackupService.GetManifestPath(fixture.BackupPath)));
        Assert.Equal(marker, await File.ReadAllBytesAsync(markerPath));
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public async Task RecoverAtStartup_NoJournalAllowsUnchangedDatabase()
    {
        await using var fixture = await RestoreFixture.CreateAsync();

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.True(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.Idle, recovery.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Theory]
    [InlineData("corrupt")]
    [InlineData("foreign-key")]
    [InlineData("incompatible-migration")]
    public async Task RestoreAsync_InvalidDatabaseCandidatesAreRejectedBeforeActivation(string failure)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string candidate = Path.Combine(fixture.Root, $"{failure}.db");
        File.Copy(fixture.BackupPath, candidate);
        File.Copy(DatabaseBackupService.GetManifestPath(fixture.BackupPath),
            DatabaseBackupService.GetManifestPath(candidate));

        if (failure == "corrupt")
        {
            byte[] bytes = await File.ReadAllBytesAsync(candidate);
            bytes[100] = 0xff;
            await File.WriteAllBytesAsync(candidate, bytes);
        }
        else if (failure == "foreign-key")
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = candidate,
                Pooling = false
            }.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys=OFF; INSERT INTO PrenatalVisits (PregnancyId, VisitDate, Notes, CreatedAtUtc) VALUES (999999, '2026-01-01', 'Synthetic violation', '2026-01-01T00:00:00Z');";
            await command.ExecuteNonQueryAsync();
        }
        else
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = candidate,
                Pooling = false
            }.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE __EFMigrationsHistory SET MigrationId = '99990101000000_FutureSyntheticMigration' WHERE MigrationId = (SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 1);";
            await command.ExecuteNonQueryAsync();
            string manifestPath = DatabaseBackupService.GetManifestPath(candidate);
            JsonObject manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
            JsonArray migrations = manifest["appliedMigrations"]!.AsArray();
            JsonObject latest = migrations[^1]!.AsObject();
            latest["migrationId"] = "99990101000000_FutureSyntheticMigration";
            await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());
        }

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            candidate,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Fact]
    public async Task RestoreAsync_SafetyBackupPersistenceFailureLeavesOriginalIntact()
    {
        string? targetPath = null;
        await using var fixture = await RestoreFixture.CreateWithFaultInjectorAsync(
            async (point, _) =>
            {
                if (point != DatabaseRestoreFaultPoint.SafetyBackupCreation)
                {
                    return;
                }

                string journalPath = DatabaseRestoreService.GetJournalPath(targetPath!);
                JsonObject journal = JsonNode.Parse(await File.ReadAllTextAsync(journalPath))!.AsObject();
                string operationId = journal["operationId"]!.GetValue<string>();
                string artifacts = Path.Combine(Path.GetDirectoryName(targetPath!)!,
                    $".{Path.GetFileName(targetPath)}.restore-artifacts");
                Directory.CreateDirectory(Path.Combine(artifacts,
                    $"clinic.safety.{operationId}.db"));
            });
        targetPath = fixture.TargetPath;
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Failed, result.Outcome);
        Assert.Equal(DatabaseRestoreState.AbortedBeforeReplacement, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(fixture.Coordinator.GetDiagnostics().RecoveryRequired);
    }

    [Fact]
    public async Task RestoreAsync_UnsignedBackupWithoutAcknowledgementPreservesTarget()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string originalHash = await HashAsync(fixture.TargetPath);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions());

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Equal(BackupAuthenticityStatus.Unverified, result.Authenticity);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Fact]
    public async Task RestoreAsync_FailureAfterActivationRollsBackAndVerifiesSafetyCopy()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            DatabaseRestoreFaultPoint.AfterActivation);
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RolledBack, result.Outcome);
        Assert.Equal(DatabaseRestoreState.RolledBack, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.True(File.Exists(result.SafetyBackupPath));
        Assert.False(fixture.Coordinator.GetDiagnostics().RecoveryRequired);
    }

    [Fact]
    public async Task RestoreAsync_RollbackFailurePreservesArtifactsAndBlocksAccess()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            DatabaseRestoreFaultPoint.AfterActivation,
            DatabaseRestoreFaultPoint.BeforeRollbackActivation);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RecoveryRequired, result.Outcome);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, result.State);
        Assert.True(File.Exists(result.SafetyBackupPath));
        Assert.True(File.Exists(result.RecoveryJournalPath));
        DatabaseRestoreJournal journal = Assert.IsType<DatabaseRestoreJournal>(
            JsonSerializer.Deserialize<DatabaseRestoreJournal>(
                await File.ReadAllTextAsync(result.RecoveryJournalPath!),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(result.SafetyBackupPath, journal.SafetyBackupPath);
        Assert.True(File.Exists(journal.RollbackCandidatePath));
        Assert.True(File.Exists(journal.ReplacedOriginalPath));
        await fixture.RestoreService.RecoverAtStartupAsync(fixture.TargetPath);
        DatabaseRestoreJournal retainedJournal = Assert.IsType<DatabaseRestoreJournal>(
            JsonSerializer.Deserialize<DatabaseRestoreJournal>(
                await File.ReadAllTextAsync(result.RecoveryJournalPath!),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, retainedJournal.State);
        Assert.True(File.Exists(retainedJournal.SafetyBackupPath));
        Assert.True(File.Exists(retainedJournal.RollbackCandidatePath));
        Assert.True(File.Exists(retainedJournal.ReplacedOriginalPath));
        Assert.ThrowsAny<Exception>(() => fixture.Coordinator.EnterOperation("blocked after failed rollback"));
    }

    [Theory]
    [InlineData(DatabaseRestoreFaultPoint.SafetyBackupCreation, false)]
    [InlineData(DatabaseRestoreFaultPoint.SafetyBackupVerification, true)]
    [InlineData(DatabaseRestoreFaultPoint.CandidatePreparation, true)]
    [InlineData(DatabaseRestoreFaultPoint.BeforeActivation, true)]
    [InlineData(DatabaseRestoreFaultPoint.DuringActivation, true)]
    public async Task RestoreAsync_PreActivationFailurePreservesOriginalAndNeverActivatesCandidate(
        DatabaseRestoreFaultPoint faultPoint,
        bool safetyBackupWasCreated)
    {
        await using var fixture = await RestoreFixture.CreateAsync(faultPoint);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Failed, result.Outcome);
        Assert.Equal(DatabaseRestoreState.AbortedBeforeReplacement, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.Equal(safetyBackupWasCreated, File.Exists(result.SafetyBackupPath));
        if (safetyBackupWasCreated)
        {
            DatabaseBackupValidationResult safetyValidation = await fixture.Validator
                .ValidateAsync(result.SafetyBackupPath!);
            Assert.True(safetyValidation.IsEligible, safetyValidation.Message);
        }
        Assert.False(fixture.Coordinator.GetDiagnostics().RecoveryRequired);
    }

    [Fact]
    public async Task RestoreAsync_InvalidSafetySnapshotFailsValidationBeforeReplacement()
    {
        string? root = null;
        await using var fixture = await RestoreFixture.CreateWithFaultInjectorAsync(
            async (point, _) =>
            {
                if (point == DatabaseRestoreFaultPoint.SafetyBackupVerification)
                {
                    string artifactDirectory = Path.Combine(
                        Path.GetDirectoryName(root ?? string.Empty) ?? string.Empty,
                        ".clinic.db.restore-artifacts");
                    string safetyPath = Directory.GetFiles(artifactDirectory, "*.safety.*.db").Single();
                    await File.WriteAllBytesAsync(safetyPath, [0x47, 0x4F, 0x4C, 0x44, 0x49]);
                }
            });
        root = fixture.TargetPath;

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Failed, result.Outcome);
        Assert.Equal(DatabaseRestoreState.AbortedBeforeReplacement, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(fixture.Coordinator.GetDiagnostics().RecoveryRequired);
        Assert.True(File.Exists(result.SafetyBackupPath));
    }

    [Fact]
    public async Task RestoreAsync_FailureDuringCandidateVerificationRollsBackAndVerifiesOriginal()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            DatabaseRestoreFaultPoint.DuringCandidateVerification);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RolledBack, result.Outcome);
        Assert.Equal(DatabaseRestoreState.RolledBack, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberWithoutCoordinatorAsync());
        Assert.True(File.Exists(result.SafetyBackupPath));
    }

    [Fact]
    public async Task RestoreAsync_WalModeTargetIsCheckpointedBeforeReplacement()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                     {
                         DataSource = fixture.TargetPath,
                         Pooling = false
                     }.ToString()))
        {
            await connection.OpenAsync();
            await using (var mode = connection.CreateCommand())
            {
                mode.CommandText = "PRAGMA journal_mode=WAL;";
                Assert.Equal("wal", (string?)await mode.ExecuteScalarAsync());
            }

            await using var update = connection.CreateCommand();
            update.CommandText = "UPDATE Patients SET LastName = 'WAL checkpoint fixture';";
            await update.ExecuteNonQueryAsync();
        }

        // Model leftover, empty WAL sidecar names after the last connection has
        // closed. SQLite will reopen/checkpoint them under exclusive maintenance.
        await File.WriteAllBytesAsync(fixture.TargetPath + "-wal", []);
        await File.WriteAllBytesAsync(fixture.TargetPath + "-shm", []);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Completed, result.Outcome);
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public async Task RestoreAsync_FailureAfterRollbackActivationPreservesArtifactsAndBlocksAccess()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            DatabaseRestoreFaultPoint.AfterActivation,
            DatabaseRestoreFaultPoint.AfterRollbackActivation);

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RecoveryRequired, result.Outcome);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, result.State);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberWithoutCoordinatorAsync());
        Assert.True(File.Exists(result.SafetyBackupPath));
        Assert.True(File.Exists(result.RecoveryJournalPath));
        Assert.ThrowsAny<Exception>(() => fixture.Coordinator.EnterOperation("blocked after rollback verification failure"));
    }

    [Fact]
    public async Task RestoreAsync_InvalidCandidateIsRejectedWithoutChangingTarget()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string invalidPath = Path.Combine(fixture.Root, "invalid.db");
        await File.WriteAllTextAsync(invalidPath, "not sqlite");
        await File.WriteAllTextAsync(
            DatabaseBackupService.GetManifestPath(invalidPath),
            "{}");
        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            invalidPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreAsync_IncompleteManifestPackageIsRejectedWithoutChangingTarget(
        bool manifestIsMissing)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string candidatePath = Path.Combine(fixture.Root, "incomplete-manifest.db");
        File.Copy(fixture.BackupPath, candidatePath);
        string manifestPath = DatabaseBackupService.GetManifestPath(candidatePath);
        if (!manifestIsMissing)
        {
            await File.WriteAllTextAsync(manifestPath, "{ invalid json");
        }

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            candidatePath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Fact]
    public async Task RestoreAsync_ValidationTimeoutRejectsCandidateBeforeMaintenance()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            new DatabaseBackupValidationOptions { ValidationTimeout = TimeSpan.FromTicks(1) });

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Contains("time limit", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Fact]
    public async Task RestoreAsync_OversizedCandidateIsRejectedWithoutChangingTarget()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            new DatabaseBackupValidationOptions { MaximumBackupSizeBytes = 1 });

        DatabaseRestoreResult result = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.Rejected, result.Outcome);
        Assert.Contains("size limit", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("RESTORE-ORIGINAL", await fixture.ReadPatientNumberAsync());
        Assert.False(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
    }

    [Fact]
    public async Task RestoreAsync_RejectsDuplicateRequestWhileFirstRestoreIsActive()
    {
        var enteredMaintenance = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMaintenance = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await RestoreFixture.CreateWithFaultInjectorAsync(
            async (point, _) =>
            {
                if (point == DatabaseRestoreFaultPoint.AfterMaintenanceAcquiredPersisted)
                {
                    enteredMaintenance.TrySetResult();
                    await releaseMaintenance.Task;
                }
            });

        Task<DatabaseRestoreResult> firstRestore = fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        DatabaseRestoreResult duplicate;
        try
        {
            await enteredMaintenance.Task.WaitAsync(TimeSpan.FromSeconds(20));
            duplicate = await fixture.RestoreService.RestoreAtExplicitPathAsync(
                fixture.TargetPath,
                fixture.BackupPath,
                new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });
        }
        finally
        {
            releaseMaintenance.TrySetResult();
        }

        Assert.Equal(DatabaseRestoreOutcome.Rejected, duplicate.Outcome);
        Assert.Contains("already in progress", duplicate.Message, StringComparison.OrdinalIgnoreCase);
        DatabaseRestoreResult completed = await firstRestore;
        Assert.Equal(DatabaseRestoreOutcome.Completed, completed.Outcome);
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
    }

    [Fact]
    public async Task RestoreAsync_CancellationBeforeMaintenanceDoesNotChangeTarget()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        string originalHash = await HashAsync(fixture.TargetPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.RestoreService.RestoreAtExplicitPathAsync(
                fixture.TargetPath,
                fixture.BackupPath,
                new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true },
                cancellation.Token));

        Assert.Equal(originalHash, await HashAsync(fixture.TargetPath));
    }

    [Fact]
    public async Task ProcessTerminationAfterActivation_StartupCompletesVerifiedCandidateRecovery()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        using var process = RestoreProcess.Start(
            fixture.CoordinatorDirectory,
            fixture.TargetPath,
            fixture.BackupPath);
        Assert.Equal("ACTIVATED", await process.ReadLineAsync());
        process.Kill();
        Assert.NotEqual(0, await process.WaitForExitAsync());

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.True(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.Completed, recovery.State);
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberAsync());
        Assert.True(File.Exists(recovery.SafetyBackupPath));
        Assert.True(File.Exists(recovery.RecoveryJournalPath));
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
    }

    [Fact]
    public async Task RecoverAtStartup_MissingSafetyArtifactAndInvalidCandidateBlocksAccess()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        using var process = RestoreProcess.Start(
            fixture.CoordinatorDirectory,
            fixture.TargetPath,
            fixture.BackupPath,
            DatabaseRestoreFaultPoint.AfterActivation);
        Assert.Equal($"FAULT:{DatabaseRestoreFaultPoint.AfterActivation}", await process.ReadLineAsync());
        process.Kill();
        Assert.NotEqual(0, await process.WaitForExitAsync());

        JsonObject journal = JsonNode.Parse(await File.ReadAllTextAsync(
            DatabaseRestoreService.GetJournalPath(fixture.TargetPath)))!.AsObject();
        string safetyPath = journal["safetyBackupPath"]!.GetValue<string>();
        string safetyManifestPath = journal["safetyManifestPath"]!.GetValue<string>();
        File.Delete(safetyPath);
        File.Delete(safetyManifestPath);
        await File.WriteAllBytesAsync(fixture.TargetPath, [0x47, 0x4f, 0x4c, 0x44, 0x49]);

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.False(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, recovery.State);
        Assert.True(File.Exists(DatabaseRestoreService.GetJournalPath(fixture.TargetPath)));
        Assert.ThrowsAny<Exception>(() => fixture.Coordinator.EnterOperation(
            "blocked while restore artifacts are missing"));
    }

    [Theory]
    [InlineData(DatabaseRestoreFaultPoint.AfterMaintenanceAcquiredPersisted, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterSafetyBackupCreatingPersisted, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterSafetyBackupVerifiedPersisted, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterCandidatePrepared, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterReplacementStartedPersisted, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterSidecarsArchivedPersisted, null, DatabaseRestoreState.AbortedBeforeReplacement, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterFileReplaceBeforeActivationState, null, DatabaseRestoreState.Completed, "RESTORE-CANDIDATE")]
    [InlineData(DatabaseRestoreFaultPoint.AfterActivation, null, DatabaseRestoreState.Completed, "RESTORE-CANDIDATE")]
    [InlineData(DatabaseRestoreFaultPoint.AfterCandidateVerifiedPersisted, null, DatabaseRestoreState.Completed, "RESTORE-CANDIDATE")]
    [InlineData(DatabaseRestoreFaultPoint.AfterCompletedPersisted, null, DatabaseRestoreState.Completed, "RESTORE-CANDIDATE")]
    [InlineData(DatabaseRestoreFaultPoint.AfterAuditDatabaseCommit, null, DatabaseRestoreState.Completed, "RESTORE-CANDIDATE")]
    [InlineData(DatabaseRestoreFaultPoint.AfterRollbackStartedPersisted, DatabaseRestoreFaultPoint.AfterActivation, DatabaseRestoreState.RolledBack, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterRollbackActivation, DatabaseRestoreFaultPoint.AfterActivation, DatabaseRestoreState.RolledBack, "RESTORE-ORIGINAL")]
    [InlineData(DatabaseRestoreFaultPoint.AfterRolledBackPersisted, DatabaseRestoreFaultPoint.AfterActivation, DatabaseRestoreState.RolledBack, "RESTORE-ORIGINAL")]
    public async Task ProcessTerminationAtDurableTransition_StartupRecoversConservatively(
        DatabaseRestoreFaultPoint blockingPoint,
        DatabaseRestoreFaultPoint? throwingPoint,
        DatabaseRestoreState expectedState,
        string expectedPatientNumber)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        using var process = RestoreProcess.Start(
            fixture.CoordinatorDirectory,
            fixture.TargetPath,
            fixture.BackupPath,
            blockingPoint,
            throwingPoint);

        Assert.Equal($"FAULT:{blockingPoint}", await process.ReadLineAsync());
        process.Kill();
        Assert.NotEqual(0, await process.WaitForExitAsync());

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.True(recovery.DatabaseAccessAllowed);
        Assert.Equal(expectedState, recovery.State);
        Assert.Equal(expectedPatientNumber, await fixture.ReadPatientNumberAsync());
        if (blockingPoint is not DatabaseRestoreFaultPoint.AfterMaintenanceAcquiredPersisted and
            not DatabaseRestoreFaultPoint.AfterSafetyBackupCreatingPersisted)
        {
            Assert.True(File.Exists(recovery.SafetyBackupPath));
        }
        Assert.False(fixture.Coordinator.GetDiagnostics().MaintenanceRequested);
    }

    [Fact]
    public async Task RecoverAtStartup_MalformedJournalBlocksAccessAndPreservesArtifacts()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        DatabaseRestoreResult completed = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });
        await File.WriteAllTextAsync(completed.RecoveryJournalPath!, "{ malformed");

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.False(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, recovery.State);
        Assert.True(File.Exists(completed.RecoveryJournalPath));
        Assert.True(File.Exists(completed.SafetyBackupPath));
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberWithoutCoordinatorAsync());
        Assert.ThrowsAny<Exception>(() => fixture.Coordinator.EnterOperation("blocked by malformed recovery journal"));
    }

    [Fact]
    public async Task RecoverAtStartup_ExternalJournalPathIsRejectedAndArtifactsArePreserved()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        DatabaseRestoreResult completed = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });
        JsonObject journal = JsonNode.Parse(
            await File.ReadAllTextAsync(completed.RecoveryJournalPath!))!.AsObject();
        journal["candidateManifestPath"] = Path.Combine(fixture.Root, "outside.manifest.json");
        await File.WriteAllTextAsync(completed.RecoveryJournalPath!, journal.ToJsonString());

        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.False(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, recovery.State);
        Assert.True(File.Exists(completed.RecoveryJournalPath));
        Assert.True(File.Exists(completed.SafetyBackupPath));
        Assert.Equal("RESTORE-CANDIDATE", await fixture.ReadPatientNumberWithoutCoordinatorAsync());
    }

    [Fact]
    public async Task RecoverAtStartup_RecoveryRequiredStateRemainsFailClosed()
    {
        await using var fixture = await RestoreFixture.CreateAsync(
            DatabaseRestoreFaultPoint.AfterActivation,
            DatabaseRestoreFaultPoint.BeforeRollbackActivation);
        DatabaseRestoreResult failed = await fixture.RestoreService.RestoreAtExplicitPathAsync(
            fixture.TargetPath,
            fixture.BackupPath,
            new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });

        Assert.Equal(DatabaseRestoreOutcome.RecoveryRequired, failed.Outcome);
        DatabaseRestoreRecoveryResult recovery = await fixture.RestoreService
            .RecoverAtStartupAsync(fixture.TargetPath);

        Assert.False(recovery.DatabaseAccessAllowed);
        Assert.Equal(DatabaseRestoreState.RecoveryRequired, recovery.State);
        Assert.True(File.Exists(failed.SafetyBackupPath));
        Assert.True(File.Exists(failed.RecoveryJournalPath));
        Assert.ThrowsAny<Exception>(() => fixture.Coordinator.EnterOperation("still blocked after recovery review"));
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private sealed class RestoreFixture : IAsyncDisposable
    {
        private readonly string _coordinatorDirectory;
        private readonly IDbContextFactory<ClinicDbContext> _targetFactory;

        public string Root { get; }
        public string TargetPath { get; }
        public string BackupPath { get; }
        public string CoordinatorDirectory => _coordinatorDirectory;
        public DatabaseMaintenanceCoordinator Coordinator { get; }
        public DatabaseBackupValidationService Validator { get; }
        public DatabaseRestoreService RestoreService { get; }

        private RestoreFixture(
            string root,
            string targetPath,
            string candidatePath,
            string backupPath,
            string coordinatorDirectory,
            IDbContextFactory<ClinicDbContext> targetFactory,
            DatabaseMaintenanceCoordinator coordinator,
            DatabaseBackupValidationService validator,
            DatabaseRestoreService restoreService)
        {
            Root = root;
            TargetPath = targetPath;
            BackupPath = backupPath;
            _coordinatorDirectory = coordinatorDirectory;
            _targetFactory = targetFactory;
            Coordinator = coordinator;
            Validator = validator;
            RestoreService = restoreService;
        }

        public static async Task<RestoreFixture> CreateAsync(
            params DatabaseRestoreFaultPoint[] faultPoints)
            => await CreateCoreAsync(null, faultPoints, null);

        public static Task<RestoreFixture> CreateDevelopmentAsync() =>
            CreateCoreAsync(null, [], null, "Development");

        public static Task<RestoreFixture> CreateAsync(
            DatabaseBackupValidationOptions validationOptions,
            params DatabaseRestoreFaultPoint[] faultPoints) =>
            CreateCoreAsync(validationOptions, faultPoints, null);

        public static Task<RestoreFixture> CreateWithFaultInjectorAsync(
            Func<DatabaseRestoreFaultPoint, CancellationToken, Task> faultInjector) =>
            CreateCoreAsync(null, [], faultInjector);

        private static async Task<RestoreFixture> CreateCoreAsync(
            DatabaseBackupValidationOptions? validationOptions,
            DatabaseRestoreFaultPoint[] faultPoints,
            Func<DatabaseRestoreFaultPoint, CancellationToken, Task>? customFaultInjector,
            string environment = "Production")
        {
            string root = Path.Combine(Path.GetTempPath(), $"GoldiRestoreTests_{Guid.NewGuid():N}");
            string dataDirectory = environment == "Development"
                ? Path.Combine(root, "local", "Goldi-Fresh")
                : Path.Combine(root, "common", "Goldi");
            string targetDirectory = dataDirectory;
            string candidateDirectory = Path.Combine(root, "candidate");
            string backupDirectory = Path.Combine(root, "backups");
            string coordinatorDirectory = Path.Combine(root, "coordination");
            Directory.CreateDirectory(targetDirectory);
            Directory.CreateDirectory(candidateDirectory);
            Directory.CreateDirectory(backupDirectory);
            Directory.CreateDirectory(coordinatorDirectory);
            string executableDirectory = Path.Combine(root, "app");
            Directory.CreateDirectory(executableDirectory);
            await File.WriteAllTextAsync(Path.Combine(executableDirectory,
                DatabaseDeploymentConfiguration.ManifestFileName), $"{{\"environment\":\"{environment}\"}}");
            DatabaseDeploymentConfiguration deploymentConfiguration =
                DatabaseDeploymentConfiguration.LoadFromDirectory(executableDirectory,
                    Path.Combine(root, "local"), Path.Combine(root, "common"));
            string targetPath = Path.Combine(targetDirectory, "clinic.db");
            string candidatePath = Path.Combine(candidateDirectory, "candidate.db");
            var coordinator = new DatabaseMaintenanceCoordinator(coordinatorDirectory);
            var targetFactory = new CoordinatedTestContextFactory(targetPath, coordinator);
            var candidateFactory = new CoordinatedTestContextFactory(candidatePath, coordinator);

            string username = $"restore-admin-{Guid.NewGuid():N}";
            string stamp = Guid.NewGuid().ToString("N");
            await SeedDatabaseAsync(targetFactory, username, stamp, "RESTORE-ORIGINAL");
            await SeedDatabaseAsync(candidateFactory, username, stamp, "RESTORE-CANDIDATE");

            int staffId;
            await using (var context = await targetFactory.CreateDbContextAsync())
            {
                staffId = (await context.StaffMembers.SingleAsync()).Id;
            }

            var session = new SessionService();
            session.StartSession(new UserSession(
                staffId, username, StaffRoles.Admin, stamp));
            var authorization = new AuthorizationService(
                session,
                new StaffRepository(targetFactory));
            var validator = new DatabaseBackupValidationService(
                authorization,
                targetFactory,
                coordinator,
                validationOptions);
            var backupService = new DatabaseBackupService(
                authorization,
                candidateFactory);
            string backupPath = await backupService.CreateBackupAsync(backupDirectory);
            int faultIndex = 0;
            var restoreService = new DatabaseRestoreService(
                authorization,
                validator,
                targetFactory,
                coordinator,
                (point, _) =>
                {
                    if (customFaultInjector is not null)
                    {
                        return customFaultInjector(point, CancellationToken.None);
                    }

                    if (faultIndex < faultPoints.Length && point == faultPoints[faultIndex])
                    {
                        faultIndex++;
                        throw new IOException($"Injected restore failure at {point}.");
                    }

                    return Task.CompletedTask;
                },
                deploymentConfiguration);

            return new RestoreFixture(root, targetPath, candidatePath, backupPath,
                coordinatorDirectory, targetFactory,
                coordinator, validator, restoreService);
        }

        public async Task<string> ReadPatientNumberAsync()
        {
            await using var context = await _targetFactory.CreateDbContextAsync();
            return await context.Patients.Select(patient => patient.PatientNumber).SingleAsync();
        }

        public async Task<(int Patients, int Staff, int Appointments, int Pregnancies,
            int PrenatalVisits, int VitalSigns, int LaboratoryResults,
            int SystemSettings, int AuditEntries)> ReadSyntheticClinicalCountsAsync()
        {
            await using var context = await _targetFactory.CreateDbContextAsync();
            return (
                await context.Patients.CountAsync(),
                await context.StaffMembers.CountAsync(),
                await context.Appointments.CountAsync(),
                await context.Pregnancies.CountAsync(),
                await context.PrenatalVisits.CountAsync(),
                await context.VitalSigns.CountAsync(),
                await context.LaboratoryResults.CountAsync(),
                await context.SystemSettings.CountAsync(),
                await context.AuditLogs.CountAsync());
        }

        public async Task<string> ReadPatientNumberWithoutCoordinatorAsync()
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = TargetPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT PatientNumber FROM Patients;";
            return (string)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            DatabaseMaintenanceDiagnostics diagnostics = Coordinator.GetDiagnostics();
            if (diagnostics.OutstandingOperations.Count != 0 ||
                diagnostics.MaintenanceRequested)
            {
                throw new InvalidOperationException("Restore test leaked maintenance or operation leases.");
            }

            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        private static async Task SeedDatabaseAsync(
            IDbContextFactory<ClinicDbContext> factory,
            string username,
            string stamp,
            string patientNumber)
        {
            await using var context = await factory.CreateDbContextAsync();
            await context.Database.MigrateAsync();
            context.StaffMembers.Add(new Staff
            {
                Username = username,
                NormalizedUsername = username.ToUpperInvariant(),
                PasswordHash = "synthetic-test-hash",
                SecurityStamp = stamp,
                Role = StaffRoles.Admin,
                IsActive = true
            });
            var patient = new Patient
            {
                PatientNumber = patientNumber,
                FirstName = "Synthetic",
                LastName = "Restore",
                CreatedAtUtc = DateTime.UtcNow
            };
            var pregnancy = new Pregnancy
            {
                Patient = patient,
                Status = "Current",
                Notes = "Synthetic restore fixture"
            };
            var prenatalVisit = new PrenatalVisit
            {
                Pregnancy = pregnancy,
                VisitDate = DateOnly.FromDateTime(DateTime.Today),
                Notes = "Synthetic restore fixture"
            };
            context.Patients.Add(patient);
            context.Pregnancies.Add(pregnancy);
            context.Appointments.Add(new Appointment
            {
                Patient = patient,
                Pregnancy = pregnancy,
                AppointmentDate = DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
                StartTime = new TimeOnly(9, 0),
                Purpose = "Synthetic appointment"
            });
            context.PrenatalVisits.Add(prenatalVisit);
            context.VitalSigns.Add(new VitalSign
            {
                PrenatalVisit = prenatalVisit,
                SystolicBloodPressure = 117,
                DiastolicBloodPressure = 76,
                HeartRate = 72,
                Notes = "Synthetic test value"
            });
            context.LaboratoryResults.Add(new LaboratoryResult
            {
                Patient = patient,
                PrenatalVisit = prenatalVisit,
                TestName = "Synthetic test",
                Result = "Synthetic result",
                Notes = "Synthetic restore fixture"
            });
            context.SystemSettings.Add(new SystemSetting
            {
                Key = "SyntheticRestoreSetting",
                Value = patientNumber
            });
            context.AuditLogs.Add(new AuditLog
            {
                Username = username,
                Action = "SyntheticRestoreSeed",
                EntityType = "TestFixture",
                Details = "Synthetic data only.",
                OccurredAtUtc = DateTime.UtcNow
            });
            await context.SaveChangesAsync();
        }
    }

    private sealed class RestoreProcess : IDisposable
    {
        private readonly Process _process;

        private RestoreProcess(Process process) => _process = process;

        public static RestoreProcess Start(
            string coordinatorDirectory,
            string targetPath,
            string backupPath)
            => StartLegacyActivationGate(coordinatorDirectory, targetPath, backupPath);

        public static RestoreProcess Start(
            string coordinatorDirectory,
            string targetPath,
            string backupPath,
            DatabaseRestoreFaultPoint blockingPoint,
            DatabaseRestoreFaultPoint? throwingPoint = null)
        {
            string hostPath = Path.Combine(
                AppContext.BaseDirectory,
                "MaternityManagementSystem.MaintenanceProcessHost.dll");
            var startInfo = new ProcessStartInfo("dotnet")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(hostPath);
            startInfo.ArgumentList.Add("restore-crash-at-fault");
            startInfo.ArgumentList.Add(coordinatorDirectory);
            startInfo.ArgumentList.Add(targetPath);
            startInfo.ArgumentList.Add(backupPath);
            startInfo.ArgumentList.Add(blockingPoint.ToString());
            if (throwingPoint is not null)
            {
                startInfo.ArgumentList.Add(throwingPoint.Value.ToString());
            }

            return new RestoreProcess(Process.Start(startInfo)!);
        }

        private static RestoreProcess StartLegacyActivationGate(
            string coordinatorDirectory,
            string targetPath,
            string backupPath)
        {
            string hostPath = Path.Combine(
                AppContext.BaseDirectory,
                "MaternityManagementSystem.MaintenanceProcessHost.dll");
            var startInfo = new ProcessStartInfo("dotnet")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(hostPath);
            startInfo.ArgumentList.Add("restore-crash-after-activation");
            startInfo.ArgumentList.Add(coordinatorDirectory);
            startInfo.ArgumentList.Add(targetPath);
            startInfo.ArgumentList.Add(backupPath);
            return new RestoreProcess(Process.Start(startInfo)!);
        }

        public async Task<string> ReadLineAsync()
        {
            string? line = await _process.StandardOutput.ReadLineAsync()
                .WaitAsync(TimeSpan.FromSeconds(30));
            if (line is not null)
            {
                return line;
            }

            await _process.WaitForExitAsync();
            string error = await _process.StandardError.ReadToEndAsync();
            throw new InvalidOperationException(
                $"Restore process exited without expected synchronization output. ExitCode={_process.ExitCode}; Error={error}");
        }

        public void Kill()
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }

        public async Task<int> WaitForExitAsync()
        {
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return _process.ExitCode;
        }

        public void Dispose()
        {
            Kill();
            _process.Dispose();
        }
    }

    private sealed class CoordinatedTestContextFactory : IDbContextFactory<ClinicDbContext>
    {
        private readonly DbContextOptions<ClinicDbContext> _options;
        private readonly DatabaseMaintenanceCoordinator _coordinator;

        public CoordinatedTestContextFactory(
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

        public ClinicDbContext CreateDbContext() =>
            new(_options, _coordinator);

        public Task<ClinicDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }
}
