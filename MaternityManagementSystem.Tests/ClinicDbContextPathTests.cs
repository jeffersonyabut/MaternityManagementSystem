using MaternityManagementSystem.Data;

namespace MaternityManagementSystem.Tests;

public sealed class ClinicDbContextPathTests
{
    [Fact]
    public void DevelopmentModePreservesApprovedDatabasePath()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"GoldiDevelopmentPath_{Guid.NewGuid():N}");
        string executableDirectory = Path.Combine(root, "app");
        string localApplicationDataDirectory = Path.Combine(root, "local");
        string commonApplicationDataDirectory = Path.Combine(root, "common");
        Directory.CreateDirectory(executableDirectory);

        try
        {
            File.WriteAllText(
                Path.Combine(executableDirectory, "deployment.json"),
                "{\"environment\":\"Development\"}");

            DatabaseDeploymentConfiguration configuration =
                DatabaseDeploymentConfiguration.LoadFromDirectory(
                    executableDirectory,
                    localApplicationDataDirectory,
                    commonApplicationDataDirectory);

            Assert.Equal(
                Path.Combine(
                    localApplicationDataDirectory,
                    "Goldi-Fresh",
                    "clinic.db"),
                configuration.DatabasePath);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
