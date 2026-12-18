using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class DatabaseDeploymentConfigurationTests
{
    [Fact]
    public void DevelopmentManifestMapsToApprovedDevelopmentDatabase()
    {
        using var fixture = new ConfigurationFixture("{\"environment\":\"Development\"}");

        DatabaseDeploymentConfiguration configuration = fixture.Load();

        Assert.Equal(GoldiDatabaseEnvironment.Development, configuration.Environment);
        Assert.Equal(
            Path.Combine(fixture.LocalDataDirectory, "Goldi-Fresh", "clinic.db"),
            configuration.DatabasePath);
    }

    [Fact]
    public void ProductionManifestMapsToApprovedProductionDatabase()
    {
        using var fixture = new ConfigurationFixture("{\"environment\":\"Production\"}");

        DatabaseDeploymentConfiguration configuration = fixture.Load();

        Assert.Equal(GoldiDatabaseEnvironment.Production, configuration.Environment);
        Assert.Equal(
            Path.Combine(fixture.CommonDataDirectory, "Goldi", "clinic.db"),
            configuration.DatabasePath);
    }

    [Fact]
    public void MissingManifestFailsWithActionableError()
    {
        using var fixture = new ConfigurationFixture(manifestContents: null);

        DatabaseDeploymentConfigurationException exception = Assert.Throws<
            DatabaseDeploymentConfigurationException>(() => fixture.Load());

        Assert.Contains("deployment.json is missing", exception.Message);
        Assert.Contains("Development", exception.Message);
        Assert.Contains("Production", exception.Message);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"environment\":\"\"}")]
    [InlineData("{\"environment\":\"Staging\"}")]
    [InlineData("{\"environment\":\"Production\",\"databasePath\":\"C:\\\\other.db\"}")]
    public void InvalidManifestFailsClosed(string manifest)
    {
        using var fixture = new ConfigurationFixture(manifest);

        Assert.Throws<DatabaseDeploymentConfigurationException>(
            () => fixture.Load());
    }

    [Fact]
    public void DuplicateEnvironmentPropertiesAreRejected()
    {
        using var fixture = new ConfigurationFixture(
            "{\"environment\":\"Development\",\"environment\":\"Production\"}");

        Assert.Throws<DatabaseDeploymentConfigurationException>(
            () => fixture.Load());
    }

    [Fact]
    public void LockedManifestFailsWithActionableError()
    {
        using var fixture = new ConfigurationFixture("{\"environment\":\"Development\"}");
        string manifestPath = Path.Combine(
            fixture.ExecutableDirectory,
            DatabaseDeploymentConfiguration.ManifestFileName);

        using var lockFile = new FileStream(
            manifestPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        DatabaseDeploymentConfigurationException exception = Assert.Throws<
            DatabaseDeploymentConfigurationException>(() => fixture.Load());

        Assert.Contains("cannot read deployment.json", exception.Message);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void ResolvingConfigurationDoesNotCreateDatabaseDirectories(
        string environment)
    {
        using var fixture = new ConfigurationFixture(
            $"{{\"environment\":\"{environment}\"}}");

        DatabaseDeploymentConfiguration configuration = fixture.Load();

        Assert.False(Directory.Exists(configuration.DatabaseDirectory));
        Assert.False(File.Exists(configuration.DatabasePath));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task ContextFactoryAndMaintenanceUseSelectedDatabaseDirectory(
        string environment)
    {
        using var fixture = new ConfigurationFixture(
            $"{{\"environment\":\"{environment}\"}}");
        DatabaseDeploymentConfiguration configuration = fixture.Load();
        DatabaseMaintenanceCoordinator coordinator =
            DatabaseMaintenanceCoordinator.CreateForDatabasePath(
                configuration.DatabasePath);
        var factory = new ClinicDbContextFactory(configuration, coordinator);

        await using ClinicDbContext context =
            await factory.CreateDbContextAsync();
        var connection = Assert.IsType<SqliteConnection>(
            context.Database.GetDbConnection());

        Assert.Equal(configuration.DatabasePath, connection.DataSource);
        Assert.Equal(configuration.DatabaseDirectory, coordinator.CoordinationDirectory);
        Assert.False(File.Exists(configuration.DatabasePath));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task InjectedDefaultContextAndFactoryUseSelectedPathAndCoordinator(
        string environment)
    {
        using var fixture = new ConfigurationFixture(
            $"{{\"environment\":\"{environment}\"}}");
        DatabaseDeploymentConfiguration configuration = fixture.Load();

        DatabaseMaintenanceCoordinator contextCoordinator =
            DatabaseMaintenanceCoordinator.CreateForDatabasePath(
                configuration.DatabasePath);
        await using (var context = new ClinicDbContext(
                         configuration,
                         contextCoordinator))
        {
            SqliteConnection connection = Assert.IsType<SqliteConnection>(
                context.Database.GetDbConnection());
            Assert.Equal(configuration.DatabasePath, connection.DataSource);
            Assert.Equal(
                configuration.DatabaseDirectory,
                contextCoordinator.CoordinationDirectory);
        }

        DatabaseMaintenanceCoordinator factoryCoordinator =
            DatabaseMaintenanceCoordinator.CreateForDatabasePath(
                configuration.DatabasePath);
        var factory = new ClinicDbContextFactory(
            configuration,
            factoryCoordinator);
        await using ClinicDbContext factoryContext =
            await factory.CreateDbContextAsync();
        SqliteConnection factoryConnection = Assert.IsType<SqliteConnection>(
            factoryContext.Database.GetDbConnection());

        Assert.Equal(configuration.DatabasePath, factoryConnection.DataSource);
        Assert.Equal(
            configuration.DatabaseDirectory,
            factoryCoordinator.CoordinationDirectory);
    }

    [Fact]
    public void SharedCoordinatorFactoryIsLazyAndUsesResolvedProductionConfiguration()
    {
        using var fixture = new ConfigurationFixture(
            "{\"environment\":\"Production\"}");
        DatabaseDeploymentConfiguration configuration = fixture.Load();
        int configurationReads = 0;

        Lazy<DatabaseMaintenanceCoordinator> lazyCoordinator =
            DatabaseMaintenanceCoordinator.CreateSharedCoordinator(() =>
            {
                configurationReads++;
                return configuration;
            });

        Assert.False(lazyCoordinator.IsValueCreated);
        Assert.Equal(0, configurationReads);

        DatabaseMaintenanceCoordinator coordinator = lazyCoordinator.Value;

        Assert.Equal(1, configurationReads);
        Assert.Equal(
            configuration.DatabaseDirectory,
            coordinator.CoordinationDirectory);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void RestoreTargetResolutionUsesSelectedConfiguration(string environment)
    {
        using var fixture = new ConfigurationFixture(
            $"{{\"environment\":\"{environment}\"}}");
        DatabaseDeploymentConfiguration configuration = fixture.Load();

        Assert.Equal(
            configuration.DatabasePath,
            SystemSettingsViewModel.GetRestoreTargetDatabasePath(configuration));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-json")]
    [InlineData("{\"environment\":\"Staging\"}")]
    public void StartupConfigurationFailureDoesNotCreateAnyDatabaseDirectory(
        string? manifestContents)
    {
        using var fixture = new ConfigurationFixture(manifestContents);

        Assert.Throws<DatabaseDeploymentConfigurationException>(
            () => fixture.Load());

        Assert.False(Directory.Exists(Path.Combine(
            fixture.LocalDataDirectory, "Goldi-Fresh")));
        Assert.False(Directory.Exists(Path.Combine(
            fixture.CommonDataDirectory, "Goldi")));
    }

    [Fact]
    public async Task ReopeningSelectedDisposableDatabasePreservesExistingData()
    {
        using var fixture = new ConfigurationFixture("{\"environment\":\"Production\"}");
        DatabaseDeploymentConfiguration configuration = fixture.Load();
        DatabaseMaintenanceCoordinator coordinator =
            DatabaseMaintenanceCoordinator.CreateForDatabasePath(
                configuration.DatabasePath);
        var factory = new ClinicDbContextFactory(configuration, coordinator);

        await using (ClinicDbContext firstContext =
                     await factory.CreateDbContextAsync())
        {
            await firstContext.Database.MigrateAsync();
            firstContext.SystemSettings.Add(new MaternityManagementSystem.Models.SystemSetting
            {
                Key = "Test.PreservationMarker",
                Value = "retained"
            });
            await firstContext.SaveChangesAsync();
        }

        await using (ClinicDbContext reopenedContext =
                     await factory.CreateDbContextAsync())
        {
            await reopenedContext.Database.MigrateAsync();
            Assert.Equal(
                "retained",
                await reopenedContext.SystemSettings
                    .Where(setting => setting.Key == "Test.PreservationMarker")
                    .Select(setting => setting.Value)
                    .SingleAsync());
        }
    }

    [Fact]
    public async Task TestDatabaseFactoryUsesTemporaryPathWithoutDeploymentManifest()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using ClinicDbContext context =
            await database.Factory.CreateDbContextAsync();
        var connection = Assert.IsType<SqliteConnection>(
            context.Database.GetDbConnection());

        Assert.Equal(
            Path.GetFullPath(Path.GetTempPath()).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar),
            Path.GetFullPath(Path.GetDirectoryName(connection.DataSource)!).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
    }

    private sealed class ConfigurationFixture : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            $"GoldiDeploymentConfig_{Guid.NewGuid():N}");

        public string ExecutableDirectory => Path.Combine(_root, "app");
        public string RootDirectory => _root;
        public string LocalDataDirectory => Path.Combine(_root, "local");
        public string CommonDataDirectory => Path.Combine(_root, "common");

        public ConfigurationFixture(string? manifestContents)
        {
            Directory.CreateDirectory(ExecutableDirectory);
            if (manifestContents is not null)
            {
                File.WriteAllText(
                    Path.Combine(
                        ExecutableDirectory,
                        DatabaseDeploymentConfiguration.ManifestFileName),
                    manifestContents);
            }
        }

        public DatabaseDeploymentConfiguration Load() =>
            DatabaseDeploymentConfiguration.LoadFromDirectory(
                ExecutableDirectory,
                LocalDataDirectory,
                CommonDataDirectory);

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }
}
