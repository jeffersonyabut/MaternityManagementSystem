
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MaternityManagementSystem.Data;

public sealed class ClinicDbContextFactory
    : IDbContextFactory<ClinicDbContext>
{
    private readonly DbContextOptions<ClinicDbContext> _options;
    private readonly DatabaseMaintenanceCoordinator _coordinator;

    public ClinicDbContextFactory()
        : this(
            DatabaseDeploymentConfiguration.Current,
            DatabaseMaintenanceCoordinator.Shared)
    {
    }

    internal ClinicDbContextFactory(
        DatabaseDeploymentConfiguration configuration,
        DatabaseMaintenanceCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(coordinator);

        _options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = configuration.DatabasePath,
                Pooling = false
            }.ToString())
            .Options;
        _coordinator = coordinator;
    }

    public ClinicDbContext CreateDbContext()
    {
        return new ClinicDbContext(_options, _coordinator);
    }

    public Task<ClinicDbContext> CreateDbContextAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(CreateDbContext());
    }
}
