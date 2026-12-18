using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class LoginViewModelTests
{
    [Fact]
    public async Task SignInCommand_ReportsMissingUsernameAndPassword()
    {
        var session = new SessionService();
        var viewModel = CreateViewModel(new StaffRepository(), session);

        await viewModel.SignInCommand.ExecuteAsync("password");

        Assert.Equal("Please enter your username.", viewModel.Message);
        Assert.True(viewModel.IsMessageError);
        Assert.False(viewModel.IsSigningIn);
        Assert.False(session.IsAuthenticated);

        viewModel.Username = "nurse";
        await viewModel.SignInCommand.ExecuteAsync(string.Empty);

        Assert.Equal("Please enter your password.", viewModel.Message);
        Assert.True(viewModel.IsMessageError);
        Assert.False(viewModel.IsSigningIn);
        Assert.False(session.IsAuthenticated);
    }

    [Fact]
    public async Task SignInCommand_AuthenticatesAndStartsSession()
    {
        await using var database = await TestDatabase.CreateAsync();
        const string password = "test-login-password-123";
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "ClinicNurse",
            PasswordHash = PasswordHasher.HashPassword(password),
            Role = StaffRoles.Staff,
            IsActive = true
        });

        var session = new SessionService();
        var viewModel = CreateViewModel(
            new StaffRepository(database.Factory),
            session);
        int loginSucceededCount = 0;
        bool observedLoadingState = false;
        bool observedDisabledCredentials = false;
        bool observedLoadingButtonText = false;
        viewModel.LoginSucceeded += () => loginSucceededCount++;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(LoginViewModel.IsSigningIn) &&
                viewModel.IsSigningIn)
            {
                observedLoadingState = true;
                observedDisabledCredentials = !viewModel.CanEditCredentials;
                observedLoadingButtonText = viewModel.SignInButtonText == "Signing in...";
            }
        };
        viewModel.Username = " clinicnurse ";

        Task signInTask = viewModel.SignInCommand.ExecuteAsync(password);

        Assert.True(observedLoadingState);
        Assert.True(observedDisabledCredentials);
        Assert.True(observedLoadingButtonText);

        await signInTask;

        Assert.False(viewModel.IsSigningIn);
        Assert.True(viewModel.CanEditCredentials);
        Assert.Equal("Sign In", viewModel.SignInButtonText);
        Assert.Equal("Login successful!", viewModel.Message);
        Assert.False(viewModel.IsMessageError);
        Assert.True(session.IsAuthenticated);
        Assert.Equal("ClinicNurse", session.CurrentUser?.Username);
        Assert.Equal(StaffRoles.Staff, session.CurrentUser?.Role);
        Assert.Equal(1, loginSucceededCount);
    }

    [Fact]
    public async Task AuthenticateAsync_UpgradesSupportedOlderHashWithoutChangingSecurityStamp()
    {
        await using var database = await TestDatabase.CreateAsync();
        const string password = "synthetic-legacy-password";
        string oldHash = CreatePbkdf2Hash(password, 150_000);
        string originalStamp = Guid.NewGuid().ToString("N");
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "legacy-user",
            PasswordHash = oldHash,
            SecurityStamp = originalStamp,
            Role = StaffRoles.Staff,
            IsActive = true
        });

        var repository = new StaffRepository(database.Factory);
        var authentication = new AuthenticationService(repository);

        Staff? authenticated = await authentication.AuthenticateAsync("legacy-user", password);

        Assert.NotNull(authenticated);
        Assert.NotEqual(oldHash, authenticated.PasswordHash);
        Assert.False(PasswordHasher.NeedsRehash(authenticated.PasswordHash));
        Assert.Equal(originalStamp, authenticated.SecurityStamp);

        await using var verify = await database.Factory.CreateDbContextAsync();
        Staff persisted = await verify.StaffMembers.SingleAsync();
        Assert.Equal(authenticated.PasswordHash, persisted.PasswordHash);
        Assert.Equal(originalStamp, persisted.SecurityStamp);
    }

    [Fact]
    public async Task TryUpgradePasswordHashAsync_RequiresExpectedHashAndSecurityStamp()
    {
        await using var database = await TestDatabase.CreateAsync();
        const string password = "synthetic-password";
        string originalHash = PasswordHasher.HashPassword(password);
        string originalStamp = Guid.NewGuid().ToString("N");
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "conditional-user",
            PasswordHash = originalHash,
            SecurityStamp = originalStamp,
            Role = StaffRoles.Staff
        });

        var repository = new StaffRepository(database.Factory);
        string replacementHash = PasswordHasher.HashPassword(password);

        Assert.False(await repository.TryUpgradePasswordHashAsync(
            1, "stale-hash", originalStamp, replacementHash));
        Assert.False(await repository.TryUpgradePasswordHashAsync(
            1, originalHash, "stale-stamp", replacementHash));
        Assert.True(await repository.TryUpgradePasswordHashAsync(
            1, originalHash, originalStamp, replacementHash));

        await using var verify = await database.Factory.CreateDbContextAsync();
        Staff persisted = await verify.StaffMembers.SingleAsync();
        Assert.Equal(replacementHash, persisted.PasswordHash);
        Assert.Equal(originalStamp, persisted.SecurityStamp);
    }

    [Fact]
    public async Task AuthenticateAsync_WhenResetWinsUpgradeRace_RevalidatesLatestHash()
    {
        await using var database = await TestDatabase.CreateAsync();
        const string password = "synthetic-old-password";
        const string replacementPassword = "synthetic-reset-password";
        string oldHash = CreatePbkdf2Hash(password, 150_000);
        string resetHash = PasswordHasher.HashPassword(replacementPassword);
        string resetStamp = Guid.NewGuid().ToString("N");
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "race-user",
            PasswordHash = oldHash,
            Role = StaffRoles.Staff,
            IsActive = true
        });

        await using (var setup = await database.Factory.CreateDbContextAsync())
        {
            string trigger = $"""
                CREATE TRIGGER SimulateConcurrentPasswordReset
                BEFORE UPDATE OF PasswordHash ON StaffMembers
                WHEN NEW.PasswordHash != '{resetHash}'
                BEGIN
                    UPDATE StaffMembers
                    SET PasswordHash = '{resetHash}', SecurityStamp = '{resetStamp}'
                    WHERE Id = OLD.Id;
                    SELECT RAISE(IGNORE);
                END;
                """;
            await setup.Database.ExecuteSqlRawAsync(trigger);
        }

        var authentication = new AuthenticationService(new StaffRepository(database.Factory));

        Staff? authenticated = await authentication.AuthenticateAsync("race-user", password);

        Assert.Null(authenticated);
        await using var verify = await database.Factory.CreateDbContextAsync();
        Staff persisted = await verify.StaffMembers.SingleAsync();
        Assert.Equal(resetHash, persisted.PasswordHash);
        Assert.Equal(resetStamp, persisted.SecurityStamp);
        Assert.Equal(0, persisted.FailedLoginCount);
        Assert.Null(persisted.LockoutEndUtc);
        Assert.Empty(await verify.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task SignInCommand_PreservesInvalidCredentialFeedback()
    {
        await using var database = await TestDatabase.CreateAsync();
        await TestStaffSeeder.AddAsync(database.Factory, new Staff
        {
            Username = "ClinicNurse",
            PasswordHash = PasswordHasher.HashPassword("correct-password-123"),
            Role = StaffRoles.Staff,
            IsActive = true
        });

        var session = new SessionService();
        var viewModel = CreateViewModel(
            new StaffRepository(database.Factory),
            session);
        viewModel.Username = "ClinicNurse";

        await viewModel.SignInCommand.ExecuteAsync("incorrect-password");

        Assert.Equal("Invalid username or password.", viewModel.Message);
        Assert.True(viewModel.IsMessageError);
        Assert.False(viewModel.IsSigningIn);
        Assert.False(session.IsAuthenticated);
    }

    [Fact]
    public async Task SignInCommand_ShowsGenericMessageWhenAuthenticationFails()
    {
        var session = new SessionService();
        var repository = new StaffRepository(new ThrowingContextFactory());
        var viewModel = CreateViewModel(repository, session);
        viewModel.Username = "ClinicNurse";

        await viewModel.SignInCommand.ExecuteAsync("test-password-123");

        Assert.Equal("Unable to sign in. Please try again.", viewModel.Message);
        Assert.True(viewModel.IsMessageError);
        Assert.False(viewModel.IsSigningIn);
        Assert.False(session.IsAuthenticated);
    }

    private static LoginViewModel CreateViewModel(
        StaffRepository repository,
        SessionService session) =>
        new(new AuthenticationService(repository), session);

    private static string CreatePbkdf2Hash(string password, int iterations)
    {
        byte[] salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        byte[] derived = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            System.Security.Cryptography.HashAlgorithmName.SHA256,
            32);
        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    private sealed class ThrowingContextFactory : IDbContextFactory<MaternityManagementSystem.Data.ClinicDbContext>
    {
        public MaternityManagementSystem.Data.ClinicDbContext CreateDbContext() =>
            throw new InvalidOperationException("Test authentication failure.");

        public Task<MaternityManagementSystem.Data.ClinicDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromException<MaternityManagementSystem.Data.ClinicDbContext>(
                new InvalidOperationException("Test authentication failure."));
    }
}
