using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Services;

/// <summary>
/// Performs normal application restores only against the active deployment database.
/// Internal maintenance restores may use an explicit path. Replacement is guarded by
/// maintenance, a durable journal, and a verified safety copy.
/// </summary>
public sealed class DatabaseRestoreService
{
    private const long MaximumRecoveryJournalSizeBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions JournalJsonOptions =
        new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly AuthorizationService _authorizationService;
    private readonly DatabaseBackupValidationService _validationService;
    private readonly IDbContextFactory<ClinicDbContext>? _contextFactory;
    private readonly DatabaseMaintenanceCoordinator _coordinator;
    private readonly DatabaseDeploymentConfiguration? _deploymentConfiguration;
    private readonly Func<DatabaseRestoreFaultPoint, CancellationToken, Task>? _faultInjector;
    private int _restoreInProgress;

    public DatabaseRestoreService(
        AuthorizationService authorizationService,
        DatabaseBackupValidationService validationService,
        IDbContextFactory<ClinicDbContext>? contextFactory = null,
        DatabaseMaintenanceCoordinator? coordinator = null,
        DatabaseDeploymentConfiguration? deploymentConfiguration = null)
        : this(authorizationService, validationService, contextFactory, coordinator, null,
            deploymentConfiguration ?? DatabaseDeploymentConfiguration.Current)
    {
    }

    internal DatabaseRestoreService(
        AuthorizationService authorizationService,
        DatabaseBackupValidationService validationService,
        IDbContextFactory<ClinicDbContext>? contextFactory,
        DatabaseMaintenanceCoordinator? coordinator,
        Func<DatabaseRestoreFaultPoint, CancellationToken, Task>? faultInjector)
        : this(authorizationService, validationService, contextFactory, coordinator,
            faultInjector, null)
    {
    }

    internal DatabaseRestoreService(
        AuthorizationService authorizationService,
        DatabaseBackupValidationService validationService,
        IDbContextFactory<ClinicDbContext>? contextFactory,
        DatabaseMaintenanceCoordinator? coordinator,
        Func<DatabaseRestoreFaultPoint, CancellationToken, Task>? faultInjector,
        DatabaseDeploymentConfiguration? deploymentConfiguration)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(validationService);
        _authorizationService = authorizationService;
        _validationService = validationService;
        _contextFactory = contextFactory;
        _coordinator = coordinator ?? DatabaseMaintenanceCoordinator.Shared;
        _faultInjector = faultInjector;
        _deploymentConfiguration = deploymentConfiguration;
    }

    public async Task<DatabaseRestoreResult> RestoreAsync(
        string targetDatabasePath,
        string candidateBackupPath,
        DatabaseRestoreOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        DatabaseDeploymentConfiguration deploymentConfiguration =
            _deploymentConfiguration ?? DatabaseDeploymentConfiguration.Current;
        if (!IsExpectedRestoreTarget(targetDatabasePath, deploymentConfiguration.DatabasePath))
        {
            return new DatabaseRestoreResult(Guid.NewGuid().ToString("N"),
                DatabaseRestoreState.Idle,
                DatabaseRestoreOutcome.Rejected,
                BackupAuthenticityStatus.Failed,
                "The restore target does not match the active deployment database.",
                null,
                null);
        }
        return await RestoreAtExplicitPathAsync(targetDatabasePath, candidateBackupPath,
            options, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<DatabaseRestoreResult> RestoreAtExplicitPathAsync(
        string targetDatabasePath,
        string candidateBackupPath,
        DatabaseRestoreOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        string operationId = Guid.NewGuid().ToString("N");
        if (Interlocked.CompareExchange(ref _restoreInProgress, 1, 0) != 0)
        {
            return new DatabaseRestoreResult(
                operationId,
                DatabaseRestoreState.Idle,
                DatabaseRestoreOutcome.Rejected,
                BackupAuthenticityStatus.Unverified,
                "Another restore operation is already in progress.",
                null,
                null);
        }

        try
        {
            await _authorizationService.EnsureAdminAsync().ConfigureAwait(false);
            UserSession actor = _authorizationService.CurrentUser
                ?? throw new UnauthorizedAccessException("An authenticated Admin session is required.");
            return await RestoreAuthorizedAsync(
                targetDatabasePath,
                candidateBackupPath,
                options,
                actor,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _restoreInProgress, 0);
        }
    }

    private async Task<DatabaseRestoreResult> RestoreAuthorizedAsync(
        string targetDatabasePath,
        string candidateBackupPath,
        DatabaseRestoreOptions options,
        UserSession actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        string operationId = Guid.NewGuid().ToString("N");
        string targetPath;
        string candidatePath;
        try
        {
            targetPath = Path.GetFullPath(targetDatabasePath);
            candidatePath = Path.GetFullPath(candidateBackupPath);
            if (!string.Equals(Path.GetExtension(targetPath), ".db", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(candidatePath), ".db", StringComparison.OrdinalIgnoreCase) ||
                PathsEqual(targetPath, candidatePath))
            {
                return await RejectAsync(operationId, candidatePath, actor,
                    "Choose a separate .db backup and an explicit .db target.",
                    BackupAuthenticityStatus.Failed).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return await RejectAsync(operationId, candidateBackupPath, actor,
                "The selected database path is invalid.", BackupAuthenticityStatus.Failed)
                .ConfigureAwait(false);
        }

        string manifestPath = DatabaseBackupService.GetManifestPath(candidatePath);
        if (!File.Exists(targetPath) || !File.Exists(candidatePath) || !File.Exists(manifestPath))
        {
            return await RejectAsync(operationId, candidatePath, actor,
                "The target database, candidate backup, or required manifest is missing.",
                BackupAuthenticityStatus.Failed).ConfigureAwait(false);
        }

        string? candidateSidecar =
            DatabaseBackupValidationService.FindSqliteSidecar(candidatePath);
        if (candidateSidecar is not null)
        {
            return await RejectAsync(operationId, candidatePath, actor,
                $"The selected backup has an adjacent SQLite sidecar file ('{candidateSidecar}') and is not a standalone backup package.",
                BackupAuthenticityStatus.Failed).ConfigureAwait(false);
        }

        string journalPath = GetJournalPath(targetPath);
        if (File.Exists(journalPath))
        {
            DatabaseRestoreRecoveryResult recovery = await RecoverAtStartupAsync(
                targetPath,
                cancellationToken).ConfigureAwait(false);
            if (!recovery.DatabaseAccessAllowed)
            {
                return new DatabaseRestoreResult(
                    operationId,
                    recovery.State,
                    DatabaseRestoreOutcome.RecoveryRequired,
                    BackupAuthenticityStatus.Failed,
                    "An earlier restore operation requires recovery before another restore can begin.",
                    recovery.SafetyBackupPath,
                    journalPath);
            }

            string archivedJournalPath = journalPath + $".history.{operationId}.json";
            File.Move(journalPath, archivedJournalPath);
        }
        DatabaseBackupValidationResult initialValidation;
        try
        {
            initialValidation = await _validationService
                .ValidateAsync(candidatePath, cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseRecoveryRequiredException)
        {
            return new DatabaseRestoreResult(
                operationId,
                DatabaseRestoreState.RecoveryRequired,
                DatabaseRestoreOutcome.RecoveryRequired,
                BackupAuthenticityStatus.Failed,
                "Database access is blocked until the existing maintenance recovery is resolved.",
                null,
                journalPath);
        }
        catch (DatabaseMaintenanceInProgressException)
        {
            return new DatabaseRestoreResult(
                operationId,
                DatabaseRestoreState.Idle,
                DatabaseRestoreOutcome.Rejected,
                BackupAuthenticityStatus.Unverified,
                "Another Goldi process currently owns database maintenance.",
                null,
                journalPath);
        }
        BackupAuthenticityStatus authenticity = initialValidation.Authenticity;
        if (!initialValidation.IsEligible ||
            authenticity == BackupAuthenticityStatus.Failed ||
            (authenticity != BackupAuthenticityStatus.Verified &&
             authenticity != BackupAuthenticityStatus.Unverified) ||
            (authenticity == BackupAuthenticityStatus.Unverified &&
             !options.AcknowledgeUnverifiedBackup))
        {
            string reason = !initialValidation.IsEligible
                ? initialValidation.Message
                : authenticity == BackupAuthenticityStatus.Failed
                    ? "The backup authenticity check failed."
                    : "The backup is unsigned. Explicit Admin acknowledgement is required to restore an unverified backup.";
            return await RejectAsync(
                operationId,
                candidatePath,
                actor,
                reason,
                authenticity).ConfigureAwait(false);
        }

        byte[] candidateHash = await HashFileAsync(candidatePath, cancellationToken)
            .ConfigureAwait(false);
        byte[] manifestHash = await HashFileAsync(manifestPath, cancellationToken)
            .ConfigureAwait(false);

        if (!string.Equals(
                Convert.ToHexString(candidateHash),
                Convert.ToHexString(await HashFileAsync(candidatePath, cancellationToken)
                    .ConfigureAwait(false)),
                StringComparison.Ordinal) ||
            !string.Equals(
                Convert.ToHexString(manifestHash),
                Convert.ToHexString(await HashFileAsync(manifestPath, cancellationToken)
                    .ConfigureAwait(false)),
                StringComparison.Ordinal))
        {
            return await RejectAsync(operationId, candidatePath, actor,
                "The backup package changed during validation.",
                BackupAuthenticityStatus.Failed).ConfigureAwait(false);
        }

        if (options.MaintenanceTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease? maintenance = null;
        DatabaseRestoreJournal? journal = null;
        bool replacementStarted = false;
        bool candidateActivated = false;
        bool preserveMarker = false;
        string? safetyPath = null;
        string? journalDirectory = null;
        try
        {
            maintenance = await _coordinator.AcquireMaintenanceAsync(
                options.MaintenanceTimeout,
                cancellationToken).ConfigureAwait(false);

            string targetDirectory = Path.GetDirectoryName(targetPath)
                ?? throw new IOException("The target database has no parent directory.");
            journalDirectory = Path.Combine(targetDirectory,
                $".{Path.GetFileName(targetPath)}.restore-artifacts");
            Directory.CreateDirectory(journalDirectory);
            DateTime now = DateTime.UtcNow;
            string safetyName = $"{Path.GetFileNameWithoutExtension(targetPath)}.safety.{operationId}.db";
            safetyPath = Path.Combine(journalDirectory, safetyName);
            string safetyManifestPath = DatabaseBackupService.GetManifestPath(safetyPath);
            string preparedPath = Path.Combine(journalDirectory,
                $"{Path.GetFileNameWithoutExtension(targetPath)}.candidate.{operationId}.db");
            string rollbackPath = Path.Combine(journalDirectory,
                $"{Path.GetFileNameWithoutExtension(targetPath)}.rollback.{operationId}.db");
            string replacedOriginalPath = Path.Combine(journalDirectory,
                $"{Path.GetFileNameWithoutExtension(targetPath)}.original.{operationId}.db");
            string archivedWalPath = targetPath + $".{operationId}.wal.recovery";
            string archivedShmPath = targetPath + $".{operationId}.shm.recovery";

            if (new[]
                {
                    safetyPath,
                    safetyManifestPath,
                    preparedPath,
                    rollbackPath,
                    replacedOriginalPath,
                    archivedWalPath,
                    archivedShmPath
                }
                .Any(File.Exists))
            {
                throw new IOException("A unique restore artifact path already exists.");
            }

            var manifest = await ReadManifestAsync(manifestPath, cancellationToken)
                .ConfigureAwait(false);
            if (manifest is null)
            {
                throw new InvalidDataException("The validated backup manifest could not be read again.");
            }

            journal = new DatabaseRestoreJournal
            {
                OperationId = operationId,
                OriginalDatabasePath = targetPath,
                CandidateDatabasePath = candidatePath,
                CandidateManifestPath = manifestPath,
                CandidateSha256 = Convert.ToHexString(candidateHash),
                ManifestSha256 = Convert.ToHexString(manifestHash),
                CandidateManifest = manifest,
                UnverifiedBackupAcknowledged =
                    authenticity != BackupAuthenticityStatus.Unverified ||
                    options.AcknowledgeUnverifiedBackup,
                SafetyBackupPath = safetyPath,
                SafetyManifestPath = safetyManifestPath,
                PreparedCandidatePath = preparedPath,
                RollbackCandidatePath = rollbackPath,
                ReplacedOriginalPath = replacedOriginalPath,
                ArchivedWalPath = archivedWalPath,
                ArchivedShmPath = archivedShmPath,
                State = DatabaseRestoreState.MaintenanceAcquired,
                Authenticity = authenticity,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ActorStaffId = actor.StaffId,
                ActorUsername = actor.Username,
                Events = [
                    NewEvent("RestoreRequested", actor, candidatePath, "Requested"),
                    NewEvent("CandidateValidation", actor, candidatePath, initialValidation.Status.ToString()),
                    NewEvent("BackupAuthenticity", actor, candidatePath, authenticity.ToString()),
                    NewEvent("MaintenanceAcquired", actor, candidatePath, "Success")
                ]
            };
            await WriteJournalAsync(journalPath, journal, cancellationToken)
                .ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterMaintenanceAcquiredPersisted,
                cancellationToken).ConfigureAwait(false);

            DatabaseBackupValidationResult finalCandidateValidation = await _validationService
                .ValidateUnderMaintenanceAsync(candidatePath, maintenance, cancellationToken)
                .ConfigureAwait(false);
            if (!finalCandidateValidation.IsEligible ||
                !HashMatches(candidatePath, journal.CandidateSha256) ||
                !HashMatches(manifestPath, journal.ManifestSha256))
            {
                throw new InvalidDataException(
                    "The backup package failed its immediate pre-restore revalidation.");
            }

            DatabaseJournalState journalState = await maintenance
                .InspectAndCheckpointWalAsync(targetPath, cancellationToken)
                .ConfigureAwait(false);
            if (journalState.JournalMode.Equals("wal", StringComparison.OrdinalIgnoreCase) &&
                new FileInfo(targetPath + "-wal").Exists &&
                new FileInfo(targetPath + "-wal").Length != 0)
            {
                throw new IOException("The active database WAL could not be fully checkpointed.");
            }

            if (File.Exists(targetPath + "-journal"))
            {
                throw new IOException(
                    "SQLite left a rollback journal beside the active database. Restore was stopped before replacement for operator review.");
            }

            string originalHash = Convert.ToHexString(
                await HashFileAsync(targetPath, cancellationToken).ConfigureAwait(false));
            long targetLength = new FileInfo(targetPath).Length;
            long candidateLength = new FileInfo(candidatePath).Length;
            EnsureFreeSpace(targetPath, targetLength, candidateLength);
            journal = journal with
            {
                OriginalDatabaseSha256 = originalHash,
                UpdatedAtUtc = DateTime.UtcNow
            };
            await WriteJournalAsync(journalPath, journal, cancellationToken)
                .ConfigureAwait(false);
            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.SafetyBackupCreating, "SafetyBackupCreating", actor,
                candidatePath, cancellationToken).ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterSafetyBackupCreatingPersisted,
                cancellationToken).ConfigureAwait(false);

            string safetyTemporaryPath = safetyPath + ".creating";
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.SafetyBackupCreation, cancellationToken)
                .ConfigureAwait(false);
            await CreateSnapshotAsync(targetPath, safetyTemporaryPath, cancellationToken)
                .ConfigureAwait(false);
            File.Move(safetyTemporaryPath, safetyPath);
            DatabaseBackupManifest safetyManifest = await CreateManifestAsync(
                safetyPath,
                cancellationToken).ConfigureAwait(false);
            await WriteManifestAsync(safetyManifestPath, safetyManifest, cancellationToken)
                .ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.SafetyBackupVerification, cancellationToken)
                .ConfigureAwait(false);
            DatabaseBackupValidationResult safetyValidation = await _validationService
                .ValidateUnderMaintenanceAsync(safetyPath, maintenance, cancellationToken)
                .ConfigureAwait(false);
            if (!safetyValidation.IsEligible)
            {
                throw new InvalidDataException(
                    $"The independent safety backup failed Goldi database validation: {safetyValidation.Message}");
            }

            string safetyHash = Convert.ToHexString(
                await HashFileAsync(safetyPath, cancellationToken).ConfigureAwait(false));
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.AfterSafetyBackup, cancellationToken)
                .ConfigureAwait(false);

            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.SafetyBackupVerified,
                "SafetyBackupVerified", actor, safetyPath, cancellationToken)
                .ConfigureAwait(false);
            journal = journal with
            {
                SafetyBackupSha256 = safetyHash,
                UpdatedAtUtc = DateTime.UtcNow
            };
            await WriteJournalAsync(journalPath, journal, cancellationToken)
                .ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterSafetyBackupVerifiedPersisted,
                cancellationToken).ConfigureAwait(false);

            CopyAndFlush(candidatePath, preparedPath);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.CandidatePreparation, cancellationToken)
                .ConfigureAwait(false);
            if (!HashMatches(preparedPath, journal.CandidateSha256))
            {
                throw new IOException("The prepared candidate differs from the validated backup.");
            }

            DatabaseBackupValidationResult preparedValidation = await _validationService
                .ValidateDatabaseUnderMaintenanceAsync(
                    preparedPath,
                    manifest,
                    maintenance,
                    cancellationToken).ConfigureAwait(false);
            if (!preparedValidation.IsEligible)
            {
                throw new InvalidDataException("The prepared candidate failed database verification.");
            }

            CopyAndFlush(safetyPath, rollbackPath);
            if (!HashMatches(rollbackPath, safetyHash))
            {
                throw new IOException("The rollback copy differs from the verified safety backup.");
            }

            journal = journal with
            {
                OriginalDatabaseSha256 = originalHash,
                SafetyBackupPath = safetyPath,
                SafetyManifestPath = safetyManifestPath,
                SafetyBackupSha256 = safetyHash,
                State = DatabaseRestoreState.CandidatePrepared,
                UpdatedAtUtc = DateTime.UtcNow,
                Events = AddEvent(journal.Events,
                    NewEvent("CandidatePrepared", actor, candidatePath, "Success"))
            };
            await WriteJournalAsync(journalPath, journal, cancellationToken)
                .ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.AfterCandidatePrepared, cancellationToken)
                .ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.BeforeActivation, cancellationToken)
                .ConfigureAwait(false);

            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.ReplacementStarted, "ReplacementStarted", actor,
                candidatePath, cancellationToken).ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterReplacementStartedPersisted,
                cancellationToken).ConfigureAwait(false);
            replacementStarted = true;
            if (File.Exists(targetPath + "-wal"))
            {
                File.Move(targetPath + "-wal", archivedWalPath);
            }
            if (File.Exists(targetPath + "-shm"))
            {
                File.Move(targetPath + "-shm", archivedShmPath);
            }
            journal = journal with { SidecarsArchived = true, UpdatedAtUtc = DateTime.UtcNow };
            await WriteJournalAsync(journalPath, journal, CancellationToken.None)
                .ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterSidecarsArchivedPersisted,
                CancellationToken.None).ConfigureAwait(false);

            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.DuringActivation,
                CancellationToken.None).ConfigureAwait(false);
            File.Replace(preparedPath, targetPath, replacedOriginalPath,
                ignoreMetadataErrors: true);
            candidateActivated = true;
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterFileReplaceBeforeActivationState,
                CancellationToken.None).ConfigureAwait(false);
            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.CandidateActivated, "CandidateActivated", actor,
                candidatePath, CancellationToken.None).ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.AfterActivation, CancellationToken.None)
                .ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.DuringCandidateVerification, CancellationToken.None)
                .ConfigureAwait(false);

            DatabaseBackupValidationResult restoredValidation = await _validationService
                .ValidateDatabaseUnderMaintenanceAsync(
                    targetPath,
                    manifest,
                    maintenance,
                    CancellationToken.None).ConfigureAwait(false);
            if (!restoredValidation.IsEligible || !await CanOpenWithGoldiContextAsync(
                    targetPath, maintenance).ConfigureAwait(false))
            {
                throw new InvalidDataException("The activated database did not pass post-restore verification.");
            }

            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.CandidateVerified, "CandidateVerification", actor,
                candidatePath, CancellationToken.None).ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterCandidateVerifiedPersisted,
                CancellationToken.None).ConfigureAwait(false);
            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.Completed, "RestoreCompleted", actor,
                candidatePath, CancellationToken.None).ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterCompletedPersisted,
                CancellationToken.None).ConfigureAwait(false);
            journal = await PersistAuditAndFingerprintAsync(
                journalPath, journal, targetPath, maintenance).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (journal is not null)
            {
                try
                {
                    if (replacementStarted && maintenance is not null &&
                        (candidateActivated || HashMatches(targetPath, journal.CandidateSha256)))
                    {
                        candidateActivated = true;
                        (journal, bool rollbackSucceeded) = await RollbackAsync(
                            journalPath,
                            journal,
                            maintenance,
                            actor,
                            exception).ConfigureAwait(false);
                        if (!rollbackSucceeded)
                        {
                            preserveMarker = true;
                            maintenance.PreserveRecoveryMarker();
                        }
                        else
                        {
                            journal = await PersistAuditAndFingerprintAsync(
                                journalPath, journal, targetPath, maintenance).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        bool originalUnchanged = journal.OriginalDatabaseSha256 is null ||
                            HashMatches(journal.OriginalDatabasePath, journal.OriginalDatabaseSha256);
                        if (originalUnchanged)
                        {
                            journal = await TransitionAsync(journalPath, journal,
                                DatabaseRestoreState.AbortedBeforeReplacement,
                                "RestoreFailedBeforeReplacement", actor,
                                journal.CandidateDatabasePath, CancellationToken.None,
                                SafeDiagnostic(exception)).ConfigureAwait(false);
                            if (maintenance is not null)
                            {
                                journal = await PersistAuditAndFingerprintAsync(
                                    journalPath, journal, targetPath, maintenance).ConfigureAwait(false);
                            }
                        }
                        else
                        {
                            journal = await MarkRecoveryRequiredAsync(
                                journalPath, journal, actor, exception).ConfigureAwait(false);
                            preserveMarker = true;
                            maintenance?.PreserveRecoveryMarker();
                        }
                    }
                }
                catch
                {
                    preserveMarker = true;
                    maintenance?.PreserveRecoveryMarker();
                }
            }

            if (journal is null)
            {
                return await RejectAsync(operationId, candidatePath, actor,
                    "Restore could not begin. The target database was not replaced.", authenticity)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            if (preserveMarker)
            {
                maintenance?.PreserveRecoveryMarker();
            }

            if (maintenance is not null)
            {
                try
                {
                    await maintenance.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    preserveMarker = true;
                }
            }
        }

        if (journal is null)
        {
            return new DatabaseRestoreResult(operationId, DatabaseRestoreState.RecoveryRequired,
                DatabaseRestoreOutcome.RecoveryRequired, authenticity,
                "Restore state is uncertain. Keep Goldi closed and preserve all restore artifacts.",
                safetyPath, journalPath);
        }

        if (preserveMarker || journal.State == DatabaseRestoreState.RecoveryRequired)
        {
            if (journal.State != DatabaseRestoreState.RecoveryRequired)
            {
                try
                {
                    journal = await MarkRecoveryRequiredAsync(
                        journalPath,
                        journal,
                        actor,
                        new IOException("Database maintenance could not be safely released."))
                        .ConfigureAwait(false);
                }
                catch
                {
                    // A retained coordinator marker still blocks database access.
                }
            }

            return new DatabaseRestoreResult(
                operationId,
                DatabaseRestoreState.RecoveryRequired,
                DatabaseRestoreOutcome.RecoveryRequired,
                authenticity,
                "Restore files are preserved, but database maintenance could not be safely released. Keep Goldi closed and require recovery review.",
                journal.SafetyBackupPath,
                journalPath);
        }

        return new DatabaseRestoreResult(
            operationId,
            journal.State,
            journal.State switch
            {
                DatabaseRestoreState.Completed => DatabaseRestoreOutcome.Completed,
                DatabaseRestoreState.RolledBack => DatabaseRestoreOutcome.RolledBack,
                DatabaseRestoreState.AbortedBeforeReplacement => DatabaseRestoreOutcome.Failed,
                _ => DatabaseRestoreOutcome.RecoveryRequired
            },
            authenticity,
            journal.State switch
            {
                DatabaseRestoreState.Completed => "The restored database passed verification.",
                DatabaseRestoreState.RolledBack => "Restore verification failed; the safety backup was restored and verified.",
                DatabaseRestoreState.AbortedBeforeReplacement => "Restore failed before replacement; the original database remains in place.",
                _ => "Restore state is uncertain. Keep Goldi closed and preserve all restore artifacts."
            },
            journal.SafetyBackupPath,
            journalPath);
    }

    internal async Task<DatabaseRestoreRecoveryResult> RecoverAtStartupAsync(
        string targetDatabasePath,
        CancellationToken cancellationToken = default)
    {
        string targetPath = Path.GetFullPath(targetDatabasePath);
        string journalPath = GetJournalPath(targetPath);
        if (!File.Exists(journalPath))
        {
            try
            {
                _coordinator.EnsureStartupAllowed();
                return new DatabaseRestoreRecoveryResult(
                    DatabaseRestoreState.Idle,
                    true,
                    "No interrupted restore operation was found.",
                    null,
                    null);
            }
            catch (DatabaseRecoveryRequiredException exception)
            {
                return new DatabaseRestoreRecoveryResult(
                    DatabaseRestoreState.RecoveryRequired,
                    false,
                    exception.Message,
                    null,
                    null);
            }
        }

        DatabaseRestoreJournal? journal;
        try
        {
            journal = await ReadJournalAsync(journalPath, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            return await PreserveUnknownRecoveryAsync(targetPath, journalPath, null,
                "The restore journal is missing, malformed, or unreadable.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (journal is null || !IsJournalPathSafe(journal, targetPath))
        {
            return await PreserveUnknownRecoveryAsync(targetPath, journalPath, journal,
                "The restore journal contains paths that do not match Goldi's recovery directory.", cancellationToken)
                .ConfigureAwait(false);
        }

        if (journal.State == DatabaseRestoreState.RecoveryRequired)
        {
            return await PreserveUnknownRecoveryAsync(targetPath, journalPath, journal,
                "The prior restore requires manual recovery; no database was selected automatically.", cancellationToken)
                .ConfigureAwait(false);
        }

        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease? maintenance = null;
        try
        {
            maintenance = await _coordinator.AcquireRecoveryMaintenanceAsync(
                TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);

            if (journal.State is DatabaseRestoreState.Completed or
                DatabaseRestoreState.RolledBack or
                DatabaseRestoreState.AbortedBeforeReplacement)
            {
                if (!await VerifyTerminalStateAsync(journal, maintenance, cancellationToken)
                    .ConfigureAwait(false))
                {
                    journal = await MarkRecoveryRequiredAsync(
                        journalPath, journal, null,
                        new InvalidDataException("The terminal restore state no longer matches the database files."))
                        .ConfigureAwait(false);
                    maintenance.PreserveRecoveryMarker();
                    return RecoveryResult(journal, journalPath, false,
                        "The recorded terminal state cannot be verified; all artifacts were preserved.");
                }

                journal = await WriteRecoveryAuditAsync(
                    journal, targetPath, maintenance, journalPath).ConfigureAwait(false);

                return RecoveryResult(journal, journalPath, true,
                    "The prior restore operation is in a verified terminal state.");
            }

            bool beforeActivation = journal.State is DatabaseRestoreState.MaintenanceAcquired or
                DatabaseRestoreState.SafetyBackupCreating or
                DatabaseRestoreState.SafetyBackupVerified or
                DatabaseRestoreState.CandidatePrepared or
                DatabaseRestoreState.ReplacementStarted;
            if (beforeActivation && await VerifyOriginalAtTargetAsync(
                    journal, maintenance, cancellationToken).ConfigureAwait(false))
            {
                journal = await TransitionAsync(journalPath, journal,
                    DatabaseRestoreState.AbortedBeforeReplacement,
                    "StartupRecoveredBeforeReplacement", null,
                    journal.CandidateDatabasePath, cancellationToken).ConfigureAwait(false);
                journal = await WriteRecoveryAuditAsync(
                    journal, targetPath, maintenance, journalPath).ConfigureAwait(false);
                return RecoveryResult(journal, journalPath, true,
                    "The original database is unchanged; the interrupted restore stopped before replacement.");
            }

            if (journal.State is DatabaseRestoreState.CandidateActivated or
                DatabaseRestoreState.CandidateVerified or
                DatabaseRestoreState.ReplacementStarted)
            {
                if (HashMatches(journal.OriginalDatabasePath, journal.SafetyBackupSha256) &&
                    await VerifySafetyAtTargetAsync(journal, maintenance, cancellationToken)
                        .ConfigureAwait(false))
                {
                    journal = await TransitionAsync(journalPath, journal,
                        DatabaseRestoreState.RolledBack,
                        "StartupConfirmedRollback", null,
                        journal.SafetyBackupPath, cancellationToken).ConfigureAwait(false);
                    journal = await WriteRecoveryAuditAsync(
                        journal, targetPath, maintenance, journalPath).ConfigureAwait(false);
                    return RecoveryResult(journal, journalPath, true,
                        "The safety backup is active and passed startup verification.");
                }

                if (HashMatches(journal.OriginalDatabasePath, journal.CandidateSha256) &&
                    await VerifyCandidateAtTargetAsync(journal, maintenance, cancellationToken)
                        .ConfigureAwait(false))
                {
                    journal = await TransitionAsync(journalPath, journal,
                        DatabaseRestoreState.CandidateVerified,
                        "StartupCandidateVerification", null,
                        journal.CandidateDatabasePath, cancellationToken).ConfigureAwait(false);
                    journal = await TransitionAsync(journalPath, journal,
                        DatabaseRestoreState.Completed,
                        "StartupRestoreCompleted", null,
                        journal.CandidateDatabasePath, cancellationToken).ConfigureAwait(false);
                    journal = await WriteRecoveryAuditAsync(
                        journal, targetPath, maintenance, journalPath).ConfigureAwait(false);
                    return RecoveryResult(journal, journalPath, true,
                        "The activated candidate passed startup recovery verification.");
                }

                (journal, bool rollbackSucceeded) = await RollbackAsync(
                    journalPath,
                    journal,
                    maintenance,
                    null,
                    new InvalidDataException("Startup verification of the activated candidate failed."))
                    .ConfigureAwait(false);
                if (!rollbackSucceeded)
                {
                    maintenance.PreserveRecoveryMarker();
                    return RecoveryResult(journal, journalPath, false,
                        "Startup could not verify the restored database or complete rollback. Manual recovery is required.");
                }

                journal = await WriteRecoveryAuditAsync(
                    journal, targetPath, maintenance, journalPath).ConfigureAwait(false);

                return RecoveryResult(journal, journalPath, true,
                    "Startup restored and verified the independent safety backup.");
            }

            if (journal.State == DatabaseRestoreState.RollingBack)
            {
                (journal, bool rollbackSucceeded) = await RollbackAsync(
                    journalPath,
                    journal,
                    maintenance,
                    null,
                    new InvalidDataException("Startup is continuing the previously persisted rollback."))
                    .ConfigureAwait(false);
                if (!rollbackSucceeded)
                {
                    maintenance.PreserveRecoveryMarker();
                    return RecoveryResult(journal, journalPath, false,
                        "Startup could not verify or complete the persisted rollback. Manual recovery is required.");
                }

                journal = await WriteRecoveryAuditAsync(
                    journal, targetPath, maintenance, journalPath).ConfigureAwait(false);
                return RecoveryResult(journal, journalPath, true,
                    "Startup completed and independently verified the persisted rollback.");
            }

            maintenance.PreserveRecoveryMarker();
            journal = await MarkRecoveryRequiredAsync(
                journalPath, journal, null,
                new InvalidDataException("The restore journal state is ambiguous or unsupported."))
                .ConfigureAwait(false);
            return RecoveryResult(journal, journalPath, false,
                "The restore journal state is ambiguous. All files were preserved for operator recovery.");
        }
        catch (Exception exception)
        {
            maintenance?.PreserveRecoveryMarker();
            journal = await TryMarkRecoveryRequiredAsync(journalPath, journal, exception)
                .ConfigureAwait(false);
            if (journal is null)
            {
                return new DatabaseRestoreRecoveryResult(
                    DatabaseRestoreState.RecoveryRequired,
                    false,
                    "Startup recovery failed before a valid recovery journal could be written.",
                    journalPath,
                    null);
            }
            return RecoveryResult(journal, journalPath, false,
                "Startup recovery could not prove a safe database state. Keep Goldi closed and preserve all artifacts.");
        }
        finally
        {
            if (maintenance is not null)
            {
                await maintenance.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public static string GetJournalPath(string targetDatabasePath) =>
        Path.GetFullPath(targetDatabasePath) + ".restore.json";

    private async Task<(DatabaseRestoreJournal Journal, bool Succeeded)> RollbackAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        UserSession? actor,
        Exception failure)
    {
        journal = await TransitionAsync(journalPath, journal,
            DatabaseRestoreState.RollingBack, "RollbackStarted", actor,
            journal.SafetyBackupPath, CancellationToken.None,
            SafeDiagnostic(failure)).ConfigureAwait(false);
        try
        {
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterRollbackStartedPersisted,
                CancellationToken.None).ConfigureAwait(false);

            if (HashMatches(journal.OriginalDatabasePath, journal.SafetyBackupSha256))
            {
                if (await VerifySafetyAtTargetAsync(journal, maintenance, CancellationToken.None)
                    .ConfigureAwait(false))
                {
                    journal = await TransitionAsync(journalPath, journal,
                        DatabaseRestoreState.RolledBack, "RollbackAlreadyActive", actor,
                        journal.SafetyBackupPath, CancellationToken.None).ConfigureAwait(false);
                    return (journal, true);
                }
            }

            if (File.Exists(journal.OriginalDatabasePath) &&
                !HashMatches(journal.OriginalDatabasePath, journal.CandidateSha256))
            {
                throw new InvalidDataException(
                    "The active database does not match the candidate being rolled back.");
            }

            if (string.IsNullOrWhiteSpace(journal.SafetyBackupPath) ||
                string.IsNullOrWhiteSpace(journal.SafetyBackupSha256) ||
                string.IsNullOrWhiteSpace(journal.RollbackCandidatePath) ||
                !HashMatches(journal.SafetyBackupPath, journal.SafetyBackupSha256) ||
                !HashMatches(journal.RollbackCandidatePath, journal.SafetyBackupSha256))
            {
                throw new InvalidDataException("The verified safety backup or rollback copy is unavailable.");
            }

            await InvokeFaultAsync(DatabaseRestoreFaultPoint.BeforeRollbackActivation,
                CancellationToken.None).ConfigureAwait(false);
            string failedCandidatePath = Path.Combine(
                Path.GetDirectoryName(journal.OriginalDatabasePath)!,
                $".{Path.GetFileName(journal.OriginalDatabasePath)}.{journal.OperationId}.failed-restore");
            if (File.Exists(failedCandidatePath))
            {
                throw new IOException("The unique failed-candidate recovery artifact already exists.");
            }
            if (File.Exists(journal.OriginalDatabasePath))
            {
                File.Replace(journal.RollbackCandidatePath,
                    journal.OriginalDatabasePath,
                    failedCandidatePath,
                    ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(journal.RollbackCandidatePath, journal.OriginalDatabasePath);
            }

            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterRollbackActivation,
                CancellationToken.None).ConfigureAwait(false);
            await InvokeFaultAsync(DatabaseRestoreFaultPoint.DuringRollbackVerification,
                CancellationToken.None).ConfigureAwait(false);
            DatabaseBackupManifest safetyManifest = await ReadManifestAsync(
                journal.SafetyManifestPath!, CancellationToken.None).ConfigureAwait(false)
                ?? throw new InvalidDataException("The safety backup manifest is missing.");
            DatabaseBackupValidationResult rollbackValidation = await _validationService
                .ValidateDatabaseUnderMaintenanceAsync(
                    journal.OriginalDatabasePath,
                    safetyManifest,
                    maintenance,
                    CancellationToken.None).ConfigureAwait(false);
            if (!rollbackValidation.IsEligible ||
                !HashMatches(journal.OriginalDatabasePath, journal.SafetyBackupSha256) ||
                !await CanOpenWithGoldiContextAsync(journal.OriginalDatabasePath, maintenance)
                    .ConfigureAwait(false))
            {
                throw new InvalidDataException("The rolled-back database failed independent verification.");
            }

            journal = await TransitionAsync(journalPath, journal,
                DatabaseRestoreState.RolledBack, "RollbackCompleted", actor,
                journal.SafetyBackupPath, CancellationToken.None).ConfigureAwait(false);
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterRolledBackPersisted,
                CancellationToken.None).ConfigureAwait(false);
            return (journal, true);
        }
        catch (Exception rollbackFailure)
        {
            journal = await MarkRecoveryRequiredAsync(
                journalPath,
                journal,
                actor,
                new AggregateException(failure, rollbackFailure)).ConfigureAwait(false);
            return (journal, false);
        }
    }

    private async Task<bool> VerifyCandidateAtTargetAsync(
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken)
    {
        bool candidateBytesMatch = HashMatches(
            journal.OriginalDatabasePath,
            journal.CandidateSha256);
        bool completedBytesMatch = journal.State == DatabaseRestoreState.Completed &&
            HashMatches(journal.OriginalDatabasePath, journal.VerifiedDatabaseSha256);
        if ((journal.Authenticity != BackupAuthenticityStatus.Verified &&
             journal.Authenticity != BackupAuthenticityStatus.Unverified) ||
            (journal.Authenticity == BackupAuthenticityStatus.Unverified &&
             !journal.UnverifiedBackupAcknowledged))
        {
            return false;
        }

        if (!candidateBytesMatch && !completedBytesMatch)
        {
            if (journal.State is not (DatabaseRestoreState.CandidateVerified or DatabaseRestoreState.Completed) ||
                journal.AuditEventsWritten ||
                !await HasAllJournalAuditEventsAsync(journal, maintenance).ConfigureAwait(false))
            {
                return false;
            }
        }

        DatabaseBackupManifest? manifest = journal.CandidateManifest;
        if (manifest is null)
        {
            return false;
        }

        DatabaseBackupValidationResult validation = await _validationService
            .ValidateDatabaseUnderMaintenanceAsync(
                journal.OriginalDatabasePath,
                manifest,
                maintenance,
                cancellationToken).ConfigureAwait(false);
        return validation.IsEligible && await CanOpenWithGoldiContextAsync(
            journal.OriginalDatabasePath, maintenance).ConfigureAwait(false);
    }

    private async Task<bool> VerifyTerminalStateAsync(
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken)
    {
        if (journal.State == DatabaseRestoreState.Completed)
        {
            if (journal.VerifiedDatabaseSha256 is not null &&
                !HashMatches(journal.OriginalDatabasePath, journal.VerifiedDatabaseSha256))
            {
                return false;
            }

            return await VerifyCandidateAtTargetAsync(journal, maintenance, cancellationToken)
                .ConfigureAwait(false);
        }

        if (journal.State == DatabaseRestoreState.RolledBack)
        {
            return await VerifySafetyAtTargetAsync(journal, maintenance, cancellationToken)
                .ConfigureAwait(false);
        }

        return await VerifyOriginalAtTargetAsync(journal, maintenance, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> VerifyOriginalAtTargetAsync(
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken)
    {
        bool originalBytesMatch = HashMatches(
            journal.OriginalDatabasePath,
            journal.OriginalDatabaseSha256);
        bool auditedOriginalBytesMatch =
            journal.State == DatabaseRestoreState.AbortedBeforeReplacement &&
            !journal.AuditEventsWritten &&
            await HasAllJournalAuditEventsAsync(journal, maintenance).ConfigureAwait(false);
        if ((!string.IsNullOrWhiteSpace(journal.OriginalDatabaseSha256) &&
             !originalBytesMatch &&
             !HashMatches(journal.OriginalDatabasePath, journal.VerifiedDatabaseSha256) &&
             !auditedOriginalBytesMatch))
        {
            return false;
        }

        try
        {
            DatabaseBackupManifest manifest = await CreateManifestAsync(
                journal.OriginalDatabasePath,
                cancellationToken).ConfigureAwait(false);
            DatabaseBackupValidationResult validation = await _validationService
                .ValidateDatabaseUnderMaintenanceAsync(
                    journal.OriginalDatabasePath,
                    manifest,
                    maintenance,
                    cancellationToken).ConfigureAwait(false);
            return validation.IsEligible && await CanOpenWithGoldiContextAsync(
                journal.OriginalDatabasePath, maintenance).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or SqliteException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<bool> VerifySafetyAtTargetAsync(
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        CancellationToken cancellationToken)
    {
        bool safetyBytesMatch = HashMatches(
            journal.OriginalDatabasePath,
            journal.SafetyBackupSha256);
        bool auditedSafetyBytesMatch =
            journal.State == DatabaseRestoreState.RolledBack &&
            !journal.AuditEventsWritten &&
            await HasAllJournalAuditEventsAsync(journal, maintenance).ConfigureAwait(false);
        if ((!safetyBytesMatch &&
             !HashMatches(journal.OriginalDatabasePath, journal.VerifiedDatabaseSha256) &&
             !auditedSafetyBytesMatch) ||
            string.IsNullOrWhiteSpace(journal.SafetyManifestPath))
        {
            return false;
        }

        DatabaseBackupManifest? manifest = await ReadManifestAsync(
            journal.SafetyManifestPath, cancellationToken).ConfigureAwait(false);
        if (manifest is null)
        {
            return false;
        }

        var result = await _validationService.ValidateDatabaseUnderMaintenanceAsync(
            journal.OriginalDatabasePath, manifest, maintenance, cancellationToken)
            .ConfigureAwait(false);
        return result.IsEligible && await CanOpenWithGoldiContextAsync(
            journal.OriginalDatabasePath, maintenance).ConfigureAwait(false);
    }

    private async Task<bool> CanOpenWithGoldiContextAsync(
        string path,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance)
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Pooling = false
            }.ToString())
            .Options;
        await using var context = new ClinicDbContext(options, maintenance);
        if (!await context.Database.CanConnectAsync().ConfigureAwait(false))
        {
            return false;
        }

        _ = await context.Database.GetAppliedMigrationsAsync().ConfigureAwait(false);
        return true;
    }

    private async Task<DatabaseRestoreRecoveryResult> PreserveUnknownRecoveryAsync(
        string targetPath,
        string journalPath,
        DatabaseRestoreJournal? journal,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var maintenance = await _coordinator.AcquireRecoveryMaintenanceAsync(
                TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (journal is not null)
            {
                journal = await MarkRecoveryRequiredAsync(
                    journalPath, journal, null,
                    new InvalidDataException(message)).ConfigureAwait(false);
            }
            maintenance.PreserveRecoveryMarker();
        }
        catch
        {
            // A stale marker or exclusive lock remains fail-closed for startup.
        }

        return new DatabaseRestoreRecoveryResult(
            DatabaseRestoreState.RecoveryRequired,
            false,
            message,
            journalPath,
            journal?.SafetyBackupPath);
    }

    private async Task<DatabaseRestoreJournal> MarkRecoveryRequiredAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        UserSession? actor,
        Exception exception) =>
        await TransitionAsync(journalPath, journal,
            DatabaseRestoreState.RecoveryRequired, "RecoveryRequired", actor,
            journal.SafetyBackupPath, CancellationToken.None,
            SafeDiagnostic(exception)).ConfigureAwait(false);

    private async Task<DatabaseRestoreJournal?> TryMarkRecoveryRequiredAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        Exception exception)
    {
        try
        {
            return await MarkRecoveryRequiredAsync(
                journalPath, journal, null, exception).ConfigureAwait(false);
        }
        catch
        {
            return journal;
        }
    }

    private async Task<DatabaseRestoreJournal> TransitionAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        DatabaseRestoreState state,
        string eventName,
        UserSession? actor,
        string? backupPath,
        CancellationToken cancellationToken,
        string? diagnostic = null)
    {
        var updated = journal with
        {
            State = state,
            UpdatedAtUtc = DateTime.UtcNow,
            Diagnostic = diagnostic,
            Events = AddEvent(journal.Events,
                NewEvent(eventName, actor, backupPath, state.ToString()))
        };
        await WriteJournalAsync(journalPath, updated, cancellationToken)
            .ConfigureAwait(false);
        return updated;
    }

    private static async Task WriteJournalAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        CancellationToken cancellationToken)
    {
        string temporaryPath = journalPath + $".{Guid.NewGuid():N}.tmp";
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(journal, JournalJsonOptions);
        await using (var stream = new FileStream(
                         temporaryPath,
                         FileMode.CreateNew,
                         FileAccess.Write,
                         FileShare.None,
                         4096,
                         FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(journalPath))
        {
            File.Replace(temporaryPath, journalPath, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporaryPath, journalPath);
        }
    }

    private static async Task<DatabaseRestoreJournal?> ReadJournalAsync(
        string journalPath,
        CancellationToken cancellationToken)
    {
        if (new FileInfo(journalPath).Length > MaximumRecoveryJournalSizeBytes)
        {
            throw new InvalidDataException("The restore recovery journal exceeds its supported size limit.");
        }

        await using var stream = new FileStream(
            journalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<DatabaseRestoreJournal>(
            stream, JournalJsonOptions, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<DatabaseBackupManifest?> ReadManifestAsync(
        string manifestPath,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            manifestPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<DatabaseBackupManifest>(
            stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<DatabaseBackupManifest> CreateManifestAsync(
        string databasePath,
        CancellationToken cancellationToken)
    {
        var migrations = new List<DatabaseMigrationInfo>();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            migrations.Add(new DatabaseMigrationInfo(reader.GetString(0), reader.GetString(1)));
        }

        if (migrations.Count == 0)
        {
            throw new InvalidDataException("The safety backup has no migration history.");
        }

        return new DatabaseBackupManifest
        {
            BackupFileName = Path.GetFileName(databasePath),
            BackupCreatedAtUtc = DateTime.UtcNow,
            ApplicationVersion = typeof(DatabaseRestoreService).Assembly.GetName().Version?.ToString()
                ?? "unknown",
            MigrationHistoryAvailable = true,
            AppliedMigrations = migrations
        };
    }

    private static async Task WriteManifestAsync(
        string path,
        DatabaseBackupManifest manifest,
        CancellationToken cancellationToken)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(
            manifest,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        await using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static async Task CreateSnapshotAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(destinationPath))
        {
            throw new IOException("The unique safety backup temporary file already exists.");
        }

        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        await source.OpenAsync(cancellationToken).ConfigureAwait(false);
        await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
        await Task.Run(() => source.BackupDatabase(destination), cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // A snapshot of a WAL-mode source can retain WAL mode on the destination.
        // Force the completed online-backup snapshot into a standalone database
        // before closing and renaming it; validation intentionally rejects
        // packages with adjacent SQLite sidecars.
        await using (var journalMode = destination.CreateCommand())
        {
            journalMode.CommandText = "PRAGMA journal_mode=DELETE;";
            string? mode = (string?)await journalMode.ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(mode, "delete", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(
                    "The safety snapshot could not be finalized as a standalone SQLite database.");
            }
        }

        destination.Close();
        source.Close();
        using var flush = new FileStream(destinationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        flush.Flush(flushToDisk: true);
    }

    private async Task InvokeFaultAsync(
        DatabaseRestoreFaultPoint point,
        CancellationToken cancellationToken)
    {
        if (_faultInjector is not null)
        {
            await _faultInjector(point, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<DatabaseRestoreResult> RejectAsync(
        string operationId,
        string backupPath,
        UserSession actor,
        string reason,
        BackupAuthenticityStatus authenticity)
    {
        await TryWriteAuditEventsAsync(new DatabaseRestoreJournal
        {
            OperationId = operationId,
            CandidateDatabasePath = backupPath,
            State = DatabaseRestoreState.Idle,
            Authenticity = authenticity,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
            ActorStaffId = actor.StaffId,
            ActorUsername = actor.Username,
            Events = [NewEvent("RestoreRejected", actor, backupPath, "Rejected")]
        }).ConfigureAwait(false);
        return new DatabaseRestoreResult(
            operationId,
            DatabaseRestoreState.Idle,
            DatabaseRestoreOutcome.Rejected,
            authenticity,
            reason,
            null,
            null);
    }

    private async Task<bool> TryWriteAuditEventsAsync(DatabaseRestoreJournal journal)
    {
        try
        {
            await using ClinicDbContext context = _contextFactory is null
                ? new ClinicDbContext()
                : await _contextFactory.CreateDbContextAsync().ConfigureAwait(false);
            foreach (DatabaseRestoreAuditEvent restoreEvent in journal.Events)
            {
                context.AuditLogs.Add(new AuditLog
                {
                    StaffId = restoreEvent.StaffId,
                    Username = restoreEvent.Username ?? "Goldi recovery",
                    Action = $"DatabaseRestore:{restoreEvent.Event}",
                    EntityType = "DatabaseRestore",
                    Details = $"Operation {journal.OperationId}; event {restoreEvent.Event}; outcome {restoreEvent.Outcome}; backup {restoreEvent.BackupFileName ?? "unavailable"}.",
                    OccurredAtUtc = restoreEvent.OccurredAtUtc
                });
            }

            if (journal.Events.Count > 0)
            {
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            return true;
        }
        catch
        {
            // The durable journal remains the recovery and audit record when
            // the clinic database is unavailable or the audit write fails.
            return false;
        }
    }

    private async Task<bool> TryWriteAuditEventsUnderMaintenanceAsync(
        DatabaseRestoreJournal journal,
        string targetPath,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance)
    {
        if (journal.AuditEventsWritten)
        {
            return true;
        }

        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = targetPath,
                Pooling = false
            }.ToString())
            .Options;
        try
        {
            await using var context = new ClinicDbContext(options, maintenance);
            foreach (DatabaseRestoreAuditEvent restoreEvent in journal.Events)
            {
                string action = $"DatabaseRestore:{restoreEvent.Event}";
                string details = $"Operation {journal.OperationId}; event {restoreEvent.Event}; outcome {restoreEvent.Outcome}; backup {restoreEvent.BackupFileName ?? "unavailable"}.";
                bool alreadyRecorded = await context.AuditLogs.AnyAsync(
                    audit => audit.Action == action && audit.Details == details)
                    .ConfigureAwait(false);
                if (alreadyRecorded)
                {
                    continue;
                }

                context.AuditLogs.Add(new AuditLog
                {
                    StaffId = restoreEvent.StaffId,
                    Username = restoreEvent.Username ?? "Goldi recovery",
                    Action = action,
                    EntityType = "DatabaseRestore",
                    Details = details,
                    OccurredAtUtc = restoreEvent.OccurredAtUtc
                });
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
            return true;
        }
        catch
        {
            // Restore events remain in the flushed recovery journal if the
            // clinic database audit table cannot be written.
            return false;
        }
    }

    private async Task<bool> HasAllJournalAuditEventsAsync(
        DatabaseRestoreJournal journal,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance)
    {
        if (journal.Events.Count == 0)
        {
            return false;
        }

        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = journal.OriginalDatabasePath,
                Pooling = false
            }.ToString())
            .Options;
        try
        {
            await using var context = new ClinicDbContext(options, maintenance);
            foreach (DatabaseRestoreAuditEvent restoreEvent in journal.Events)
            {
                string action = $"DatabaseRestore:{restoreEvent.Event}";
                string details = $"Operation {journal.OperationId}; event {restoreEvent.Event}; outcome {restoreEvent.Outcome}; backup {restoreEvent.BackupFileName ?? "unavailable"}.";
                if (!await context.AuditLogs.AnyAsync(
                        audit => audit.Action == action && audit.Details == details)
                    .ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<DatabaseRestoreJournal> WriteRecoveryAuditAsync(
        DatabaseRestoreJournal journal,
        string targetPath,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance,
        string journalPath)
    {
        if (journal.AuditEventsWritten)
        {
            return journal;
        }

        if (await TryWriteAuditEventsUnderMaintenanceAsync(
                journal, targetPath, maintenance).ConfigureAwait(false))
        {
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterAuditDatabaseCommit,
                CancellationToken.None).ConfigureAwait(false);
            journal = journal with
            {
                AuditEventsWritten = true,
                VerifiedDatabaseSha256 = Convert.ToHexString(
                    await HashFileAsync(targetPath, CancellationToken.None).ConfigureAwait(false)),
                UpdatedAtUtc = DateTime.UtcNow
            };
        }
        else
        {
            journal = journal with
            {
                Diagnostic = "Database audit persistence failed during recovery; operation events remain in the recovery journal.",
                UpdatedAtUtc = DateTime.UtcNow
            };
        }

        await WriteJournalAsync(journalPath, journal, CancellationToken.None)
            .ConfigureAwait(false);
        return journal;
    }

    private async Task<DatabaseRestoreJournal> PersistAuditAndFingerprintAsync(
        string journalPath,
        DatabaseRestoreJournal journal,
        string targetPath,
        DatabaseMaintenanceCoordinator.DatabaseMaintenanceLease maintenance)
    {
        if (await TryWriteAuditEventsUnderMaintenanceAsync(
                journal, targetPath, maintenance).ConfigureAwait(false))
        {
            await InvokeFaultAsync(
                DatabaseRestoreFaultPoint.AfterAuditDatabaseCommit,
                CancellationToken.None).ConfigureAwait(false);
            journal = journal with
            {
                AuditEventsWritten = true,
                VerifiedDatabaseSha256 = Convert.ToHexString(
                    await HashFileAsync(targetPath, CancellationToken.None).ConfigureAwait(false)),
                UpdatedAtUtc = DateTime.UtcNow
            };
        }
        else
        {
            journal = journal with
            {
                Diagnostic = "Database audit persistence failed; operation events remain in the recovery journal.",
                UpdatedAtUtc = DateTime.UtcNow
            };
        }

        await WriteJournalAsync(journalPath, journal, CancellationToken.None)
            .ConfigureAwait(false);
        return journal;
    }

    private static DatabaseRestoreAuditEvent NewEvent(
        string name,
        UserSession? actor,
        string? path,
        string outcome) => new(
        name,
        DateTime.UtcNow,
        actor?.StaffId,
        actor?.Username,
        outcome,
        path is null ? null : Path.GetFileName(path));

    private static IReadOnlyList<DatabaseRestoreAuditEvent> AddEvent(
        IReadOnlyList<DatabaseRestoreAuditEvent> events,
        params DatabaseRestoreAuditEvent[] additions) => events.Concat(additions).ToArray();

    private static string SafeDiagnostic(Exception exception) =>
        exception is InvalidDataException or IOException or TimeoutException
            ? exception.Message
            : "An unexpected restore error occurred.";

    internal static bool PathsEqual(string first, string second)
    {
        try
        {
            string normalizedFirst = Path.GetFullPath(first.Replace('/', Path.DirectorySeparatorChar))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedSecond = Path.GetFullPath(second.Replace('/', Path.DirectorySeparatorChar))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(normalizedFirst, normalizedSecond,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static bool IsExpectedRestoreTarget(string targetPath, string configuredPath) =>
        !string.IsNullOrWhiteSpace(targetPath) && PathsEqual(targetPath, configuredPath);

    private static async Task<byte[]> HashFileAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private static bool HashMatches(string path, string? expectedHex)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(expectedHex) || !File.Exists(path))
        {
            return false;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expectedHex,
            StringComparison.Ordinal);
    }

    private static void CopyAndFlush(string sourcePath, string destinationPath)
    {
        using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read,
            FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        using var destination = new FileStream(destinationPath, FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.WriteThrough);
        source.CopyTo(destination);
        destination.Flush(flushToDisk: true);
    }

    private static void EnsureFreeSpace(string targetPath, long targetSize, long candidateSize)
    {
        string root = Path.GetPathRoot(Path.GetFullPath(targetPath))
            ?? throw new IOException("Could not determine the target volume.");
        var drive = new DriveInfo(root);
        // At peak the safety copy, rollback copy, and File.Replace backup of
        // the original can coexist with the prepared candidate.
        long required = checked((3 * targetSize) + candidateSize + (32L * 1024 * 1024));
        if (drive.AvailableFreeSpace < required)
        {
            throw new IOException("There is not enough free space for a verified safety backup, candidate, and rollback copy.");
        }
    }

    private static bool IsJournalPathSafe(DatabaseRestoreJournal? journal, string targetPath)
    {
        if (journal is null || journal.FormatVersion != 1 ||
            !Enum.IsDefined(journal.State) ||
            !Enum.IsDefined(journal.Authenticity) ||
            !Guid.TryParseExact(journal.OperationId, "N", out _))
        {
            return false;
        }

        try
        {
            if (!PathsEqual(journal.OriginalDatabasePath, targetPath) ||
                string.IsNullOrWhiteSpace(journal.CandidateDatabasePath) ||
                !Path.IsPathFullyQualified(journal.CandidateDatabasePath) ||
                !string.Equals(Path.GetExtension(journal.CandidateDatabasePath), ".db",
                    StringComparison.OrdinalIgnoreCase) ||
                PathsEqual(journal.CandidateDatabasePath, targetPath) ||
                journal.CandidateManifest is null ||
                !string.Equals(journal.CandidateManifest.BackupFileName,
                    Path.GetFileName(journal.CandidateDatabasePath), StringComparison.Ordinal) ||
                !PathsEqual(journal.CandidateManifestPath,
                    DatabaseBackupService.GetManifestPath(journal.CandidateDatabasePath)))
            {
                return false;
            }

            string artifactsDirectory = Path.Combine(
                Path.GetDirectoryName(targetPath)!,
                $".{Path.GetFileName(targetPath)}.restore-artifacts");
            string suffix = journal.OperationId;
            string baseName = Path.GetFileNameWithoutExtension(targetPath);
            string safetyPath = Path.Combine(artifactsDirectory, $"{baseName}.safety.{suffix}.db");
            string preparedPath = Path.Combine(artifactsDirectory, $"{baseName}.candidate.{suffix}.db");
            string rollbackPath = Path.Combine(artifactsDirectory, $"{baseName}.rollback.{suffix}.db");
            string replacedPath = Path.Combine(artifactsDirectory, $"{baseName}.original.{suffix}.db");
            string walPath = targetPath + $".{suffix}.wal.recovery";
            string shmPath = targetPath + $".{suffix}.shm.recovery";

            return PathsEqual(journal.SafetyBackupPath!, safetyPath) &&
                PathsEqual(journal.SafetyManifestPath!, DatabaseBackupService.GetManifestPath(safetyPath)) &&
                PathsEqual(journal.PreparedCandidatePath!, preparedPath) &&
                PathsEqual(journal.RollbackCandidatePath!, rollbackPath) &&
                PathsEqual(journal.ReplacedOriginalPath!, replacedPath) &&
                PathsEqual(journal.ArchivedWalPath!, walPath) &&
                PathsEqual(journal.ArchivedShmPath!, shmPath);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static DatabaseRestoreRecoveryResult RecoveryResult(
        DatabaseRestoreJournal journal,
        string journalPath,
        bool allowed,
        string message) => new(
        journal.State,
        allowed,
        message,
        journalPath,
        journal.SafetyBackupPath);
}
