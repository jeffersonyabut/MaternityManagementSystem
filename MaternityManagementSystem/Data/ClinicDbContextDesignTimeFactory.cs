using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MaternityManagementSystem.Data;

/// <summary>
/// Provides EF tooling with the model without consulting deployment
/// configuration or acquiring a lock for a clinic database.
/// </summary>
public sealed class ClinicDbContextDesignTimeFactory
    : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        return new ClinicDbContext(options);
    }
}
