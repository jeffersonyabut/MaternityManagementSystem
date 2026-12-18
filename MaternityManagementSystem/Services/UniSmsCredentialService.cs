using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MaternityManagementSystem.Services;

internal interface IUniSmsCredentialProtector
{
    byte[] Protect(byte[] plaintextBytes);
    byte[] Unprotect(byte[] protectedBytes);
}

internal sealed class DpapiUniSmsCredentialProtector : IUniSmsCredentialProtector
{
    private static readonly byte[] Entropy =
        Encoding.UTF8.GetBytes("Golddie.UniSMS.ApiKey.v1");

    public byte[] Protect(byte[] plaintextBytes) => ProtectedData.Protect(
        plaintextBytes,
        Entropy,
        DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] protectedBytes) => ProtectedData.Unprotect(
        protectedBytes,
        Entropy,
        DataProtectionScope.CurrentUser);
}

public interface IUniSmsCredentialProvider
{
    Task<string?> GetApiKeyAsync(CancellationToken cancellationToken = default);
    Task<string?> GetApiKeyForWorkerAsync(CancellationToken cancellationToken = default);
}

public sealed class UniSmsCredentialService : IUniSmsCredentialProvider
{
    private readonly AuthorizationService _authorizationService;
    private readonly string _credentialFilePath;
    private readonly IUniSmsCredentialProtector _credentialProtector;

    public UniSmsCredentialService(
        AuthorizationService authorizationService)
        : this(authorizationService, GetDefaultCredentialFilePath())
    {
    }

    public UniSmsCredentialService(
        AuthorizationService authorizationService,
        string credentialFilePath)
        : this(
            authorizationService,
            credentialFilePath,
            new DpapiUniSmsCredentialProtector())
    {
    }

    internal UniSmsCredentialService(
        AuthorizationService authorizationService,
        string credentialFilePath,
        IUniSmsCredentialProtector credentialProtector)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialFilePath);
        ArgumentNullException.ThrowIfNull(credentialProtector);

        _authorizationService = authorizationService;
        _credentialFilePath = Path.GetFullPath(credentialFilePath);
        _credentialProtector = credentialProtector;
    }

    public async Task SaveApiKeyAsync(
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("An API key is required.", nameof(apiKey));
        }

        cancellationToken.ThrowIfCancellationRequested();

        byte[] plaintextBytes = Encoding.UTF8.GetBytes(apiKey);
        byte[]? protectedBytes = null;
        string? temporaryPath = null;

        try
        {
            protectedBytes = _credentialProtector.Protect(plaintextBytes);

            string? directory = Path.GetDirectoryName(_credentialFilePath);

            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new IOException();
            }

            Directory.CreateDirectory(directory);

            temporaryPath = _credentialFilePath + $".{Guid.NewGuid():N}.tmp";

            await File.WriteAllBytesAsync(
                temporaryPath,
                protectedBytes,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(_credentialFilePath))
            {
                File.Replace(temporaryPath, _credentialFilePath, null);
            }
            else
            {
                File.Move(temporaryPath, _credentialFilePath);
            }

            temporaryPath = null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new IOException(
                "The UniSMS API key could not be securely stored.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);

            if (protectedBytes is not null)
            {
                CryptographicOperations.ZeroMemory(protectedBytes);
            }

            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    public async Task<string?> GetApiKeyAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();

        return await ReadApiKeyAsync(cancellationToken);
    }

    /// <summary>
    /// Retrieves the credential for an application worker without requiring
    /// an interactive Golddie session. The worker must run under the same
    /// Windows user identity that saved the credential because DPAPI uses
    /// <see cref="DataProtectionScope.CurrentUser"/>.
    /// </summary>
    /// <remarks>
    /// Keep this method limited to trusted application worker code. It does
    /// not log or otherwise expose the credential beyond its return value.
    /// </remarks>
    public Task<string?> GetApiKeyForWorkerAsync(
        CancellationToken cancellationToken = default)
    {
        return ReadApiKeyAsync(cancellationToken);
    }

    private async Task<string?> ReadApiKeyAsync(
        CancellationToken cancellationToken)
    {
        byte[]? plaintextBytes = await ReadApiKeyBytesAsync(
            cancellationToken);

        if (plaintextBytes is null)
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(plaintextBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task<bool> IsConfiguredAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();

        byte[]? plaintextBytes = await ReadApiKeyBytesAsync(
            cancellationToken);

        if (plaintextBytes is null)
        {
            return false;
        }

        try
        {
            return plaintextBytes.Length > 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task RemoveApiKeyAsync(
        CancellationToken cancellationToken = default)
    {
        await _authorizationService.EnsureAdminAsync();
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            File.Delete(_credentialFilePath);
        }
        catch (Exception)
        {
            throw new IOException(
                "The UniSMS API key could not be removed from secure storage.");
        }
    }

    private async Task<byte[]?> ReadApiKeyBytesAsync(
        CancellationToken cancellationToken)
    {
        byte[]? protectedBytes = null;

        try
        {
            protectedBytes = await File.ReadAllBytesAsync(
                _credentialFilePath,
                cancellationToken);

            return _credentialProtector.Unprotect(protectedBytes);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new InvalidOperationException(
                "The UniSMS API key could not be read from secure storage.");
        }
        finally
        {
            if (protectedBytes is not null)
            {
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
    }

    private static string GetDefaultCredentialFilePath()
    {
        string appDataDirectory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "Golddie");

        return Path.Combine(appDataDirectory, "unisms-api-key.dat");
    }

    private static void TryDeleteTemporaryFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Do not expose file-system details from temporary cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Do not expose file-system details from temporary cleanup.
        }
    }
}
