namespace MaternityManagementSystem.Models;

public sealed record DatabaseBackupManifest
{
    public int FormatVersion { get; init; } = 1;

    public string Product { get; init; } = "Goldi";

    public string DatabaseProvider { get; init; } = "SQLite";

    public string BackupFileName { get; init; } = string.Empty;

    public DateTime BackupCreatedAtUtc { get; init; }

    public string ApplicationVersion { get; init; } = string.Empty;

    public bool MigrationHistoryAvailable { get; init; }

    public IReadOnlyList<DatabaseMigrationInfo> AppliedMigrations { get; init; } = [];
}

public sealed record DatabaseMigrationInfo(
    string MigrationId,
    string ProductVersion);
