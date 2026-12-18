using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Migrations;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;
using Xunit.Abstractions;

namespace MaternityManagementSystem.Tests;

public sealed class IsolatedBackupRestorePreflightTests(ITestOutputHelper output)
{
    [Fact]
    public async Task SyntheticClinic_BackupValidateRestore_PreservesLogicalDataAndSafeTerminalState()
    {
        string workspace = Path.Combine(
            Path.GetTempPath(),
            $"GoldiIsolatedBackupRestorePreflight_{Guid.NewGuid():N}");
        string databaseDirectory = Path.Combine(workspace, "database");
        string backupDirectory = Path.Combine(workspace, "backups");
        string validationDirectory = Path.Combine(workspace, "sqlite-check");
        string coordinationDirectory = Path.Combine(workspace, "coordination");
        Directory.CreateDirectory(databaseDirectory);
        Directory.CreateDirectory(backupDirectory);
        Directory.CreateDirectory(validationDirectory);
        Directory.CreateDirectory(coordinationDirectory);

        bool verificationComplete = false;
        try
        {
            string targetPath = Path.Combine(databaseDirectory, "clinic-synthetic.db");
            var coordinator = new DatabaseMaintenanceCoordinator(coordinationDirectory);
            var factory = new IsolatedClinicContextFactory(targetPath, coordinator);
            await CreateSyntheticCurrentModelDatabaseAsync(factory);

            int actorId;
            string actorUsername;
            string actorSecurityStamp;
            await using (var context = await factory.CreateDbContextAsync())
            {
                Staff actor = await context.StaffMembers
                    .SingleAsync(staff => staff.Username == "synthetic-admin-active");
                actorId = actor.Id;
                actorUsername = actor.Username;
                actorSecurityStamp = actor.SecurityStamp;
            }

            var session = new SessionService();
            session.StartSession(new UserSession(
                actorId,
                actorUsername,
                StaffRoles.Admin,
                actorSecurityStamp));
            var authorization = new AuthorizationService(
                session,
                new StaffRepository(factory));
            var backupService = new DatabaseBackupService(authorization, factory);
            var validator = new DatabaseBackupValidationService(
                authorization,
                factory,
                coordinator);
            string executableDirectory = Path.Combine(workspace, "app");
            Directory.CreateDirectory(executableDirectory);
            await File.WriteAllTextAsync(Path.Combine(executableDirectory,
                DatabaseDeploymentConfiguration.ManifestFileName), "{\"environment\":\"Development\"}");
            DatabaseDeploymentConfiguration deploymentConfiguration =
                DatabaseDeploymentConfiguration.LoadFromDirectory(executableDirectory,
                    Path.Combine(workspace, "local"), Path.Combine(workspace, "common"));
            var restoreService = new DatabaseRestoreService(
                authorization,
                validator,
                factory,
                coordinator,
                null,
                deploymentConfiguration);

            string sourceInspectionPath = Path.Combine(validationDirectory, "source-before-check.db");
            CopyStandaloneDatabase(targetPath, sourceInspectionPath);
            LogicalSnapshot sourceBeforeBackup = await CaptureLogicalSnapshotAsync(sourceInspectionPath);
            SchemaSnapshot sourceSchema = await CaptureSchemaSnapshotAsync(sourceInspectionPath);
            string[] migrationIds = await ReadMigrationHistoryAsync(sourceInspectionPath);

            string backupPath = await backupService.CreateBackupAsync(backupDirectory);
            string manifestPath = DatabaseBackupService.GetManifestPath(backupPath);
            string pendingPath = DatabaseBackupService.GetPendingFinalizationPath(backupPath);
            Assert.True(File.Exists(backupPath));
            Assert.True(File.Exists(manifestPath));
            Assert.False(File.Exists(pendingPath));
            AssertNoSqliteSidecarsBeside(backupPath);
            Assert.Equal(2, Directory.GetFiles(backupDirectory).Length);

            string backupHash = await HashFileAsync(backupPath);
            string manifestHash = await HashFileAsync(manifestPath);
            DatabaseBackupManifest manifest = Assert.IsType<DatabaseBackupManifest>(
                JsonSerializer.Deserialize<DatabaseBackupManifest>(
                    await File.ReadAllTextAsync(manifestPath),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            Assert.Equal(Path.GetFileName(backupPath), manifest.BackupFileName);
            Assert.Equal("Goldi", manifest.Product);
            Assert.Equal("SQLite", manifest.DatabaseProvider);
            Assert.Equal(migrationIds, manifest.AppliedMigrations.Select(item => item.MigrationId));

            DatabaseBackupValidationResult validation = await validator.ValidateAsync(backupPath);
            Assert.True(validation.IsEligible, validation.Message);
            Assert.False(File.Exists(pendingPath));
            AssertNoSqliteSidecarsBeside(backupPath);
            Assert.Equal(backupHash, await HashFileAsync(backupPath));
            Assert.Equal(manifestHash, await HashFileAsync(manifestPath));

            string independentCheckPath = Path.Combine(validationDirectory, "backup-check.db");
            CopyStandaloneDatabase(backupPath, independentCheckPath);
            SqliteCheckResult backupCheck = await CheckSqliteAsync(independentCheckPath);
            Assert.Equal("ok", backupCheck.Integrity);
            Assert.Equal(0, backupCheck.ForeignKeyViolationCount);

            LogicalSnapshot backupSnapshot = await CaptureLogicalSnapshotAsync(independentCheckPath);
            SchemaSnapshot backupSchema = await CaptureSchemaSnapshotAsync(independentCheckPath);
            AssertSnapshotsEqual(sourceBeforeBackup, backupSnapshot);
            Assert.Equal(sourceSchema, backupSchema);
            AssertNoSqliteSidecarsBeside(backupPath);
            Assert.Equal(backupHash, await HashFileAsync(backupPath));
            Assert.Equal(manifestHash, await HashFileAsync(manifestPath));

            // Restore rejects sidecar-dependent packages; assert the same finalized package
            // remains standalone after both validator and independent comparisons.
            AssertNoSqliteSidecarsBeside(backupPath);
            DatabaseRestoreResult restored = await restoreService.RestoreAtExplicitPathAsync(
                targetPath,
                backupPath,
                new DatabaseRestoreOptions { AcknowledgeUnverifiedBackup = true });
            Assert.True(
                restored.Outcome == DatabaseRestoreOutcome.Completed,
                $"Restore outcome was {restored.Outcome}: {restored.Message}");
            Assert.Equal(DatabaseRestoreState.Completed, restored.State);
            Assert.NotNull(restored.RecoveryJournalPath);
            Assert.NotNull(restored.SafetyBackupPath);
            Assert.True(File.Exists(restored.RecoveryJournalPath));
            Assert.True(File.Exists(restored.SafetyBackupPath));
            Assert.True(File.Exists(DatabaseBackupService.GetManifestPath(restored.SafetyBackupPath!)));

            DatabaseRestoreJournal journal = Assert.IsType<DatabaseRestoreJournal>(
                JsonSerializer.Deserialize<DatabaseRestoreJournal>(
                    await File.ReadAllTextAsync(restored.RecoveryJournalPath!),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            Assert.Equal(DatabaseRestoreState.Completed, journal.State);
            Assert.True(journal.AuditEventsWritten);
            Assert.NotNull(journal.VerifiedDatabaseSha256);
            Assert.True(File.Exists(journal.ReplacedOriginalPath));
            Assert.True(File.Exists(journal.RollbackCandidatePath));

            string restoredInspectionPath = Path.Combine(validationDirectory, "restored-check.db");
            CopyStandaloneDatabase(targetPath, restoredInspectionPath);
            var restoredContextOptions = new DbContextOptionsBuilder<ClinicDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = restoredInspectionPath,
                    Pooling = false
                }.ToString())
                .Options;
            await using (var restoredContext = new ClinicDbContext(restoredContextOptions))
            {
                Assert.True(await restoredContext.Database.CanConnectAsync());
                Assert.Equal(migrationIds, await restoredContext.Database.GetAppliedMigrationsAsync());
                Assert.Empty(await restoredContext.Database.GetPendingMigrationsAsync());
            }

            LogicalSnapshot restoredSnapshot = await CaptureLogicalSnapshotAsync(restoredInspectionPath);
            SchemaSnapshot restoredSchema = await CaptureSchemaSnapshotAsync(restoredInspectionPath);
            AssertSnapshotsEqual(sourceBeforeBackup, restoredSnapshot);
            Assert.Equal(sourceSchema, restoredSchema);
            Assert.Equal(migrationIds, await ReadMigrationHistoryAsync(restoredInspectionPath));

            SqliteCheckResult restoredCheck = await CheckSqliteAsync(restoredInspectionPath);
            Assert.Equal("ok", restoredCheck.Integrity);
            Assert.Equal(0, restoredCheck.ForeignKeyViolationCount);
            Assert.Equal(backupHash, await HashFileAsync(backupPath));
            Assert.Equal(manifestHash, await HashFileAsync(manifestPath));
            Assert.False(File.Exists(pendingPath));
            AssertNoSqliteSidecarsBeside(backupPath);

            SqliteConnection.ClearAllPools();
            Assert.Null(DatabaseBackupValidationService.FindSqliteSidecar(targetPath));
            Assert.False(File.Exists(Path.Combine(
                coordinationDirectory,
                "clinic.db.maintenance.pending")));
            DatabaseMaintenanceDiagnostics diagnostics = coordinator.GetDiagnostics();
            Assert.False(diagnostics.MaintenanceRequested);
            Assert.False(diagnostics.MaintenanceAcquired);
            Assert.False(diagnostics.RecoveryRequired);
            Assert.Empty(diagnostics.OutstandingOperations);

            string comparisonSummary = string.Join(
                Environment.NewLine,
                sourceBeforeBackup.Tables.Select(pair =>
                    $"  {pair.Key}: rows={pair.Value.RowCount}, logical-sha256={pair.Value.LogicalSha256}"));
            output.WriteLine($"Temporary workspace: {workspace}");
            output.WriteLine($"Synthetic schema source: ClinicDbContext.EnsureCreatedAsync; migrations applied: none.");
            output.WriteLine($"Synthetic migration-history entries: {migrationIds.Length}.");
            output.WriteLine($"Backup: {backupPath}");
            output.WriteLine($"Backup SHA-256: {backupHash}");
            output.WriteLine($"Manifest SHA-256: {manifestHash}");
            output.WriteLine($"Goldi validator: {validation.Status}; {validation.Message}");
            output.WriteLine($"Backup SQLite integrity: {backupCheck.Integrity}; FK violations: {backupCheck.ForeignKeyViolationCount}.");
            output.WriteLine($"Restore state/outcome: {restored.State}/{restored.Outcome}; journal: {restored.RecoveryJournalPath}");
            output.WriteLine($"Restored SQLite integrity: {restoredCheck.Integrity}; FK violations: {restoredCheck.ForeignKeyViolationCount}.");
            output.WriteLine($"Schema tables: {sourceSchema.TableCount}; indexes: {sourceSchema.IndexCount}; FK definitions: {sourceSchema.ForeignKeyCount}; schema SHA-256: {sourceSchema.SchemaSha256}");
            output.WriteLine("Logical data comparison (StaffMembers excludes PasswordHash; AuditLogs excludes restore-generated audit events):");
            output.WriteLine(comparisonSummary);
            output.WriteLine("Sidecars/pending markers: absent after validation and restore; original backup and manifest hashes unchanged.");
            output.WriteLine("EF Core context open: verified by restore service; migration application was not invoked.");
            verificationComplete = true;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (verificationComplete && Directory.Exists(workspace))
            {
                Directory.Delete(workspace, recursive: true);
            }
            else if (Directory.Exists(workspace))
            {
                output.WriteLine($"Verification did not complete; retained temporary evidence at: {workspace}");
            }
        }
    }

    private static async Task CreateSyntheticCurrentModelDatabaseAsync(
        IsolatedClinicContextFactory factory)
    {
        await using (var context = await factory.CreateDbContextAsync())
        {
            await context.Database.EnsureCreatedAsync();
            context.ApplicationSetupStates.Add(new ApplicationSetupState
            {
                Id = 1,
                State = ApplicationSetupStatuses.LegacyEnrollmentPending,
                UpdatedAtUtc = DateTime.UtcNow
            });
            context.StaffMembers.AddRange(
                new Staff
                {
                    Username = "synthetic-admin-active",
                    NormalizedUsername = "SYNTHETIC-ADMIN-ACTIVE",
                    PasswordHash = "synthetic-placeholder-hash-not-a-credential",
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    Role = StaffRoles.Admin,
                    IsActive = true
                },
                new Staff
                {
                    Username = "synthetic-admin-inactive",
                    NormalizedUsername = "SYNTHETIC-ADMIN-INACTIVE",
                    PasswordHash = "another-synthetic-placeholder-not-a-credential",
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    Role = StaffRoles.Admin,
                    IsActive = false
                });
            await context.SaveChangesAsync();

            Staff actor = await context.StaffMembers
                .SingleAsync(staff => staff.Username == "synthetic-admin-active");
            var patient = new Patient
            {
                PatientNumber = "SYNTHETIC-PATIENT-001",
                FirstName = "Synthetic",
                LastName = "Patient",
                CreatedAtUtc = DateTime.UtcNow
            };
            var pregnancy = new Pregnancy
            {
                Patient = patient,
                Status = "Current",
                LastMenstrualPeriod = new DateOnly(2026, 1, 10),
                EstimatedDueDate = new DateOnly(2026, 10, 17),
                Notes = "Synthetic preflight record"
            };
            var visit = new PrenatalVisit
            {
                Pregnancy = pregnancy,
                VisitDate = new DateOnly(2026, 4, 10),
                Notes = "Synthetic preflight visit"
            };
            context.Patients.Add(patient);
            context.Pregnancies.Add(pregnancy);
            context.PrenatalVisits.Add(visit);
            context.Appointments.Add(new Appointment
            {
                Patient = patient,
                Pregnancy = pregnancy,
                AppointmentDate = new DateOnly(2026, 4, 20),
                StartTime = new TimeOnly(9, 30),
                EndTime = new TimeOnly(10, 0),
                Purpose = "Synthetic follow-up",
                Status = "Scheduled"
            });
            context.VitalSigns.Add(new VitalSign
            {
                PrenatalVisit = visit,
                SystolicBloodPressure = 118,
                DiastolicBloodPressure = 76,
                HeartRate = 78,
                RespiratoryRate = 16,
                TemperatureCelsius = 36.8m,
                OxygenSaturation = 98m,
                WeightKg = 62.4m,
                FetalHeartRate = 144,
                RecordedAtUtc = DateTime.UtcNow,
                Notes = "Synthetic preflight vital signs"
            });
            context.LaboratoryResults.Add(new LaboratoryResult
            {
                Patient = patient,
                PrenatalVisit = visit,
                TestName = "Synthetic screening test",
                Status = LaboratoryResultStatus.Resulted,
                RequestedDate = new DateOnly(2026, 4, 1),
                TestDate = new DateOnly(2026, 4, 5),
                Result = "Synthetic result",
                Unit = "units",
                ReferenceRange = "Synthetic range",
                Notes = "Synthetic preflight laboratory result"
            });
            context.SystemSettings.AddRange(
                new SystemSetting
                {
                    Key = "Clinic.Name",
                    Value = "Synthetic Goldi Clinic",
                    UpdatedAtUtc = DateTime.UtcNow,
                    UpdatedByStaffId = actor.Id
                },
                new SystemSetting
                {
                    Key = "Clinic.TimeZone",
                    Value = "Asia/Singapore",
                    UpdatedAtUtc = DateTime.UtcNow,
                    UpdatedByStaffId = actor.Id
                });
            context.AuditLogs.Add(new AuditLog
            {
                StaffId = actor.Id,
                Username = actor.Username,
                Action = "SyntheticImport",
                EntityType = "SyntheticClinicFixture",
                Details = "Synthetic audit fixture",
                OccurredAtUtc = DateTime.UtcNow
            });
            context.RecordVersions.Add(new RecordVersion
            {
                EntityType = nameof(Patient),
                EntityId = 1,
                PreviousValuesJson = "{\"LastName\":\"Earlier Synthetic\"}",
                NewValuesJson = "{\"LastName\":\"Patient\"}",
                StaffId = actor.Id,
                Username = actor.Username,
                ChangedAtUtc = DateTime.UtcNow
            });
            await context.SaveChangesAsync();
        }

        string[] installedMigrations;
        var modelOptions = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite("Data Source=:memory:;Pooling=False")
            .Options;
        await using (var modelContext = new ClinicDbContext(modelOptions))
        {
            installedMigrations = modelContext.Database.GetMigrations().ToArray();
        }

        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                     {
                         DataSource = factory.DatabasePath,
                         Pooling = false
                     }.ToString()))
        {
            await connection.OpenAsync();
            await using (var createHistory = connection.CreateCommand())
            {
                createHistory.CommandText =
                    "CREATE TABLE \"__EFMigrationsHistory\" (" +
                    "\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, " +
                    "\"ProductVersion\" TEXT NOT NULL);";
                await createHistory.ExecuteNonQueryAsync();
            }

            foreach (string migrationId in installedMigrations)
            {
                await using var insert = connection.CreateCommand();
                insert.CommandText =
                    "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") " +
                    "VALUES ($migrationId, $productVersion);";
                insert.Parameters.AddWithValue("$migrationId", migrationId);
                insert.Parameters.AddWithValue("$productVersion", "10.0.14");
                await insert.ExecuteNonQueryAsync();
            }
        }

        await using (var context = await factory.CreateDbContextAsync())
        {
            await StaffDatabaseSafeguards.EnsureAsync(context);
        }
    }

    private static async Task<string[]> ReadMigrationHistoryAsync(string databasePath)
    {
        await using var connection = OpenReadOnly(databasePath);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\";";
        var migrationIds = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            migrationIds.Add(reader.GetString(0));
        }

        return migrationIds.ToArray();
    }

    private static async Task<SqliteCheckResult> CheckSqliteAsync(string databasePath)
    {
        await using var connection = OpenReadOnly(databasePath);
        await connection.OpenAsync();
        var integrityResults = new List<string>();
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            await using var reader = await integrity.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                integrityResults.Add(reader.GetString(0));
            }
        }

        int foreignKeyViolations = 0;
        await using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_key_check;";
            await using var reader = await foreignKeys.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                foreignKeyViolations++;
            }
        }

        return new SqliteCheckResult(
            integrityResults.Count == 1 ? integrityResults[0] : string.Join(";", integrityResults),
            foreignKeyViolations);
    }

    private static async Task<LogicalSnapshot> CaptureLogicalSnapshotAsync(string databasePath)
    {
        await using var connection = OpenReadOnly(databasePath);
        await connection.OpenAsync();
        string[] tables = await ReadApplicationTablesAsync(connection);
        var tableDigests = new SortedDictionary<string, TableDigest>(StringComparer.Ordinal);
        foreach (string table in tables)
        {
            List<ColumnInfo> columns = await ReadColumnsAsync(connection, table);
            string[] selectedColumns = columns
                .Where(column => !(table == "StaffMembers" && column.Name == "PasswordHash"))
                .Select(column => column.Name)
                .ToArray();
            string orderBy = string.Join(", ", columns
                .Where(column => column.PrimaryKeyOrder > 0)
                .OrderBy(column => column.PrimaryKeyOrder)
                .Select(column => QuoteIdentifier(column.Name)));
            if (string.IsNullOrWhiteSpace(orderBy))
            {
                orderBy = string.Join(", ", selectedColumns.Select(QuoteIdentifier));
            }

            string auditFilter = table == "AuditLogs"
                ? " WHERE \"Action\" NOT LIKE 'DatabaseRestore:%'"
                : string.Empty;
            await using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT {string.Join(", ", selectedColumns.Select(QuoteIdentifier))} " +
                $"FROM {QuoteIdentifier(table)}{auditFilter} ORDER BY {orderBy};";
            var rows = new List<string?[]>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    var row = new string?[reader.FieldCount];
                    for (int index = 0; index < reader.FieldCount; index++)
                    {
                        row[index] = CanonicalValue(reader.GetValue(index));
                    }

                    rows.Add(row);
                }
            }

            byte[] canonical = JsonSerializer.SerializeToUtf8Bytes(rows);
            tableDigests.Add(table, new TableDigest(
                rows.Count,
                Convert.ToHexString(SHA256.HashData(canonical))));
        }

        return new LogicalSnapshot(tableDigests);
    }

    private static async Task<SchemaSnapshot> CaptureSchemaSnapshotAsync(string databasePath)
    {
        await using var connection = OpenReadOnly(databasePath);
        await connection.OpenAsync();
        var schemaRows = new List<string?[]>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT type, name, tbl_name, COALESCE(sql, '') " +
                "FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' " +
                "ORDER BY type, name;";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                schemaRows.Add([
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3)]);
            }
        }

        string[] tables = await ReadApplicationTablesAsync(connection);
        var foreignKeys = new List<string>();
        foreach (string table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA foreign_key_list({QuoteIdentifier(table)});";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                foreignKeys.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount)
                    .Select(index => CanonicalValue(reader.GetValue(index)))));
            }
        }

        int tableCount = schemaRows.Count(row => row[0] == "table");
        int indexCount = schemaRows.Count(row => row[0] == "index");
        return new SchemaSnapshot(
            tableCount,
            indexCount,
            foreignKeys.Count,
            HashCanonical(schemaRows),
            HashCanonical(foreignKeys.Order(StringComparer.Ordinal).Select(row => new string?[] { row })));
    }

    private static async Task<string[]> ReadApplicationTablesAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master " +
            "WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        return tables.ToArray();
    }

    private static async Task<List<ColumnInfo>> ReadColumnsAsync(
        SqliteConnection connection,
        string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(table)});";
        var columns = new List<ColumnInfo>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(new ColumnInfo(
                reader.GetString(1),
                reader.GetInt32(5)));
        }

        return columns;
    }

    private static void AssertSnapshotsEqual(
        LogicalSnapshot expected,
        LogicalSnapshot actual)
    {
        Assert.Equal(expected.Tables.Keys, actual.Tables.Keys);
        foreach (string table in expected.Tables.Keys)
        {
            Assert.Equal(expected.Tables[table], actual.Tables[table]);
        }
    }

    private static string HashCanonical(IEnumerable<string?[]> rows) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));

    private static string CanonicalValue(object value) => value switch
    {
        DBNull => "null:",
        byte[] bytes => "blob:" + Convert.ToHexString(bytes),
        long integer => "integer:" + integer.ToString(CultureInfo.InvariantCulture),
        int integer => "integer:" + integer.ToString(CultureInfo.InvariantCulture),
        double real => "real:" + real.ToString("R", CultureInfo.InvariantCulture),
        string text => "text:" + text,
        _ => value.GetType().FullName + ":" + Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    private static string QuoteIdentifier(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static SqliteConnection OpenReadOnly(string databasePath) =>
        new(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());

    private static async Task<string> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private static void CopyStandaloneDatabase(string sourcePath, string destinationPath)
    {
        Assert.Null(DatabaseBackupValidationService.FindSqliteSidecar(sourcePath));
        File.Copy(sourcePath, destinationPath, overwrite: false);
    }

    private static void AssertNoSqliteSidecarsBeside(string databasePath)
    {
        foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
        {
            Assert.False(
                File.Exists(databasePath + suffix),
                $"Unexpected SQLite sidecar beside finalized backup: {databasePath + suffix}");
        }
    }

    private sealed record ColumnInfo(string Name, int PrimaryKeyOrder);

    private sealed record TableDigest(int RowCount, string LogicalSha256);

    private sealed record LogicalSnapshot(SortedDictionary<string, TableDigest> Tables);

    private sealed record SchemaSnapshot(
        int TableCount,
        int IndexCount,
        int ForeignKeyCount,
        string SchemaSha256,
        string ForeignKeySha256);

    private sealed record SqliteCheckResult(string Integrity, int ForeignKeyViolationCount);

    private sealed class IsolatedClinicContextFactory : IDbContextFactory<ClinicDbContext>
    {
        private readonly DbContextOptions<ClinicDbContext> _options;
        private readonly DatabaseMaintenanceCoordinator _coordinator;

        public string DatabasePath { get; }

        public IsolatedClinicContextFactory(
            string databasePath,
            DatabaseMaintenanceCoordinator coordinator)
        {
            DatabasePath = databasePath;
            _coordinator = coordinator;
            _options = new DbContextOptionsBuilder<ClinicDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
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
