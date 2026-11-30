using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public sealed class AdminSetupWizardViewModelTests
{
    [Fact]
    public async Task StartsAtWelcomeAndNavigatesOnlyTheWizardShell()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        FirstAdminSetupReservation reservation = await Acquire(service);
        var viewModel = new AdminSetupWizardViewModel(service, reservation);

        Assert.True(viewModel.IsWelcomeStep);
        Assert.False(viewModel.CanGoBack);
        Assert.True(viewModel.CanGoNext);
        Assert.Equal("Step 1 of 5", viewModel.StepCaption);
        Assert.Equal("Welcome", viewModel.ProgressSteps[0].Title);
        Assert.True(viewModel.ProgressSteps[0].IsCurrent);

        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.CurrentStepIndex);
        Assert.True(viewModel.IsClinicStep);
        Assert.False(viewModel.IsPlaceholderStep);
        Assert.True(viewModel.ProgressSteps[0].IsComplete);
        Assert.True(viewModel.ProgressSteps[1].IsCurrent);

        viewModel.BackCommand.Execute(null);

        Assert.Equal(0, viewModel.CurrentStepIndex);
        Assert.True(viewModel.IsWelcomeStep);
    }

    [Fact]
    public async Task ClinicValuesAreRetainedWhenNavigatingBackAndForward()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        var viewModel = new AdminSetupWizardViewModel(
            service,
            await Acquire(service));

        await viewModel.NextCommand.ExecuteAsync(null);
        Assert.Equal("My Maternity Clinic", viewModel.ClinicName);
        viewModel.ClinicName = "North Clinic";
        viewModel.ClinicAddress = "12 Example Road";
        viewModel.ClinicContactNumber = "555-0100";
        viewModel.ClinicEmail = "clinic@example.test";

        await viewModel.NextCommand.ExecuteAsync(null);
        Assert.Equal(2, viewModel.CurrentStepIndex);
        viewModel.BackCommand.Execute(null);

        Assert.Equal("North Clinic", viewModel.ClinicName);
        Assert.Equal("12 Example Road", viewModel.ClinicAddress);
        Assert.Equal("555-0100", viewModel.ClinicContactNumber);
        Assert.Equal("clinic@example.test", viewModel.ClinicEmail);

        await using var db = await database.Factory.CreateDbContextAsync();
        Assert.Empty(await db.SystemSettings.Where(setting =>
            setting.Key.StartsWith("Clinic.")).ToListAsync());
    }

    [Fact]
    public async Task NavigationRequiresValidAdministratorBeforeReview()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        var viewModel = new AdminSetupWizardViewModel(
            service,
            await Acquire(service));

        await viewModel.NextCommand.ExecuteAsync(null);
        await viewModel.NextCommand.ExecuteAsync(null);
        await viewModel.NextAsync("", "long-enough-password", "long-enough-password");
        Assert.Contains("username", viewModel.StatusMessage);
        await viewModel.NextAsync(new string('u', 101), "long-enough-password", "long-enough-password");
        Assert.Contains("100 characters", viewModel.StatusMessage);
        await viewModel.NextAsync("admin", "short", "short");

        Assert.Equal(2, viewModel.CurrentStepIndex);
        Assert.Contains("12 characters", viewModel.StatusMessage);

        await viewModel.NextAsync("admin", "long-enough-pass", "mismatch");
        Assert.Contains("do not match", viewModel.StatusMessage);

        await viewModel.NextAsync(
            " admin ",
            "long-enough-password",
            "long-enough-password");

        Assert.Equal(3, viewModel.CurrentStepIndex);
        Assert.Equal("admin", viewModel.ReviewAdministratorUsername);
        Assert.Equal("Create Administrator", viewModel.NextActionText);
        Assert.DoesNotContain("Password", viewModel.ReviewAdministratorUsername);
        Assert.DoesNotContain(
            viewModel.GetType().GetProperties().Select(property => property.Name),
            name => name.Contains("Password", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Hash", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AdministratorPasswordValidationReportsMissingPasswordAndConfirmation()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        var viewModel = new AdminSetupWizardViewModel(
            service,
            await Acquire(service));

        await viewModel.NextCommand.ExecuteAsync(null);
        await viewModel.NextCommand.ExecuteAsync(null);

        await viewModel.NextAsync("admin", "", "");
        Assert.Contains("enter an administrator password", viewModel.StatusMessage);
        Assert.Equal(2, viewModel.CurrentStepIndex);

        await viewModel.NextAsync("admin", "long-enough-password", "");
        Assert.Contains("confirm the administrator password", viewModel.StatusMessage);
        Assert.Equal(2, viewModel.CurrentStepIndex);
    }

    [Fact]
    public async Task FinalConfirmationCreatesSetupAndRoutesToLogin()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        var viewModel = new AdminSetupWizardViewModel(
            service,
            await Acquire(service));
        await viewModel.NextCommand.ExecuteAsync(null);
        viewModel.ClinicName = "North Clinic";
        viewModel.ClinicAddress = "12 Example Road";
        viewModel.ClinicContactNumber = "555-0100";
        viewModel.ClinicEmail = "clinic@example.test";
        await viewModel.NextCommand.ExecuteAsync(null);
        await viewModel.NextAsync("setupadmin", "long-enough-password", "long-enough-password");

        SetupWizardCloseRequestedEventArgs? closeRequest = null;
        viewModel.CloseRequested += (_, args) => closeRequest = args;
        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsSetupComplete);
        Assert.True(viewModel.IsCompletionStep);
        Assert.Equal(4, viewModel.CurrentStepIndex);
        Assert.Null(closeRequest);

        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            Staff admin = await db.StaffMembers.SingleAsync();
            Assert.Equal(StaffRoles.Admin, admin.Role);
            Assert.True(admin.IsActive);
            Assert.True(PasswordHasher.VerifyPassword(
                "long-enough-password",
                admin.PasswordHash));
            Assert.Equal("North Clinic", (await db.SystemSettings.SingleAsync(
                setting => setting.Key == SystemSettingKeys.Clinic.Name)).Value);
        }

        viewModel.ContinueToLoginCommand.Execute(null);
        Assert.NotNull(closeRequest);
        Assert.True(closeRequest.ContinueToLogin);
    }

    [Fact]
    public async Task CancelRequestsApplicationCloseAndOwnerCanReleaseReservation()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        FirstAdminSetupReservation reservation = await Acquire(service);
        var viewModel = new AdminSetupWizardViewModel(service, reservation);
        SetupWizardCloseRequestedEventArgs? closeRequest = null;
        viewModel.CloseRequested += (_, args) => closeRequest = args;

        viewModel.CancelCommand.Execute(null);

        Assert.NotNull(closeRequest);
        Assert.False(closeRequest.ContinueToLogin);
        Assert.Empty(closeRequest.Message);

        FirstAdminSetupResult released =
            await service.ReleaseReservationAsync(reservation);
        FirstAdminSetupResult reacquired =
            await service.AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.ReservationReleased,
            released.Status);
        Assert.Equal(
            FirstAdminSetupStatus.ReservationAcquired,
            reacquired.Status);
    }

    [Fact]
    public async Task ExpiredReservationClosesWizardWithoutAdvancing()
    {
        await using var database = await TestDatabase.CreateAsync();
        var clock = new MutableTimeProvider();
        var service = CreateService(database, clock);
        FirstAdminSetupReservation reservation = await Acquire(service);
        var viewModel = new AdminSetupWizardViewModel(service, reservation);
        SetupWizardCloseRequestedEventArgs? closeRequest = null;
        viewModel.CloseRequested += (_, args) => closeRequest = args;

        clock.Advance(
            FirstAdminSetupService.ReservationLeaseDuration +
            TimeSpan.FromSeconds(1));
        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsUnavailable);
        Assert.Equal(0, viewModel.CurrentStepIndex);
        Assert.NotNull(closeRequest);
        Assert.False(closeRequest.ContinueToLogin);
        Assert.Contains("expired", closeRequest.Message);
        Assert.False(viewModel.CanGoNext);
    }

    [Fact]
    public async Task CompletedSetupClosesWizardAndRoutesToLogin()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = CreateService(database);
        FirstAdminSetupReservation reservation = await Acquire(service);
        await new StaffRepository(database.Factory).AddAsync(new Staff
        {
            Username = "alreadycreated",
            PasswordHash = "test-hash",
            Role = StaffRoles.Admin,
            IsActive = false
        });
        var viewModel = new AdminSetupWizardViewModel(service, reservation);
        SetupWizardCloseRequestedEventArgs? closeRequest = null;
        viewModel.CloseRequested += (_, args) => closeRequest = args;

        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsUnavailable);
        Assert.Equal(0, viewModel.CurrentStepIndex);
        Assert.NotNull(closeRequest);
        Assert.True(closeRequest.ContinueToLogin);
        Assert.Contains("completed", closeRequest.Message);
    }

    private static FirstAdminSetupService CreateService(
        TestDatabase database,
        TimeProvider? timeProvider = null)
    {
        return new FirstAdminSetupService(
            new StaffRepository(database.Factory, timeProvider));
    }

    private static async Task<FirstAdminSetupReservation> Acquire(
        FirstAdminSetupService service)
    {
        FirstAdminSetupResult result =
            await service.AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.ReservationAcquired,
            result.Status);

        return Assert.IsType<FirstAdminSetupReservation>(result.Reservation);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration)
        {
            _now += duration;
        }
    }
}
