namespace MaternityManagementSystem.Models;

public enum DatabaseRestoreState
{
    Idle,
    MaintenanceAcquired,
    SafetyBackupCreating,
    SafetyBackupVerified,
    CandidatePrepared,
    ReplacementStarted,
    CandidateActivated,
    CandidateVerified,
    Completed,
    AbortedBeforeReplacement,
    RollingBack,
    RolledBack,
    RecoveryRequired
}

public enum DatabaseRestoreOutcome
{
    Completed,
    Rejected,
    RolledBack,
    Failed,
    RecoveryRequired
}

public enum DatabaseRestoreFaultPoint
{
    AfterMaintenanceAcquiredPersisted,
    AfterSafetyBackupCreatingPersisted,
    AfterSafetyBackupVerifiedPersisted,
    SafetyBackupCreation,
    SafetyBackupVerification,
    AfterSafetyBackup,
    CandidatePreparation,
    AfterCandidatePrepared,
    BeforeActivation,
    AfterReplacementStartedPersisted,
    DuringActivation,
    AfterSidecarsArchivedPersisted,
    AfterFileReplaceBeforeActivationState,
    AfterActivation,
    AfterCandidateVerifiedPersisted,
    AfterCompletedPersisted,
    AfterAuditDatabaseCommit,
    AfterRollbackStartedPersisted,
    AfterRollbackActivation,
    AfterRolledBackPersisted,
    DuringCandidateVerification,
    BeforeRollbackActivation,
    DuringRollbackVerification
}

public sealed record DatabaseRestoreOptions
{
    public bool AcknowledgeUnverifiedBackup { get; init; }

    public TimeSpan MaintenanceTimeout { get; init; } = TimeSpan.FromMinutes(2);
}

public sealed record DatabaseRestoreResult(
    string OperationId,
    DatabaseRestoreState State,
    DatabaseRestoreOutcome Outcome,
    BackupAuthenticityStatus Authenticity,
    string Message,
    string? SafetyBackupPath,
    string? RecoveryJournalPath);

public sealed record DatabaseRestoreRecoveryResult(
    DatabaseRestoreState State,
    bool DatabaseAccessAllowed,
    string Message,
    string? RecoveryJournalPath,
    string? SafetyBackupPath);

public sealed record DatabaseRestoreAuditEvent(
    string Event,
    DateTime OccurredAtUtc,
    int? StaffId,
    string? Username,
    string Outcome,
    string? BackupFileName);

internal sealed record DatabaseRestoreJournal
{
    public int FormatVersion { get; init; } = 1;

    public string OperationId { get; init; } = string.Empty;

    public string OriginalDatabasePath { get; init; } = string.Empty;

    public string CandidateDatabasePath { get; init; } = string.Empty;

    public string CandidateManifestPath { get; init; } = string.Empty;

    public string? CandidateSha256 { get; init; }

    public string? ManifestSha256 { get; init; }

    public DatabaseBackupManifest? CandidateManifest { get; init; }

    public bool UnverifiedBackupAcknowledged { get; init; }

    public string? SafetyBackupPath { get; init; }

    public string? SafetyManifestPath { get; init; }

    public string? SafetyBackupSha256 { get; init; }

    public string? OriginalDatabaseSha256 { get; init; }

    public string? VerifiedDatabaseSha256 { get; init; }

    public bool AuditEventsWritten { get; init; }

    public string? PreparedCandidatePath { get; init; }

    public string? RollbackCandidatePath { get; init; }

    public string? ReplacedOriginalPath { get; init; }

    public string? ArchivedWalPath { get; init; }

    public string? ArchivedShmPath { get; init; }

    public bool SidecarsArchived { get; init; }

    public DatabaseRestoreState State { get; init; }

    public BackupAuthenticityStatus Authenticity { get; init; }

    public DateTime CreatedAtUtc { get; init; }

    public DateTime UpdatedAtUtc { get; init; }

    public int? ActorStaffId { get; init; }

    public string? ActorUsername { get; init; }

    public string? Diagnostic { get; init; }

    public IReadOnlyList<DatabaseRestoreAuditEvent> Events { get; init; } = [];
}
