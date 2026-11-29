using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public class DatabaseBackupServiceTests
{
    [Fact]
    public async Task CreateBackupAsync_WhenAdmin_CreatesValidatedBackupWithData()
    {
        await using var database = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Admin);

        await using (var migrationContext =
                     await database.Factory.CreateDbContextAsync())
        {
            await migrationContext.Database.ExecuteSqlRawAsync(
                "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL); " +
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) " +
                "VALUES ('20261126210209_AddPatientSmsConsentGeneration', '10.0.14');");
        }

        await using var writerContext =
            await database.Factory.CreateDbContextAsync();
        await writerContext.Database.OpenConnectionAsync();
        await using (var journalModeCommand =
                     writerContext.Database.GetDbConnection().CreateCommand())
        {
            journalModeCommand.CommandText = "PRAGMA journal_mode=WAL;";
            Assert.Equal("wal", await journalModeCommand.ExecuteScalarAsync());
        }

        writerContext.Patients.Add(new Patient
        {
            PatientNumber = "BACKUP-TEST-001",
            FirstName = "Backup",
            LastName = "Patient"
        });
        await writerContext.SaveChangesAsync();

        string backupPath = await backupService.CreateBackupAsync(
            destination.Path);

        Assert.True(File.Exists(backupPath));
        Assert.Matches(
            "^Golddie_Backup_\\d{8}_\\d{6}_\\d{3}_[a-f0-9]{32}\\.db$",
            System.IO.Path.GetFileName(backupPath));
        Assert.Equal(2, Directory.GetFiles(destination.Path).Length);

        await using (var backupContext =
            await new TestClinicDbContextFactory(backupPath)
                .CreateDbContextAsync())
        {
            var patient = await backupContext.Patients.SingleAsync();

            Assert.Equal("BACKUP-TEST-001", patient.PatientNumber);
            Assert.True(await backupContext.Database
                .CanConnectAsync());
        }

        await using var backupConnection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = backupPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());

        await backupConnection.OpenAsync();

        await using (var integrityCommand = backupConnection.CreateCommand())
        {
            integrityCommand.CommandText = "PRAGMA integrity_check;";

            Assert.Equal(
                "ok",
                await integrityCommand.ExecuteScalarAsync());
        }

        await using var foreignKeyCommand = backupConnection.CreateCommand();
        foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";

        await using var foreignKeyReader =
            await foreignKeyCommand.ExecuteReaderAsync();

        Assert.False(await foreignKeyReader.ReadAsync());

        string manifestPath = DatabaseBackupService.GetManifestPath(backupPath);
        Assert.True(File.Exists(manifestPath));
        DatabaseBackupManifest manifest = Assert.IsType<DatabaseBackupManifest>(
            JsonSerializer.Deserialize<DatabaseBackupManifest>(
                await File.ReadAllTextAsync(manifestPath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(1, manifest.FormatVersion);
        Assert.Equal("Goldi", manifest.Product);
        Assert.Equal("SQLite", manifest.DatabaseProvider);
        Assert.Equal(System.IO.Path.GetFileName(backupPath), manifest.BackupFileName);
        Assert.NotEqual("unknown", manifest.ApplicationVersion);
        Assert.True(manifest.MigrationHistoryAvailable);
        Assert.Collection(
            manifest.AppliedMigrations,
            migration =>
            {
                Assert.Equal(
                    "20261126210209_AddPatientSmsConsentGeneration",
                    migration.MigrationId);
                Assert.Equal("10.0.14", migration.ProductVersion);
            });

        string secondBackupPath = await backupService.CreateBackupAsync(
            destination.Path);
        Assert.NotEqual(backupPath, secondBackupPath);
        Assert.True(File.Exists(DatabaseBackupService.GetManifestPath(secondBackupPath)));

        await using var auditContext =
            await database.Factory.CreateDbContextAsync();
        var backupAudits = await auditContext.AuditLogs
            .Where(log => log.EntityType == "DatabaseBackup")
            .ToListAsync();
        Assert.Equal(2, backupAudits.Count);
        Staff backupAdmin = await auditContext.StaffMembers.SingleAsync();
        Assert.All(backupAudits, audit =>
        {
            Assert.StartsWith("backup-test-", audit.Username);
            Assert.Equal(backupAdmin.Id, audit.StaffId);
            Assert.Equal("BackupCreated", audit.Action);
            Assert.Contains("Outcome: Success", audit.Details);
            Assert.InRange(
                audit.OccurredAtUtc,
                DateTime.UtcNow.AddMinutes(-2),
                DateTime.UtcNow.AddMinutes(1));
            Assert.DoesNotContain("BACKUP-TEST-001", audit.Details);
        });
    }

    [Fact]
    public async Task CreateBackupAsync_WhenNurse_ThrowsAndCreatesNoFile()
    {
        await using var database = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Staff);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => backupService.CreateBackupAsync(destination.Path));

        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenDestinationDoesNotExist_ThrowsGenericFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Admin);
        string missingDirectory = System.IO.Path.Combine(
            destination.Path,
            "missing-folder");

        var exception = await Assert.ThrowsAsync<IOException>(
            () => backupService.CreateBackupAsync(missingDirectory));

        Assert.DoesNotContain(missingDirectory, exception.Message);
        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenSourceIsNotGoldiDatabase_CreatesNoBackup()
    {
        await using var authorizationDatabase = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        using var sourceDirectory = TemporaryDirectory.Create();
        string emptyDatabasePath = System.IO.Path.Combine(
            sourceDirectory.Path,
            "empty.db");
        await using (var emptyConnection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = emptyDatabasePath,
                             Mode = SqliteOpenMode.ReadWriteCreate,
                             Pooling = false
                         }.ToString()))
        {
            await emptyConnection.OpenAsync();
        }

        var backupService = await CreateBackupServiceAsync(
            authorizationDatabase.Factory,
            StaffRoles.Admin,
            new TestClinicDbContextFactory(emptyDatabasePath));

        await Assert.ThrowsAsync<IOException>(
            () => backupService.CreateBackupAsync(destination.Path));

        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenForeignKeyCheckFindsViolation_CreatesNoBackup()
    {
        await using var database = await TestDatabase.CreateAsync();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Admin);
        using var destination = TemporaryDirectory.Create();

        await using (var context = await database.Factory.CreateDbContextAsync())
        {
            await context.Database.OpenConnectionAsync();
            var connection = (SqliteConnection)context.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE BackupFkParent (Id INTEGER PRIMARY KEY); " +
                "CREATE TABLE BackupFkChild (Id INTEGER PRIMARY KEY, ParentId INTEGER NOT NULL, FOREIGN KEY (ParentId) REFERENCES BackupFkParent(Id)); " +
                "PRAGMA foreign_keys=OFF; " +
                "INSERT INTO BackupFkChild (Id, ParentId) VALUES (1, 999); " +
                "PRAGMA foreign_keys=ON;";
            await command.ExecuteNonQueryAsync();

            await using var historyCommand = connection.CreateCommand();
            historyCommand.CommandText =
                "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL); " +
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('test-migration', '10.0.14');";
            await historyCommand.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<IOException>(
            () => backupService.CreateBackupAsync(destination.Path));

        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenAuditWriteFails_PreservesCreatedBackup()
    {
        await using var database = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Admin);

        await using (var context = await database.Factory.CreateDbContextAsync())
        {
            await context.Database.ExecuteSqlRawAsync(
                "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL); " +
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('test-migration', '10.0.14'); " +
                "CREATE TRIGGER RejectBackupAudit BEFORE INSERT ON AuditLogs " +
                "WHEN NEW.EntityType = 'DatabaseBackup' " +
                "BEGIN SELECT RAISE(ABORT, 'forced backup audit failure'); END;");
        }

        DatabaseBackupAuditException exception = await Assert.ThrowsAsync<DatabaseBackupAuditException>(
            () => backupService.CreateBackupAsync(destination.Path));

        Assert.True(File.Exists(exception.BackupPath));
        Assert.True(File.Exists(DatabaseBackupService.GetManifestPath(exception.BackupPath)));
        Assert.Equal(2, Directory.GetFiles(destination.Path).Length);
        Assert.Empty(Directory.GetFiles(destination.Path, "*.tmp"));
    }

    [Fact]
    public async Task CreateBackupAsync_WhenCancelledBeforeCopy_CreatesNoFiles()
    {
        await using var database = await TestDatabase.CreateAsync();
        using var destination = TemporaryDirectory.Create();
        var backupService = await CreateBackupServiceAsync(
            database.Factory,
            StaffRoles.Admin);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => backupService.CreateBackupAsync(
                destination.Path,
                cancellation.Token));

        Assert.Empty(Directory.GetFiles(destination.Path));
    }

    private static async Task<DatabaseBackupService> CreateBackupServiceAsync(
        TestClinicDbContextFactory contextFactory,
        string role,
        IDbContextFactory<ClinicDbContext>? backupContextFactory = null)
    {
        int staffId;
        string securityStamp;
        string username = $"backup-test-{Guid.NewGuid():N}";

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            var staff = new Staff
            {
                Username = username,
                NormalizedUsername = UsernameNormalizer.Normalize(username),
                PasswordHash = "unused-test-hash",
                Role = role,
                IsActive = true
            };

            context.StaffMembers.Add(staff);
            await context.SaveChangesAsync();

            staffId = staff.Id;
            securityStamp = staff.SecurityStamp;
        }

        var sessionService = new SessionService();
        sessionService.StartSession(new UserSession(
            staffId,
            username,
            role,
            securityStamp));

        var authorizationService = new AuthorizationService(
            sessionService,
            new StaffRepository(contextFactory));

        return new DatabaseBackupService(
            authorizationService,
            backupContextFactory ?? contextFactory);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; }

        private TemporaryDirectory(string path)
        {
            Path = path;
        }

        public static TemporaryDirectory Create()
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"GolddieBackupTests_{Guid.NewGuid():N}");

            Directory.CreateDirectory(path);

            return new TemporaryDirectory(path);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();

            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
