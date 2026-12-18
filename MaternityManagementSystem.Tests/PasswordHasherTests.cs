using System.Security.Cryptography;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class PasswordHasherTests
{
    private const string Password = "synthetic-password-for-hasher-tests";

    [Fact]
    public void HashPassword_UsesApprovedFormatAndSizes()
    {
        string hash = PasswordHasher.HashPassword(Password);
        string[] parts = hash.Split('$');

        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.Equal("600000", parts[1]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        Assert.True(PasswordHasher.VerifyPassword(Password, hash));
    }

    [Fact]
    public void VerifyPassword_RejectsIncorrectPassword()
    {
        string hash = PasswordHasher.HashPassword(Password);

        Assert.False(PasswordHasher.VerifyPassword("incorrect-password", hash));
    }

    [Fact]
    public void HashPassword_UsesDifferentRandomSalts()
    {
        string first = PasswordHasher.HashPassword(Password);
        string second = PasswordHasher.HashPassword(Password);

        Assert.NotEqual(first, second);
        Assert.True(PasswordHasher.VerifyPassword(Password, first));
        Assert.True(PasswordHasher.VerifyPassword(Password, second));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha1$600000$YWJj$YWJj")]
    [InlineData("pbkdf2-sha256$600000$%%%$YWJj")]
    [InlineData("pbkdf2-sha256$600000$YWJj$YWJj")]
    public void VerifyPassword_RejectsMalformedOrUnsupportedHashes(string hash)
    {
        Assert.False(PasswordHasher.VerifyPassword(Password, hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
    }

    [Theory]
    [InlineData(99_999)]
    [InlineData(2_000_001)]
    public void VerifyPassword_RejectsIterationsOutsideSupportedRange(int iterations)
    {
        string hash = CreateHash(Password, iterations);

        Assert.False(PasswordHasher.VerifyPassword(Password, hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
    }

    [Fact]
    public void VerifyPassword_AcceptsMinimumSupportedIterations()
    {
        string hash = CreateHash(Password, 100_000);

        Assert.True(PasswordHasher.VerifyPassword(Password, hash));
        Assert.True(PasswordHasher.NeedsRehash(hash));
    }

    [Fact]
    public void VerifyPassword_AcceptsMaximumSupportedIterationsWithoutDowngrade()
    {
        string hash = CreateHash(Password, 2_000_000);

        Assert.True(PasswordHasher.VerifyPassword(Password, hash));
        Assert.False(PasswordHasher.NeedsRehash(hash));
    }

    [Fact]
    public void NeedsRehash_OnlySelectsSupportedHashesBelowCurrentIterations()
    {
        Assert.True(PasswordHasher.NeedsRehash(CreateHash(Password, 599_999)));
        Assert.False(PasswordHasher.NeedsRehash(CreateHash(Password, 600_000)));
        Assert.False(PasswordHasher.NeedsRehash(CreateHash(Password, 700_000)));
    }

    private static string CreateHash(string password, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] derived = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);

        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }
}
