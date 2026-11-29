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
        await new StaffRepository(database.Factory).AddAsync(new Staff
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
    public async Task SignInCommand_PreservesInvalidCredentialFeedback()
    {
        await using var database = await TestDatabase.CreateAsync();
        await new StaffRepository(database.Factory).AddAsync(new Staff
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
