namespace MaternityManagementSystem.Models;

public enum DatabaseBackupValidationStatus
{
    Eligible,
    BackupFileNotFound,
    InvalidFileType,
    EmptyBackupFile,
    MissingManifest,
    MalformedManifest,
    InvalidManifest,
    UnsupportedBackupFormat,
    IncompatibleDatabaseVersion,
    InvalidSqliteDatabase,
    DatabaseIntegrityFailure,
    ForeignKeyIntegrityFailure,
    MissingGoldiStructure,
    IncompatibleMigrationState,
    FileAccessFailure,
    IncompleteBackupPackage,
    BackupTooLarge,
    ManifestTooLarge,
    ValidationTimedOut
}

public enum BackupAuthenticityStatus
{
    Verified,
    Unverified,
    Failed
}

public sealed record DatabaseBackupValidationResult(
    DatabaseBackupValidationStatus Status,
    string Message,
    string? BackupFileName,
    string? BackupCreatedAtUtc,
    string? ApplicationVersion,
    int? AppliedMigrationCount)
{
    public bool IsEligible => Status == DatabaseBackupValidationStatus.Eligible;

    public BackupAuthenticityStatus Authenticity { get; init; } =
        BackupAuthenticityStatus.Unverified;
}

public sealed record DatabaseBackupValidationOptions
{
    public long MaximumBackupSizeBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    public long MaximumManifestSizeBytes { get; init; } = 1024 * 1024;

    public TimeSpan ValidationTimeout { get; init; } = TimeSpan.FromMinutes(5);
}
