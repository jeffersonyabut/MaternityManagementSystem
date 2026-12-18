
using System;
using System.Threading.Tasks;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;
using MaternityManagementSystem.ViewModels;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MaternityManagementSystem.Tests;

public class VitalSignServiceTests
{
    [Fact]
    public async Task DeviceTransfer_SavesHrAndSpo2AndPreservesManualValuesAndVisitAssociation()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId })
        {
            SystolicBloodPressureInput = "120",
            DiastolicBloodPressureInput = "80",
            TemperatureCelsiusInput = "36.5"
        };
        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true);
        bool saved = false;
        registration.VitalSignSaved += () => saved = true;

        await registration.SaveAsync();

        Assert.True(saved);
        await using var verify = await testDatabase.Factory.CreateDbContextAsync();
        VitalSign result = await verify.VitalSigns.SingleAsync(item => item.PrenatalVisitId == prenatalVisitId);
        Assert.Equal(prenatalVisitId, result.PrenatalVisitId);
        Assert.Equal(76, result.HeartRate);
        Assert.Equal(98m, result.OxygenSaturation);
        Assert.Equal(120, result.SystolicBloodPressure);
        Assert.Equal(80, result.DiastolicBloodPressure);
        Assert.Equal(36.5m, result.TemperatureCelsius);
    }

    [Fact]
    public async Task SimulatedBloodPressureIsShownInFormButExcludedWhenSaving()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId });

        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true,
            temperatureCelsius: 36.5m, systolicBloodPressure: 132,
            diastolicBloodPressure: 84, bloodPressureIsSimulated: true);

        Assert.Equal("132", registration.SystolicBloodPressureInput);
        Assert.Equal("84", registration.DiastolicBloodPressureInput);
        Assert.True(registration.IsHeartRateReadOnly);
        Assert.True(registration.IsOxygenSaturationReadOnly);
        Assert.True(registration.IsTemperatureReadOnly);
        Assert.True(registration.AreBloodPressureFieldsReadOnly);
        Assert.True(registration.BloodPressureIsSimulated);
        await registration.SaveAsync();

        await using var verify = await testDatabase.Factory.CreateDbContextAsync();
        VitalSign saved = await verify.VitalSigns.SingleAsync(item => item.PrenatalVisitId == prenatalVisitId);
        Assert.Null(saved.SystolicBloodPressure);
        Assert.Null(saved.DiastolicBloodPressure);
        Assert.Equal(76, saved.HeartRate);
        Assert.Equal(98m, saved.OxygenSaturation);
        Assert.Equal(36.5m, saved.TemperatureCelsius);
        Assert.Null(verify.Model.FindEntityType(typeof(VitalSign))!
            .FindProperty(nameof(VitalSign.IsSimulatedBloodPressure)));
    }

    [Fact]
    public async Task TransferWithoutTemperatureLocksTransferredFieldsButLeavesTemperatureEditable()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(
            await CreateServiceAsync(testDatabase), new PrenatalVisit { Id = prenatalVisitId });

        Assert.False(registration.IsHeartRateReadOnly);
        Assert.False(registration.IsOxygenSaturationReadOnly);
        Assert.False(registration.IsTemperatureReadOnly);
        Assert.False(registration.AreBloodPressureFieldsReadOnly);

        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true,
            systolicBloodPressure: 132, diastolicBloodPressure: 84,
            bloodPressureIsSimulated: true);

        Assert.True(registration.IsHeartRateReadOnly);
        Assert.True(registration.IsOxygenSaturationReadOnly);
        Assert.False(registration.IsTemperatureReadOnly);
        Assert.True(registration.AreBloodPressureFieldsReadOnly);
        Assert.True(registration.BloodPressureIsSimulated);
    }

    [Fact]
    public async Task NewRegistrationStartsEditableAfterPreviousTransfer()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId });
        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true,
            temperatureCelsius: 36.5m, systolicBloodPressure: 132,
            diastolicBloodPressure: 84, bloodPressureIsSimulated: true);

        var resetRegistration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId });

        Assert.False(resetRegistration.IsHeartRateReadOnly);
        Assert.False(resetRegistration.IsOxygenSaturationReadOnly);
        Assert.False(resetRegistration.IsTemperatureReadOnly);
        Assert.False(resetRegistration.AreBloodPressureFieldsReadOnly);
        Assert.False(resetRegistration.BloodPressureIsSimulated);
    }

    [Fact]
    public async Task EditingBothTransferredBloodPressureValuesMakesThemManualAndSaveable()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId });

        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true,
            temperatureCelsius: 36.5m, systolicBloodPressure: 132,
            diastolicBloodPressure: 84, bloodPressureIsSimulated: true);
        registration.SystolicBloodPressureInput = "126";
        registration.DiastolicBloodPressureInput = "82";

        Assert.False(registration.BloodPressureIsSimulated);
        await registration.SaveAsync();

        await using var verify = await testDatabase.Factory.CreateDbContextAsync();
        VitalSign saved = await verify.VitalSigns.SingleAsync(item => item.PrenatalVisitId == prenatalVisitId);
        Assert.Equal(126, saved.SystolicBloodPressure);
        Assert.Equal(82, saved.DiastolicBloodPressure);
        Assert.Equal(76, saved.HeartRate);
        Assert.Equal(98m, saved.OxygenSaturation);
        Assert.Equal(36.5m, saved.TemperatureCelsius);
    }

    [Fact]
    public async Task EditingOnlyOneTransferredBloodPressureValueKeepsThePairExcluded()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        var registration = new VitalSignRegistrationViewModel(service,
            new PrenatalVisit { Id = prenatalVisitId });

        registration.TransferDeviceReadings(76, 98m,
            replaceHeartRate: true, replaceOxygenSaturation: true,
            systolicBloodPressure: 132, diastolicBloodPressure: 84,
            bloodPressureIsSimulated: true);
        registration.SystolicBloodPressureInput = "126";

        Assert.True(registration.BloodPressureIsSimulated);
        await registration.SaveAsync();

        await using var verify = await testDatabase.Factory.CreateDbContextAsync();
        VitalSign saved = await verify.VitalSigns.SingleAsync(item => item.PrenatalVisitId == prenatalVisitId);
        Assert.Null(saved.SystolicBloodPressure);
        Assert.Null(saved.DiastolicBloodPressure);
    }

    [Fact]
    public async Task CreateVitalSignAsync_WhenAuthenticated_SavesVitalSignAndAudit()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);

        var vitalSign = CreateValidVitalSign(prenatalVisitId);

        var result = await service.CreateVitalSignAsync(vitalSign);

        Assert.True(result.Id > 0);
        Assert.Equal(prenatalVisitId, result.PrenatalVisitId);
        Assert.Equal(120, result.SystolicBloodPressure);
        Assert.Equal(80, result.DiastolicBloodPressure);
        Assert.NotEqual(default, result.CreatedAtUtc);
        Assert.Null(result.UpdatedAtUtc);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var auditLog =
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .FirstOrDefaultAsync(
                    verificationContext.AuditLogs,
                    log => log.EntityType == "VitalSign" &&
                           log.EntityId == result.Id &&
                           log.Action == "Created");

        Assert.NotNull(auditLog);
        Assert.Equal("test-staff", auditLog.Username);
    }

    [Fact]
    public async Task ArchivedPatientCannotCreateEditOrArchiveVitalSignsButHistoryRemainsReadable()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int visitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        VitalSign existing = await service.CreateVitalSignAsync(CreateValidVitalSign(visitId));

        await using (var db = await testDatabase.Factory.CreateDbContextAsync())
        {
            var visit = await db.PrenatalVisits.SingleAsync(item => item.Id == visitId);
            var pregnancy = await db.Pregnancies.SingleAsync(item => item.Id == visit.PregnancyId);
            var patient = await db.Patients.SingleAsync(item => item.Id == pregnancy.PatientId);
            patient.IsArchived = true;
            patient.ArchivedAtUtc = DateTime.UtcNow;
            patient.ArchiveReason = "Synthetic test archive";
            await db.SaveChangesAsync();
        }

        var createError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateVitalSignAsync(CreateValidVitalSign(visitId)));
        Assert.Contains("This patient is archived", createError.Message);

        VitalSign changed = CreateValidVitalSign(visitId);
        changed.Id = existing.Id;
        changed.HeartRate = 95;
        var updateError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.UpdateVitalSignAsync(changed));
        Assert.Contains("This patient is archived", updateError.Message);

        var archiveError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ArchiveVitalSignAsync(existing.Id, "Synthetic reason"));
        Assert.Contains("This patient is archived", archiveError.Message);
        Assert.Single(await service.GetByPrenatalVisitIdAsync(visitId));
        Assert.Equal(80, (await service.GetByIdAsync(existing.Id))?.HeartRate);
    }

    [Fact]
    public async Task CreateVitalSignAsync_WhenUnauthenticated_ThrowsUnauthorizedAccessException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = CreateUnauthenticatedService(testDatabase);

        var exception = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.CreateVitalSignAsync(
                CreateValidVitalSign(prenatalVisitId)));

        Assert.Contains("logged in", exception.Message);
    }

    [Fact]
    public async Task CreateVitalSignAsync_WhenPrenatalVisitDoesNotExist_ThrowsArgumentException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateVitalSignAsync(
                CreateValidVitalSign(999999)));

        Assert.Contains("could not be found", exception.Message);
    }

    [Fact]
    public async Task CreateVitalSignAsync_WhenBloodPressureIsIncomplete_ThrowsArgumentException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);

        var vitalSign = CreateValidVitalSign(prenatalVisitId);
        vitalSign.DiastolicBloodPressure = null;

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateVitalSignAsync(vitalSign));
    }

    [Fact]
    public async Task GetByIdAsync_WhenUnauthenticated_ThrowsUnauthorizedAccessException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var service = CreateUnauthenticatedService(testDatabase);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetByIdAsync(1));
    }

    [Fact]
    public async Task GetByPrenatalVisitIdAsync_WhenUnauthenticated_ThrowsUnauthorizedAccessException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var service = CreateUnauthenticatedService(testDatabase);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetByPrenatalVisitIdAsync(1));
    }

    [Fact]
    public async Task UpdateVitalSignAsync_WhenAuthenticated_UpdatesVitalSignAndAudit()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);

        var original = await service.CreateVitalSignAsync(
            CreateValidVitalSign(prenatalVisitId));

        var updated = CreateValidVitalSign(prenatalVisitId);
        updated.Id = original.Id;
        updated.HeartRate = 90;
        updated.Notes = "Updated vital signs notes.";

        var result = await service.UpdateVitalSignAsync(updated);

        Assert.Equal(original.Id, result.Id);
        Assert.Equal(90, result.HeartRate);
        Assert.Equal("Updated vital signs notes.", result.Notes);
        Assert.NotNull(result.UpdatedAtUtc);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var auditLog =
            await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .FirstOrDefaultAsync(
                    verificationContext.AuditLogs,
                    log => log.EntityType == "VitalSign" &&
                           log.EntityId == original.Id &&
                           log.Action == "Updated");

        Assert.NotNull(auditLog);
        Assert.Equal("test-staff", auditLog.Username);
    }

    [Fact]
    public async Task UpdateVitalSignAsync_ExcludesBloodPressureMarkedAsSimulated()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        int prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);
        VitalSign original = await service.CreateVitalSignAsync(CreateValidVitalSign(prenatalVisitId));
        VitalSign update = CreateValidVitalSign(prenatalVisitId);
        update.Id = original.Id;
        update.IsSimulatedBloodPressure = true;
        update.HeartRate = 91;

        await service.UpdateVitalSignAsync(update);

        await using var verify = await testDatabase.Factory.CreateDbContextAsync();
        VitalSign saved = await verify.VitalSigns.SingleAsync(item => item.Id == original.Id);
        Assert.Null(saved.SystolicBloodPressure);
        Assert.Null(saved.DiastolicBloodPressure);
        Assert.Equal(91, saved.HeartRate);
    }

    [Fact]
    public async Task UpdateVitalSignAsync_WhenUnauthenticated_ThrowsUnauthorizedAccessException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var service = CreateUnauthenticatedService(testDatabase);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.UpdateVitalSignAsync(
                new VitalSign { Id = 1 }));
    }

    [Fact]
    public async Task UpdateVitalSignAsync_WhenRecordIsArchived_ThrowsInvalidOperationException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var prenatalVisitId = await CreatePrenatalVisitAsync(testDatabase);
        var service = await CreateServiceAsync(testDatabase);

        var original = await service.CreateVitalSignAsync(
            CreateValidVitalSign(prenatalVisitId));

        await service.ArchiveVitalSignAsync(
            original.Id,
            "Duplicate record.");

        var updated = CreateValidVitalSign(prenatalVisitId);
        updated.Id = original.Id;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.UpdateVitalSignAsync(updated));

        Assert.Contains(
            "Archived vital signs records cannot be edited.",
            exception.Message);
    }

    [Fact]
    public async Task ArchiveVitalSignAsync_WhenUnauthenticated_ThrowsUnauthorizedAccessException()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();

        var service = CreateUnauthenticatedService(testDatabase);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ArchiveVitalSignAsync(1, "Test reason."));
    }

    private static VitalSign CreateValidVitalSign(int prenatalVisitId)
    {
        return new VitalSign
        {
            PrenatalVisitId = prenatalVisitId,
            SystolicBloodPressure = 120,
            DiastolicBloodPressure = 80,
            HeartRate = 80,
            RespiratoryRate = 18,
            TemperatureCelsius = 36.5m,
            OxygenSaturation = 98m,
            WeightKg = 55m,
            FetalHeartRate = 140,
            RecordedAtUtc = DateTime.UtcNow,
            Notes = "Routine vital signs assessment."
        };
    }

    private static async Task<int> CreatePrenatalVisitAsync(
        TestDatabase testDatabase)
    {
        await using var dbContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var patient = new Patient
        {
            PatientNumber = $"TEST-VS-{Guid.NewGuid():N}",
            FirstName = "Jane",
            LastName = "Doe",
            CreatedAtUtc = DateTime.UtcNow
        };

        dbContext.Patients.Add(patient);
        await dbContext.SaveChangesAsync();

        var pregnancy = new Pregnancy
        {
            PatientId = patient.Id,
            Status = "Current",
            LastMenstrualPeriod = new DateOnly(2026, 1, 1),
            EstimatedDueDate = new DateOnly(2026, 10, 8),
            CreatedAtUtc = DateTime.UtcNow
        };

        dbContext.Pregnancies.Add(pregnancy);
        await dbContext.SaveChangesAsync();

        var visit = new PrenatalVisit
        {
            PregnancyId = pregnancy.Id,
            VisitDate = new DateOnly(2026, 2, 1),
            Notes = "Test prenatal visit.",
            CreatedAtUtc = DateTime.UtcNow
        };

        dbContext.PrenatalVisits.Add(visit);
        await dbContext.SaveChangesAsync();

        return visit.Id;
    }

    private static async Task<VitalSignService> CreateServiceAsync(
        TestDatabase testDatabase)
    {
        var sessionService =
            await CreateAuthenticatedSessionAsync(testDatabase);

        var authorizationService =
            new AuthorizationService(
                sessionService,
                new StaffRepository(testDatabase.Factory));

        return new VitalSignService(
            new VitalSignRepository(testDatabase.Factory),
            new PrenatalVisitRepository(testDatabase.Factory),
            authorizationService,
            sessionService);
    }

    private static VitalSignService CreateUnauthenticatedService(
        TestDatabase testDatabase)
    {
        var sessionService = new SessionService();

        var authorizationService =
            new AuthorizationService(
                sessionService,
                new StaffRepository(testDatabase.Factory));

        return new VitalSignService(
            new VitalSignRepository(testDatabase.Factory),
            new PrenatalVisitRepository(testDatabase.Factory),
            authorizationService,
            sessionService);
    }

    private static async Task<SessionService> CreateAuthenticatedSessionAsync(
        TestDatabase testDatabase)
    {
        int staffId;
        string securityStamp;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            var staff = new Staff
            {
                Username = "test-staff",
                PasswordHash = "test-password-hash",
                Role = StaffRoles.Staff,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };

            dbContext.Set<Staff>().Add(staff);
            await dbContext.SaveChangesAsync();

            staffId = staff.Id;
            securityStamp = staff.SecurityStamp;
        }

        var sessionService = new SessionService();

        sessionService.StartSession(
            new UserSession(
                staffId,
                "test-staff",
                StaffRoles.Staff,
                securityStamp));

        return sessionService;
    }
}
