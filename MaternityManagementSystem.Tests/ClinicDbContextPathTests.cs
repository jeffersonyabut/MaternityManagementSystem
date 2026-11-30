using MaternityManagementSystem.Data;

namespace MaternityManagementSystem.Tests;

public sealed class ClinicDbContextPathTests
{
    [Fact]
    public void DefaultDatabasePathUsesFreshCloneLocation()
    {
        string expectedPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Goldi-Fresh",
            "clinic.db");

        Assert.Equal(expectedPath, ClinicDbContext.GetDefaultDatabasePath());
    }
}
