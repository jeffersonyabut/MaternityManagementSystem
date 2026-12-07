
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public class StaffRepositoryTests
{
    private static Staff CreateTestAdmin(string username)
    {
        return new Staff
        {
            Username = username,
            PasswordHash = "test-password-hash",
            Role = StaffRoles.Staff,
            IsActive = false
        };
    }

    [Fact]
    public async Task TryCreateFirstSuperAdminAsync_WhenNoAccountsExist_CreatesActiveSuperAdmin()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var repository =
            new StaffRepository(testDatabase.Factory);
        var setupService = new FirstAdminSetupService(repository);
        FirstAdminSetupResult reservationResult =
            await setupService.AcquireReservationAsync();
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            reservationResult.Reservation);

        var superAdmin = CreateTestAdmin("firstadmin");

        FirstAdminSetupResult result =
            await setupService.CreateInitialSuperAdminAsync(reservation, superAdmin);

        Assert.Equal(
            FirstAdminSetupStatus.InitialSuperAdminCreated,
            result.Status);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAdmin =
            await verificationContext.StaffMembers.SingleAsync();

        Assert.Equal("firstadmin", savedAdmin.Username);
        Assert.Equal("FIRSTADMIN", savedAdmin.NormalizedUsername);
        Assert.Equal(StaffRoles.SuperAdmin, savedAdmin.Role);
        Assert.True(savedAdmin.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(savedAdmin.SecurityStamp));
    }

    [Fact]
    public async Task TryCreateFirstSuperAdminAsync_WhenAccountAlreadyExists_ReturnsFalse()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var repository =
            new StaffRepository(testDatabase.Factory);
        var setupService = new FirstAdminSetupService(repository);
        FirstAdminSetupResult reservationResult =
            await setupService.AcquireReservationAsync();
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            reservationResult.Reservation);

        var firstAdmin = CreateTestAdmin("firstadmin");

        FirstAdminSetupResult firstResult =
            await setupService.CreateInitialSuperAdminAsync(
                reservation,
                firstAdmin);

        Assert.Equal(
            FirstAdminSetupStatus.InitialSuperAdminCreated,
            firstResult.Status);

        FirstAdminSetupResult secondResult =
            await setupService.AcquireReservationAsync();

        Assert.Equal(
            FirstAdminSetupStatus.SetupAlreadyCompleted,
            secondResult.Status);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAccounts =
            await verificationContext.StaffMembers.ToListAsync();

        var savedAdmin = Assert.Single(savedAccounts);

        Assert.Equal("firstadmin", savedAdmin.Username);
        Assert.Equal(StaffRoles.SuperAdmin, savedAdmin.Role);
    }

    [Fact]
    public async Task TryCreateFirstSuperAdminAsync_WhenCalledConcurrently_CreatesOnlyOneSuperAdmin()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var firstRepository = new StaffRepository(testDatabase.Factory);
        var firstService = new FirstAdminSetupService(firstRepository);
        var secondService = new FirstAdminSetupService(
            new StaffRepository(testDatabase.Factory));

        FirstAdminSetupResult acquired =
            await firstService.AcquireReservationAsync();
        var reservation = Assert.IsType<FirstAdminSetupReservation>(
            acquired.Reservation);

        var firstAdmin = CreateTestAdmin("firstadmin");
        var secondAdmin = CreateTestAdmin("secondadmin");

        var startGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        Task<FirstAdminSetupResult> firstAttempt = Task.Run(async () =>
        {
            await startGate.Task;
            return await firstService.CreateInitialSuperAdminAsync(
                reservation,
                firstAdmin);
        });

        Task<FirstAdminSetupResult> secondAttempt = Task.Run(async () =>
        {
            await startGate.Task;
            return await secondService.CreateInitialSuperAdminAsync(
                new FirstAdminSetupReservation(
                    Guid.NewGuid().ToString("N")),
                secondAdmin);
        });

        startGate.SetResult();

        FirstAdminSetupResult[] results =
            await Task.WhenAll(firstAttempt, secondAttempt);

        Assert.Single(results, result =>
            result.Status == FirstAdminSetupStatus.InitialSuperAdminCreated);
        Assert.Single(results, result =>
            result.Status == FirstAdminSetupStatus.ReservationLostOrInvalid);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAccounts =
            await verificationContext.StaffMembers.ToListAsync();

        var savedAdmin = Assert.Single(savedAccounts);

        Assert.Equal(StaffRoles.SuperAdmin, savedAdmin.Role);
        Assert.True(savedAdmin.IsActive);

        Assert.Contains(
            savedAdmin.Username,
            new[] { "firstadmin", "secondadmin" });
    }
}
