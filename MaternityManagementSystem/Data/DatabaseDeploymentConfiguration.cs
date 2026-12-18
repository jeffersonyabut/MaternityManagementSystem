using System.IO;
using System.Text.Json;

namespace MaternityManagementSystem.Data;

public enum GoldiDatabaseEnvironment
{
    Development,
    Production
}

/// <summary>
/// Immutable deployment mode and its approved database path. The executable's
/// deployment.json is the sole runtime selector; it cannot provide an arbitrary
/// database path.
/// </summary>
public sealed class DatabaseDeploymentConfiguration
{
    public const string ManifestFileName = "deployment.json";

    private static readonly Lazy<DatabaseDeploymentConfiguration> RuntimeConfiguration =
        new(LoadFromExecutableDirectory, LazyThreadSafetyMode.ExecutionAndPublication);

    public static DatabaseDeploymentConfiguration Current => RuntimeConfiguration.Value;

    public GoldiDatabaseEnvironment Environment { get; }
    public string DatabasePath { get; }
    public string DatabaseDirectory => Path.GetDirectoryName(DatabasePath)!;

    private DatabaseDeploymentConfiguration(
        GoldiDatabaseEnvironment environment,
        string databasePath)
    {
        Environment = environment;
        DatabasePath = Path.GetFullPath(databasePath);
    }

    public static DatabaseDeploymentConfiguration LoadFromExecutableDirectory() =>
        LoadFromDirectory(
            AppContext.BaseDirectory,
            System.Environment.GetFolderPath(
                System.Environment.SpecialFolder.LocalApplicationData),
            System.Environment.GetFolderPath(
                System.Environment.SpecialFolder.CommonApplicationData));

    internal static DatabaseDeploymentConfiguration LoadFromDirectory(
        string executableDirectory,
        string localApplicationDataDirectory,
        string commonApplicationDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationDataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(commonApplicationDataDirectory);

        string manifestPath = Path.Combine(
            Path.GetFullPath(executableDirectory),
            ManifestFileName);

        string json;
        try
        {
            json = File.ReadAllText(manifestPath);
        }
        catch (FileNotFoundException)
        {
            throw MissingManifest();
        }
        catch (DirectoryNotFoundException)
        {
            throw MissingManifest();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            System.Security.SecurityException)
        {
            throw new DatabaseDeploymentConfigurationException(
                "Goldi cannot read deployment.json beside the application. " +
                "Check that the file exists and that the Windows account can read it.");
        }

        string environmentValue;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw InvalidManifest();
            }

            JsonElement? environmentElement = null;
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "environment", StringComparison.Ordinal))
                {
                    throw InvalidManifest();
                }

                if (environmentElement.HasValue ||
                    property.Value.ValueKind != JsonValueKind.String)
                {
                    throw InvalidManifest();
                }

                environmentElement = property.Value;
            }

            if (!environmentElement.HasValue)
            {
                throw InvalidManifest();
            }

            environmentValue = environmentElement.Value.GetString() ?? string.Empty;
        }
        catch (JsonException)
        {
            throw InvalidManifest();
        }

        GoldiDatabaseEnvironment environment = environmentValue switch
        {
            "Development" => GoldiDatabaseEnvironment.Development,
            "Production" => GoldiDatabaseEnvironment.Production,
            _ => throw new DatabaseDeploymentConfigurationException(
                "deployment.json has an unsupported environment. Set " +
                "\"environment\" to exactly \"Development\" or \"Production\".")
        };

        string dataRoot = environment switch
        {
            GoldiDatabaseEnvironment.Development => Path.Combine(
                localApplicationDataDirectory,
                "Goldi-Fresh"),
            GoldiDatabaseEnvironment.Production => Path.Combine(
                commonApplicationDataDirectory,
                "Goldi"),
            _ => throw new DatabaseDeploymentConfigurationException(
                "Goldi could not resolve the configured database environment.")
        };

        return new DatabaseDeploymentConfiguration(
            environment,
            Path.Combine(dataRoot, "clinic.db"));
    }

    private static DatabaseDeploymentConfigurationException MissingManifest() =>
        new(
            "Goldi cannot start because deployment.json is missing beside the application. " +
            "Create it with { \"environment\": \"Development\" } for development " +
            "or { \"environment\": \"Production\" } for an installed clinic deployment.");

    private static DatabaseDeploymentConfigurationException InvalidManifest() =>
        new(
            "Goldi cannot start because deployment.json is malformed. It must contain " +
            "only one string property: \"environment\", set to exactly " +
            "\"Development\" or \"Production\".");
}

public sealed class DatabaseDeploymentConfigurationException(string message)
    : InvalidOperationException(message);
