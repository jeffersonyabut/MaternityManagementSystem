
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Tests;

public class AppointmentServiceTests
{
    private static async Task<AppointmentService> CreateServiceAsync(
        TestDatabase testDatabase,
        string? configuredDuration = "30",
        DateTime? clockUtcNow = null,
        string? configuredSlotInterval = "30")
    {
        int staffId;
        const string username = "appointment-test-user";
        string securityStamp;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            var staff = new Staff
            {
                Username = username,
                NormalizedUsername = "APPOINTMENT-TEST-USER",
                PasswordHash = "test-password-hash",
                Role = StaffRoles.Admin,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            };

            dbContext.StaffMembers.Add(staff);

            if (configuredDuration is not null)
            {
                dbContext.SystemSettings.Add(new SystemSetting
                {
                    Key = SystemSettingKeys.Appointments.DefaultDuration,
                    Value = configuredDuration
                });
            }

            if (configuredSlotInterval is not null)
            {
                dbContext.SystemSettings.Add(new SystemSetting
                {
                    Key = SystemSettingKeys.Appointments.SlotIntervalMinutes,
                    Value = configuredSlotInterval
                });
            }

            await dbContext.SaveChangesAsync();

            staffId = staff.Id;
            securityStamp = staff.SecurityStamp;
        }

        var sessionService = new SessionService();

        sessionService.StartSession(
            new UserSession(
                staffId,
                username,
                StaffRoles.Admin,
                securityStamp));

        var staffRepository =
            new StaffRepository(testDatabase.Factory);

        var authorizationService = new AuthorizationService(
            sessionService,
            staffRepository);

        var settingRepository =
            new SystemSettingRepository(testDatabase.Factory);

        var systemSettingService = new SystemSettingService(
            settingRepository,
            authorizationService,
            sessionService);

        var regionalSettingsService =
            new RegionalSettingsService(settingRepository);

        return new AppointmentService(
            new AppointmentRepository(testDatabase.Factory),
            new PatientRepository(testDatabase.Factory),
            new PregnancyRepository(testDatabase.Factory),
            authorizationService,
            sessionService,
            regionalSettingsService,
            systemSettingService,
            clock: clockUtcNow.HasValue
                ? new FixedClock(clockUtcNow.Value)
                : null);
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    private static async Task<int> CreatePatientAsync(
        TestDatabase testDatabase,
        string patientNumber = "PAT-001")
    {
        await using var dbContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var patient = new Patient
        {
            PatientNumber = patientNumber,
            FirstName = "Test",
            LastName = "Patient"
        };

        dbContext.Patients.Add(patient);
        await dbContext.SaveChangesAsync();

        return patient.Id;
    }

    private static DateOnly GetFutureDate()
    {
        return DateOnly.FromDateTime(
            DateTime.UtcNow.AddDays(2));
    }

    private static Appointment CreateAppointment(
        int patientId,
        TimeOnly startTime,
        TimeOnly? endTime = null,
        int? pregnancyId = null)
    {
        return new Appointment
        {
            PatientId = patientId,
            PregnancyId = pregnancyId,
            AppointmentDate = GetFutureDate(),
            StartTime = startTime,
            EndTime = endTime,
            Purpose = "Prenatal consultation",
            Status = "Scheduled"
        };
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenEndTimeIsMissing_UsesConfiguredDuration()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(
            testDatabase,
            "45");

        int patientId =
            await CreatePatientAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 0));

        var result = await service.CreateAppointmentAsync(
            appointment);

        Assert.Equal(
            new TimeOnly(10, 45),
            result.EndTime);

        Assert.Equal("Scheduled", result.Status);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAppointment =
            await verificationContext.Appointments.SingleAsync();

        Assert.Equal(
            new TimeOnly(10, 45),
            savedAppointment.EndTime);
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenPatientIsArchived_RejectsCreation()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId;
        await using (var db = await testDatabase.Factory.CreateDbContextAsync())
        {
            var patient = new Patient
            {
                PatientNumber = "ARCHIVED-APPOINTMENT",
                FirstName = "Test", LastName = "Patient",
                IsArchived = true, ArchivedAtUtc = DateTime.UtcNow,
                ArchiveReason = "Synthetic fixture"
            };
            db.Patients.Add(patient);
            await db.SaveChangesAsync();
            patientId = patient.Id;
        }
        var appointment = CreateAppointment(patientId, new TimeOnly(10, 0));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateAppointmentAsync(appointment));
        Assert.Contains("This patient is archived", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("241")]
    [InlineData("0")]
    public async Task GetDefaultAppointmentDurationMinutesAsync_WhenSettingIsMissingOrInvalid_ReturnsThirtyMinutes(
        string? configuredDuration)
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(
            testDatabase,
            configuredDuration);

        int result =
            await service.GetDefaultAppointmentDurationMinutesAsync();

        Assert.Equal(30, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("241")]
    public async Task GetAppointmentSlotIntervalMinutesAsync_WhenMissingOrInvalid_ReturnsThirty(
        string? configuredInterval)
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(
            testDatabase,
            configuredSlotInterval: configuredInterval);

        Assert.Equal(30, await service.GetAppointmentSlotIntervalMinutesAsync());
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_DefaultsToThirtyMinuteGrid()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);

        var available = await service.GetAvailableAppointmentStartTimesAsync(GetFutureDate());

        Assert.Equal(18, available.Count);
        Assert.Equal(new TimeOnly(8, 0), available[0]);
        Assert.Equal(new TimeOnly(8, 30), available[1]);
        Assert.Equal(new TimeOnly(16, 30), available[^1]);
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_UsesConfiguredIntervalIndependentlyOfDuration()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(
            testDatabase,
            configuredDuration: "30",
            configuredSlotInterval: "45");

        var available = await service.GetAvailableAppointmentStartTimesAsync(GetFutureDate());

        Assert.Equal(12, available.Count);
        Assert.Equal(new TimeOnly(8, 0), available[0]);
        Assert.Equal(new TimeOnly(8, 45), available[1]);
        Assert.Equal(new TimeOnly(16, 15), available[^1]);
        Assert.Equal(30, await service.GetDefaultAppointmentDurationMinutesAsync());
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_ExcludesAppointmentsThatWouldEndAfterClosing()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(
            testDatabase,
            configuredDuration: "30",
            configuredSlotInterval: "5");

        var available = await service.GetAvailableAppointmentStartTimesAsync(GetFutureDate());

        Assert.Contains(new TimeOnly(16, 30), available);
        Assert.DoesNotContain(new TimeOnly(16, 35), available);
    }

    [Theory]
    [InlineData("Scheduled", false)]
    [InlineData("Confirmed", false)]
    [InlineData("Completed", true)]
    [InlineData("Cancelled", true)]
    [InlineData("No-show", true)]
    public async Task GetAvailableAppointmentStartTimesAsync_UsesActiveStatusAndArchiveRules(
        string status,
        bool slotAvailable)
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        DateOnly date = GetFutureDate();

        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            var seededAppointment = CreateAppointment(
                patientId,
                new TimeOnly(8, 0),
                new TimeOnly(8, 30));
            seededAppointment.AppointmentDate = date;
            seededAppointment.Status = status;
            dbContext.Appointments.Add(seededAppointment);
            await dbContext.SaveChangesAsync();
        }

        var available = await service.GetAvailableAppointmentStartTimesAsync(date);
        Assert.Equal(slotAvailable, available.Contains(new TimeOnly(8, 0)));
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_ArchivedAppointmentDoesNotBlock()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        var archived = CreateAppointment(
            patientId,
            new TimeOnly(8, 0),
            new TimeOnly(8, 30));
        archived.AppointmentDate = GetFutureDate();
        archived.IsArchived = true;
        archived.ArchivedAtUtc = DateTime.UtcNow;

        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.Add(archived);
            await dbContext.SaveChangesAsync();
        }

        var available = await service.GetAvailableAppointmentStartTimesAsync(GetFutureDate());
        Assert.Contains(new TimeOnly(8, 0), available);
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_UsesHalfOpenIntervals()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        var adjacent = CreateAppointment(
            patientId,
            new TimeOnly(7, 30),
            new TimeOnly(8, 0));
        adjacent.AppointmentDate = GetFutureDate();

        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.Add(adjacent);
            await dbContext.SaveChangesAsync();
        }

        var available = await service.GetAvailableAppointmentStartTimesAsync(GetFutureDate());
        Assert.Contains(new TimeOnly(8, 0), available);
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_ExcludesAppointmentBeingEdited()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        int appointmentId;
        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(8, 0),
            new TimeOnly(9, 0));
        appointment.AppointmentDate = GetFutureDate();

        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.Add(appointment);
            await dbContext.SaveChangesAsync();
            appointmentId = appointment.Id;
        }

        var available = await service.GetAvailableAppointmentStartTimesAsync(
            GetFutureDate(),
            excludingAppointmentId: appointmentId,
            appointmentDuration: TimeSpan.FromHours(1),
            preserveStartTime: new TimeOnly(8, 0));

        Assert.Contains(new TimeOnly(8, 0), available);
    }

    [Fact]
    public async Task GetAvailableAppointmentStartTimesAsync_UsesClinicLocalTimeForToday()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(
            testDatabase,
            clockUtcNow: new DateTime(2026, 12, 17, 0, 15, 0, DateTimeKind.Utc));
        DateOnly clinicToday = new(2026, 12, 17);

        var available = await service.GetAvailableAppointmentStartTimesAsync(clinicToday);

        Assert.DoesNotContain(new TimeOnly(8, 0), available);
        Assert.Contains(new TimeOnly(8, 30), available);
    }

    [Fact]
    public async Task CreateAppointmentAsync_AlwaysCalculatesEndFromConfiguredDuration()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase, "45");
        int patientId = await CreatePatientAsync(testDatabase);
        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 0),
            new TimeOnly(10, 10));

        var created = await service.CreateAppointmentAsync(appointment);

        Assert.Equal(new TimeOnly(10, 45), created.EndTime);
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenDefaultDurationExtendsPastMidnight_ThrowsArgumentException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(
            testDatabase,
            "30");

        int patientId =
            await CreatePatientAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(23, 45));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateAppointmentAsync(appointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Empty(
            await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_IgnoresCallerEndTimeAndUsesConfiguredDuration()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(
            testDatabase,
            "30");

        int patientId =
            await CreatePatientAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 0),
            new TimeOnly(16, 0));

        var result = await service.CreateAppointmentAsync(
            appointment);

        Assert.Equal(
            new TimeOnly(10, 30),
            result.EndTime);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Single(
            await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenAppointmentOverlapsExistingAppointment_ThrowsInvalidOperationException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.Add(CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                new TimeOnly(11, 0)));

            await dbContext.SaveChangesAsync();
        }

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 30),
            new TimeOnly(11, 30));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateAppointmentAsync(appointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Single(
            await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenAppointmentStartsAtExistingEndTime_AllowsAppointment()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.Add(CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                new TimeOnly(10, 30)));

            await dbContext.SaveChangesAsync();
        }

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 30),
            new TimeOnly(11, 0));

        var result = await service.CreateAppointmentAsync(
            appointment);

        Assert.NotNull(result);
        Assert.Equal(new TimeOnly(10, 30), result.StartTime);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Equal(
            2,
            await verificationContext.Appointments.CountAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenPregnancyBelongsToAnotherPatient_ThrowsInvalidOperationException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int firstPatientId =
            await CreatePatientAsync(testDatabase, "PAT-001");

        int secondPatientId =
            await CreatePatientAsync(testDatabase, "PAT-002");

        int pregnancyId;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            var pregnancy = new Pregnancy
            {
                PatientId = secondPatientId,
                Status = "Current"
            };

            dbContext.Pregnancies.Add(pregnancy);
            await dbContext.SaveChangesAsync();

            pregnancyId = pregnancy.Id;
        }

        var appointment = CreateAppointment(
            firstPatientId,
            new TimeOnly(10, 0),
            pregnancyId: pregnancyId);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateAppointmentAsync(appointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Empty(
            await verificationContext.Appointments.ToListAsync());
    }



    [Fact]
    public async Task CreateAppointmentAsync_WhenPatientDoesNotExist_ThrowsArgumentException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId: 999,
            new TimeOnly(10, 0));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateAppointmentAsync(appointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Empty(
            await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenCallerEndTimeIsNotAfterStartTime_UsesConfiguredDuration()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 0),
            new TimeOnly(10, 0));

        var created = await service.CreateAppointmentAsync(appointment);
        Assert.Equal(new TimeOnly(10, 30), created.EndTime);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Single(await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_WhenAppointmentIsInThePast_ThrowsArgumentException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 0));

        appointment.AppointmentDate =
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateAppointmentAsync(appointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Empty(
            await verificationContext.Appointments.ToListAsync());
    }

    [Fact]
    public async Task UpdateAppointmentAsync_WhenRescheduledToAvailableTime_UpdatesAppointment()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        int appointmentId;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            var appointment = CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                new TimeOnly(10, 30));

            dbContext.Appointments.Add(appointment);
            await dbContext.SaveChangesAsync();

            appointmentId = appointment.Id;
        }

        var updatedAppointment = new Appointment
        {
            Id = appointmentId,
            PatientId = patientId,
            AppointmentDate = GetFutureDate(),
            StartTime = new TimeOnly(11, 0),
            EndTime = new TimeOnly(11, 45),
            Purpose = "Updated prenatal consultation",
            Notes = "Rescheduled successfully",
            Status = "Scheduled"
        };

        var result = await service.UpdateAppointmentAsync(
            updatedAppointment);

        Assert.Equal(new TimeOnly(11, 0), result.StartTime);
        Assert.Equal(new TimeOnly(11, 30), result.EndTime);
        Assert.Equal(
            "Updated prenatal consultation",
            result.Purpose);

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAppointment =
            await verificationContext.Appointments.SingleAsync();

        Assert.Equal(new TimeOnly(11, 0), savedAppointment.StartTime);
        Assert.Equal(new TimeOnly(11, 30), savedAppointment.EndTime);
        Assert.NotNull(savedAppointment.UpdatedAtUtc);

        Assert.True(
            await verificationContext.AuditLogs.AnyAsync(
                audit => audit.EntityType == "Appointment" &&
                         audit.EntityId == appointmentId &&
                         audit.Action == "Updated"));
    }

    [Fact]
    public async Task UpdateAppointmentAsync_WhenScheduleIsUnchanged_PreservesExistingDuration()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase, "30");
        int patientId = await CreatePatientAsync(testDatabase);
        int appointmentId;
        var date = GetFutureDate();

        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            var appointment = CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                new TimeOnly(11, 15));
            appointment.AppointmentDate = date;
            dbContext.Appointments.Add(appointment);
            await dbContext.SaveChangesAsync();
            appointmentId = appointment.Id;
        }

        var updated = await service.UpdateAppointmentAsync(new Appointment
        {
            Id = appointmentId,
            PatientId = patientId,
            AppointmentDate = date,
            StartTime = new TimeOnly(10, 0),
            Purpose = "Updated details",
            Status = "Scheduled"
        });

        Assert.Equal(new TimeOnly(11, 15), updated.EndTime);
    }

    [Fact]
    public async Task ConcurrentConflictingCreates_CommitAtMostOneAppointment()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        DateOnly date = GetFutureDate();

        async Task<bool> TryCreateAsync(string purpose)
        {
            try
            {
                await service.CreateAppointmentAsync(new Appointment
                {
                    PatientId = patientId,
                    AppointmentDate = date,
                    StartTime = new TimeOnly(10, 0),
                    Purpose = purpose,
                    Status = "Scheduled"
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        bool[] results = await Task.WhenAll(
            TryCreateAsync("Concurrent A"),
            TryCreateAsync("Concurrent B"));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();
        int savedCount = await verificationContext.Appointments.CountAsync(
            appointment => appointment.AppointmentDate == date);

        Assert.Equal(1, results.Count(result => result));
        Assert.Equal(1, savedCount);
    }

    [Fact]
    public async Task AppointmentViewModel_DateRefreshClearsASelectionThatBecameUnavailable()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        var viewModel = new AppointmentViewModel(
            service,
            new PatientRepository(testDatabase.Factory),
            new PregnancyRepository(testDatabase.Factory));
        DateOnly date = GetFutureDate();

        await viewModel.RefreshAvailableStartTimesAsync(date);
        viewModel.SelectedStartTime = new TimeOnly(8, 0);
        await AddAppointmentAsync(testDatabase, CreateAppointment(
            patientId,
            new TimeOnly(8, 0),
            new TimeOnly(8, 30)));

        await viewModel.RefreshAvailableStartTimesAsync(date.AddDays(1));
        Assert.Equal(date.AddDays(1), viewModel.AppointmentDateForAvailability);
        Assert.Equal(new TimeOnly(8, 0), viewModel.SelectedStartTime);

        await viewModel.RefreshAvailableStartTimesAsync(date);
        Assert.Null(viewModel.SelectedStartTime);
    }

    [Fact]
    public async Task AppointmentViewModel_ShowsEmptyAndErrorAvailabilityStates()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);
        DateOnly date = GetFutureDate();
        var occupied = Enumerable.Range(0, 18)
            .Select(index => CreateAppointment(
                patientId,
                TimeOnly.FromTimeSpan(TimeSpan.FromHours(8) +
                                      TimeSpan.FromMinutes(index * 30)),
                TimeOnly.FromTimeSpan(TimeSpan.FromHours(8) +
                                      TimeSpan.FromMinutes((index + 1) * 30))))
            .ToArray();
        await using (var dbContext = await testDatabase.Factory.CreateDbContextAsync())
        {
            dbContext.Appointments.AddRange(occupied);
            await dbContext.SaveChangesAsync();
        }

        var viewModel = new AppointmentViewModel(
            service,
            new PatientRepository(testDatabase.Factory),
            new PregnancyRepository(testDatabase.Factory));

        await viewModel.RefreshAvailableStartTimesAsync(date);
        Assert.Empty(viewModel.AvailableStartTimes);
        Assert.Contains("No appointment times", viewModel.AvailabilityMessage);

        await viewModel.RefreshAvailableStartTimesAsync(default(DateOnly));
        Assert.Contains("Unable to load", viewModel.AvailabilityMessage);
    }

    [Fact]
    public async Task UpdateAppointmentAsync_WhenRescheduledIntoConflict_ThrowsInvalidOperationException()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        var service = await CreateServiceAsync(testDatabase);

        int patientId =
            await CreatePatientAsync(testDatabase);

        int firstAppointmentId;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            var firstAppointment = CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                new TimeOnly(10, 30));

            var secondAppointment = CreateAppointment(
                patientId,
                new TimeOnly(11, 0),
                new TimeOnly(11, 30));

            dbContext.Appointments.AddRange(
                firstAppointment,
                secondAppointment);

            await dbContext.SaveChangesAsync();

            firstAppointmentId = firstAppointment.Id;
        }

        var updatedAppointment = new Appointment
        {
            Id = firstAppointmentId,
            PatientId = patientId,
            AppointmentDate = GetFutureDate(),
            StartTime = new TimeOnly(11, 15),
            EndTime = new TimeOnly(11, 45),
            Purpose = "Rescheduled consultation",
            Status = "Scheduled"
        };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.UpdateAppointmentAsync(updatedAppointment));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        var savedAppointment =
            await verificationContext.Appointments
                .SingleAsync(a => a.Id == firstAppointmentId);

        Assert.Equal(new TimeOnly(10, 0), savedAppointment.StartTime);
        Assert.Equal(new TimeOnly(10, 30), savedAppointment.EndTime);
        Assert.Null(savedAppointment.UpdatedAtUtc);
    }




    [Fact]
    public async Task AddAsync_WhenLegacyAppointmentHasMissingEndTime_UsesConfiguredDurationForConflictDetection()
    {
        await using var testDatabase =
            await TestDatabase.CreateAsync();

        await CreateServiceAsync(testDatabase, "45");

        int patientId =
            await CreatePatientAsync(testDatabase);

        int staffId;

        await using (var dbContext =
            await testDatabase.Factory.CreateDbContextAsync())
        {
            staffId = await dbContext.StaffMembers
                .Select(staff => staff.Id)
                .SingleAsync();

            dbContext.Appointments.Add(CreateAppointment(
                patientId,
                new TimeOnly(10, 0),
                endTime: null));

            await dbContext.SaveChangesAsync();
        }

        var repository =
            new AppointmentRepository(testDatabase.Factory);

        var appointment = CreateAppointment(
            patientId,
            new TimeOnly(10, 30),
            new TimeOnly(11, 0));

        appointment.CreatedAtUtc = DateTime.UtcNow;

        var auditLog = new AuditLog
        {
            StaffId = staffId,
            Username = "appointment-test-user",
            Action = "Created",
            EntityType = "Appointment",
            Details = "Appointment scheduled."
        };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.AddAsync(
                appointment,
                auditLog,
                defaultAppointmentDurationMinutes: 45));

        await using var verificationContext =
            await testDatabase.Factory.CreateDbContextAsync();

        Assert.Single(
            await verificationContext.Appointments.ToListAsync());

        Assert.Empty(
            await verificationContext.AuditLogs
                .Where(audit => audit.EntityType == "Appointment")
                .ToListAsync());
    }

    [Fact]
    public async Task CreateAppointmentAsync_DefaultsAttendanceToNotRecorded()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var service = await CreateServiceAsync(testDatabase);
        int patientId = await CreatePatientAsync(testDatabase);

        Appointment created = await service.CreateAppointmentAsync(
            CreateAppointment(patientId, new TimeOnly(10, 0)));

        Assert.Equal(AppointmentAttendanceStatus.NotRecorded, created.AttendanceStatus);
        Assert.Equal("Scheduled", created.Status);
    }

    [Fact]
    public async Task MarkArrivedAsync_AllowsLateArrivalOnClinicAppointmentDate_AndAuditsStaff()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        DateTime nowUtc = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var service = await CreateServiceAsync(testDatabase, clockUtcNow: nowUtc);
        int patientId = await CreatePatientAsync(testDatabase);
        var regionalSettings = new RegionalSettingsService(
            new SystemSettingRepository(testDatabase.Factory));
        DateTime clinicNow = regionalSettings.ConvertUtcToLocal(nowUtc);
        DateOnly clinicDate = DateOnly.FromDateTime(clinicNow);
        var appointment = CreateAppointment(patientId, new TimeOnly(9, 0));
        appointment.AppointmentDate = clinicDate;
        appointment.StartTime = TimeOnly.FromDateTime(clinicNow).AddHours(-1);
        int appointmentId = await AddAppointmentAsync(testDatabase, appointment);

        await service.MarkAppointmentArrivedAsync(appointmentId);

        await using var verification = await testDatabase.Factory.CreateDbContextAsync();
        var saved = await verification.Appointments.SingleAsync(item => item.Id == appointmentId);
        int staffId = await verification.StaffMembers.Select(staff => staff.Id).SingleAsync();
        Assert.Equal(AppointmentAttendanceStatus.Arrived, saved.AttendanceStatus);
        Assert.Equal(nowUtc, saved.ArrivedAtUtc);
        Assert.Equal(staffId, saved.ArrivedByStaffId);
        Assert.Equal("Scheduled", saved.Status);

        var audit = await verification.AuditLogs.SingleAsync(item =>
            item.EntityType == "Appointment" && item.EntityId == appointmentId);
        Assert.Equal(staffId, audit.StaffId);
        Assert.Equal("appointment-test-user", audit.Username);
        Assert.Equal("Patient Arrived", audit.Action);
        Assert.Equal("Patient arrival recorded.", audit.Details);
        Assert.Equal(nowUtc, audit.OccurredAtUtc);
        var version = await verification.RecordVersions.SingleAsync(item =>
            item.EntityType == "Appointment" && item.EntityId == appointmentId);
        Assert.Contains("NotRecorded", version.PreviousValuesJson);
        Assert.Contains("Arrived", version.NewValuesJson);
    }

    [Fact]
    public async Task MarkArrivedAsync_RejectsDuplicateArrivalAndConcurrentDuplicate()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        DateTime nowUtc = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var service = await CreateServiceAsync(testDatabase, clockUtcNow: nowUtc);
        int patientId = await CreatePatientAsync(testDatabase);
        DateOnly date = DateOnly.FromDateTime(
            new RegionalSettingsService(new SystemSettingRepository(testDatabase.Factory))
                .ConvertUtcToLocal(nowUtc));
        var appointment = CreateAppointment(patientId, new TimeOnly(9, 0));
        appointment.AppointmentDate = date;
        int appointmentId = await AddAppointmentAsync(testDatabase, appointment);

        bool[] outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await service.MarkAppointmentArrivedAsync(appointmentId);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (Microsoft.Data.Sqlite.SqliteException exception)
                when (exception.SqliteErrorCode is 5 or 6)
            {
                return false;
            }
        }));

        Assert.Single(outcomes, succeeded => succeeded);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.MarkAppointmentArrivedAsync(appointmentId));
        await using var verification = await testDatabase.Factory.CreateDbContextAsync();
        Assert.Equal(AppointmentAttendanceStatus.Arrived,
            (await verification.Appointments.SingleAsync(item => item.Id == appointmentId))
                .AttendanceStatus);
        Assert.Single(await verification.AuditLogs.Where(item =>
            item.EntityType == "Appointment" && item.EntityId == appointmentId).ToListAsync());
        Assert.Single(await verification.RecordVersions.Where(item =>
            item.EntityType == "Appointment" && item.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task MarkArrivedAsync_RejectsAppointmentOutsideClinicLocalDate()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        DateTime nowUtc = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var service = await CreateServiceAsync(testDatabase, clockUtcNow: nowUtc);
        int patientId = await CreatePatientAsync(testDatabase);
        DateOnly date = DateOnly.FromDateTime(
            new RegionalSettingsService(new SystemSettingRepository(testDatabase.Factory))
                .ConvertUtcToLocal(nowUtc));
        var appointment = CreateAppointment(patientId, new TimeOnly(9, 0));
        appointment.AppointmentDate = date.AddDays(1);
        int appointmentId = await AddAppointmentAsync(testDatabase, appointment);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.MarkAppointmentArrivedAsync(appointmentId));
    }

    [Fact]
    public async Task AttendanceOperation_RejectsUnauthenticatedCaller()
    {
        await using var testDatabase = await TestDatabase.CreateAsync();
        var settings = new SystemSettingRepository(testDatabase.Factory);
        var session = new SessionService();
        var authorization = new AuthorizationService(
            session, new StaffRepository(testDatabase.Factory));
        var service = new AppointmentService(
            new AppointmentRepository(testDatabase.Factory),
            new PatientRepository(testDatabase.Factory),
            new PregnancyRepository(testDatabase.Factory),
            authorization,
            session,
            new RegionalSettingsService(settings),
            new SystemSettingService(settings, authorization, session));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.MarkAppointmentArrivedAsync(1));
    }

    private static async Task<int> AddAppointmentAsync(
        TestDatabase testDatabase,
        Appointment appointment)
    {
        await using var dbContext = await testDatabase.Factory.CreateDbContextAsync();
        dbContext.Appointments.Add(appointment);
        await dbContext.SaveChangesAsync();
        return appointment.Id;
    }






}
