using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Sessions;

namespace MaternityManagementSystem.Tests;

public sealed class AppointmentMissedDetectionServiceTests
{
    private sealed record Fixture(
        TestDatabase Database,
        int PatientId,
        int StaffId,
        string Username,
        string SecurityStamp) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Database.DisposeAsync();

        public async Task<int> AddAppointmentAsync(
            DateOnly date,
            string status = "Scheduled",
            AppointmentAttendanceStatus attendance = AppointmentAttendanceStatus.NotRecorded,
            bool archived = false,
            int scheduleRevision = 1,
            bool noShowDetectionEligible = true)
        {
            await using var db = await Database.Factory.CreateDbContextAsync();
            var appointment = new Appointment
            {
                PatientId = PatientId,
                AppointmentDate = date,
                StartTime = new TimeOnly(9, 0),
                Purpose = "Prenatal consultation",
                Status = status,
                AttendanceStatus = attendance,
                IsNoShowDetectionEligible = noShowDetectionEligible,
                IsArchived = archived,
                ArchivedAtUtc = archived ? DateTime.UtcNow : null,
                ScheduleRevision = scheduleRevision
            };
            db.Appointments.Add(appointment);
            await db.SaveChangesAsync();
            return appointment.Id;
        }

        public async Task<AppointmentMissedDetectionService> CreateDetectionServiceAsync(
            DateTime? clockUtcNow = null)
        {
            var settings = new SystemSettingRepository(Database.Factory);
            var regional = new RegionalSettingsService(settings);
            await regional.RefreshAsync();
            return new AppointmentMissedDetectionService(
                new AppointmentRepository(Database.Factory),
                regional,
                clockUtcNow.HasValue ? new FixedClock(clockUtcNow.Value) : null);
        }

        public async Task<AppointmentService> CreateAppointmentServiceAsync(
            DateTime clockUtcNow)
        {
            var settings = new SystemSettingRepository(Database.Factory);
            var session = new SessionService();
            session.StartSession(new UserSession(
                StaffId,
                Username,
                StaffRoles.Admin,
                SecurityStamp));
            var authorization = new AuthorizationService(
                session,
                new StaffRepository(Database.Factory));
            return new AppointmentService(
                new AppointmentRepository(Database.Factory),
                new PatientRepository(Database.Factory),
                new PregnancyRepository(Database.Factory),
                authorization,
                session,
                new RegionalSettingsService(settings),
                new SystemSettingService(settings, authorization, session),
                clock: new FixedClock(clockUtcNow));
        }
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    private static async Task<Fixture> CreateFixtureAsync()
    {
        TestDatabase database = await TestDatabase.CreateAsync();
        const string username = "missed-test-admin";
        int staffId;
        int patientId;
        string securityStamp;
        await using (var db = await database.Factory.CreateDbContextAsync())
        {
            var staff = new Staff
            {
                Username = username,
                NormalizedUsername = "MISSED-TEST-ADMIN",
                PasswordHash = "test-password-hash",
                Role = StaffRoles.Admin,
                IsActive = true
            };
            var patient = new Patient
            {
                PatientNumber = "MISSED-001",
                FirstName = "Test",
                LastName = "Patient"
            };
            db.StaffMembers.Add(staff);
            db.Patients.Add(patient);
            await db.SaveChangesAsync();
            staffId = staff.Id;
            patientId = patient.Id;
            securityStamp = staff.SecurityStamp;
        }

        return new Fixture(database, patientId, staffId, username, securityStamp);
    }

    [Fact]
    public async Task Detection_DoesNotMarkAppointmentOnClinicLocalAppointmentDate()
    {
        await using var fixture = await CreateFixtureAsync();
        DateTime beforeClinicMidnightUtc = new(2026, 12, 10, 15, 59, 0, DateTimeKind.Utc);
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 10));
        var service = await fixture.CreateDetectionServiceAsync();

        int count = await service.DetectMissedAppointmentsAsync(beforeClinicMidnightUtc);

        Assert.Equal(0, count);
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Equal("Scheduled", (await db.Appointments.SingleAsync()).Status);
        Assert.Empty(await db.AuditLogs.Where(log => log.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task Detection_UsesClinicCalendarMidnightAndMarksPreviousDate()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 10));
        var service = await fixture.CreateDetectionServiceAsync();
        DateTime beforeMidnightUtc = new(2026, 12, 10, 15, 59, 59, DateTimeKind.Utc);
        DateTime atClinicMidnightUtc = new(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);

        Assert.Equal(0, await service.DetectMissedAppointmentsAsync(beforeMidnightUtc));
        Assert.Equal(1, await service.DetectMissedAppointmentsAsync(atClinicMidnightUtc));

        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
        Assert.Equal("No-show", appointment.Status);
        Assert.Equal(atClinicMidnightUtc, appointment.NoShowDetectedAtUtc);
        var audit = await db.AuditLogs.SingleAsync(log => log.EntityId == appointmentId);
        Assert.Null(audit.StaffId);
        Assert.Equal("Goldi System", audit.Username);
        Assert.Equal("Automatic No-show Detection", audit.Action);
        Assert.Equal("Appointment", audit.EntityType);
        Assert.Equal(appointmentId, audit.EntityId);
        Assert.Equal(
            "Appointment automatically marked No-show because its clinic-local appointment date had passed without recorded arrival.",
            audit.Details);
        Assert.Equal(
            "No arrival was recorded by the following clinic-local calendar date.",
            audit.Reason);
        Assert.Equal(atClinicMidnightUtc, audit.OccurredAtUtc);
        var version = await db.RecordVersions.SingleAsync(item => item.EntityId == appointmentId);
        Assert.Contains("Scheduled", version.PreviousValuesJson);
        Assert.Contains("No-show", version.NewValuesJson);
        Assert.Contains("2026-12-10T16:00:00", version.NewValuesJson);
    }

    [Fact]
    public async Task Detection_CatchesUpAfterApplicationWasClosed()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 7));
        var service = await fixture.CreateDetectionServiceAsync();

        int count = await service.DetectMissedAppointmentsAsync(
            new DateTime(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc));

        Assert.Equal(1, count);
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Equal("No-show", (await db.Appointments.SingleAsync(item => item.Id == appointmentId)).Status);
    }

    [Fact]
    public async Task Detection_DoesNotMarkHistoricalOverdueScheduledAppointment()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(
            new DateOnly(2026, 12, 9),
            status: "Scheduled",
            noShowDetectionEligible: false);
        var service = await fixture.CreateDetectionServiceAsync();

        int count = await service.DetectMissedAppointmentsAsync(
            new DateTime(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, count);
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
        Assert.Equal("Scheduled", appointment.Status);
        Assert.False(appointment.IsNoShowDetectionEligible);
        Assert.Null(appointment.NoShowDetectedAtUtc);
        Assert.Empty(await db.AuditLogs.Where(log => log.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task Detection_DoesNotMarkHistoricalOverdueConfirmedAppointment()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(
            new DateOnly(2026, 12, 9),
            status: "Confirmed",
            noShowDetectionEligible: false);
        var service = await fixture.CreateDetectionServiceAsync();

        int count = await service.DetectMissedAppointmentsAsync(
            new DateTime(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, count);
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
        Assert.Equal("Confirmed", appointment.Status);
        Assert.False(appointment.IsNoShowDetectionEligible);
        Assert.Null(appointment.NoShowDetectedAtUtc);
        Assert.Empty(await db.AuditLogs.Where(log => log.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task Detection_MarksNewlyCreatedOverdueAppointmentEligibleThroughRepositoryCreatePath()
    {
        await using var fixture = await CreateFixtureAsync();
        var appointmentService = await fixture.CreateAppointmentServiceAsync(DateTime.UtcNow);
        var settings = new SystemSettingRepository(fixture.Database.Factory);
        var regionalSettings = new RegionalSettingsService(settings);
        await regionalSettings.RefreshAsync();
        DateTime nowUtc = DateTime.UtcNow;
        DateOnly clinicToday = DateOnly.FromDateTime(
            regionalSettings.ConvertUtcToLocal(nowUtc));

        Appointment created = await appointmentService.CreateAppointmentAsync(new Appointment
        {
            PatientId = fixture.PatientId,
            AppointmentDate = clinicToday.AddDays(3),
            StartTime = new TimeOnly(9, 0),
            Purpose = "Prenatal consultation"
        });
        Assert.True(created.IsNoShowDetectionEligible);

        await using (var db = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var saved = await db.Appointments.SingleAsync(item => item.Id == created.Id);
            saved.AppointmentDate = clinicToday.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var detection = await fixture.CreateDetectionServiceAsync();
        int count = await detection.DetectMissedAppointmentsAsync(nowUtc);

        Assert.Equal(1, count);
        await using var verification = await fixture.Database.Factory.CreateDbContextAsync();
        var detected = await verification.Appointments.SingleAsync(item => item.Id == created.Id);
        Assert.True(detected.IsNoShowDetectionEligible);
        Assert.Equal("No-show", detected.Status);
        Assert.Equal(1, await verification.AuditLogs.CountAsync(log => log.EntityId == created.Id
            && log.Action == "Automatic No-show Detection"));
    }

    [Fact]
    public async Task Detection_ExcludesArrivedCancelledArchivedCompletedAndExistingNoShow()
    {
        await using var fixture = await CreateFixtureAsync();
        DateOnly yesterday = new(2026, 12, 9);
        await fixture.AddAppointmentAsync(yesterday, attendance: AppointmentAttendanceStatus.Arrived);
        await fixture.AddAppointmentAsync(yesterday, status: "Cancelled");
        await fixture.AddAppointmentAsync(yesterday, status: "Completed");
        await fixture.AddAppointmentAsync(yesterday, archived: true);
        await fixture.AddAppointmentAsync(yesterday, status: "No-show");
        var service = await fixture.CreateDetectionServiceAsync();

        int count = await service.DetectMissedAppointmentsAsync(
            new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, count);
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task Detection_RechecksCurrentScheduleAndDoesNotRedetectNoShow()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 7));
        await using (var db = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
            appointment.AppointmentDate = new DateOnly(2026, 12, 11);
            appointment.ScheduleRevision++;
            await db.SaveChangesAsync();
        }
        var service = await fixture.CreateDetectionServiceAsync();
        DateTime nowUtc = new(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);

        Assert.Equal(0, await service.DetectMissedAppointmentsAsync(nowUtc));
        await using (var db = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
            appointment.AppointmentDate = new DateOnly(2026, 12, 10);
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await service.DetectMissedAppointmentsAsync(nowUtc));
        Assert.Equal(0, await service.DetectMissedAppointmentsAsync(nowUtc.AddMinutes(1)));
        await using var verify = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Single(await verify.AuditLogs.Where(log => log.EntityId == appointmentId).ToListAsync());
        Assert.Single(await verify.RecordVersions.Where(item => item.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task ConcurrentDetection_UpdatesAndAuditsAppointmentOnlyOnce()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 9));
        var first = await fixture.CreateDetectionServiceAsync();
        var second = await fixture.CreateDetectionServiceAsync();
        DateTime nowUtc = new(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);

        int[] counts = await Task.WhenAll(
            first.DetectMissedAppointmentsAsync(nowUtc),
            second.DetectMissedAppointmentsAsync(nowUtc));

        Assert.Equal(1, counts.Sum());
        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Equal("No-show", (await db.Appointments.SingleAsync(item => item.Id == appointmentId)).Status);
        Assert.Single(await db.AuditLogs.Where(log => log.EntityId == appointmentId).ToListAsync());
        Assert.Single(await db.RecordVersions.Where(item => item.EntityId == appointmentId).ToListAsync());
    }

    [Fact]
    public async Task NoShowCorrection_RequiresReasonAndPreservesAutomaticHistory()
    {
        await using var fixture = await CreateFixtureAsync();
        int appointmentId = await fixture.AddAppointmentAsync(new DateOnly(2026, 12, 9));
        var detection = await fixture.CreateDetectionServiceAsync();
        DateTime nowUtc = new(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);
        await detection.DetectMissedAppointmentsAsync(nowUtc);
        var service = await fixture.CreateAppointmentServiceAsync(nowUtc.AddHours(1));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CorrectNoShowToCompletedAsync(appointmentId, "  "));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAppointmentStatusAsync(appointmentId, "Completed"));
        Appointment edited = (await service.GetByIdAsync(appointmentId))!;
        edited.Status = "Completed";
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAppointmentAsync(edited));
        await service.CorrectNoShowToCompletedAsync(
            appointmentId,
            "Patient attended; status was entered incorrectly.");

        await using var db = await fixture.Database.Factory.CreateDbContextAsync();
        var appointment = await db.Appointments.SingleAsync(item => item.Id == appointmentId);
        Assert.Equal("Completed", appointment.Status);
        Assert.Equal(nowUtc, appointment.NoShowDetectedAtUtc);
        var audits = await db.AuditLogs.Where(log => log.EntityId == appointmentId)
            .OrderBy(log => log.OccurredAtUtc).ToListAsync();
        Assert.Equal(2, audits.Count);
        Assert.Equal("Automatic No-show Detection", audits[0].Action);
        Assert.Equal("No-show Corrected", audits[1].Action);
        Assert.Equal(fixture.StaffId, audits[1].StaffId);
        Assert.Equal("Patient attended; status was entered incorrectly.", audits[1].Reason);
        var versions = await db.RecordVersions.Where(item => item.EntityId == appointmentId)
            .OrderBy(item => item.ChangedAtUtc).ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Contains("No-show", versions[1].PreviousValuesJson);
        Assert.Contains("Completed", versions[1].NewValuesJson);
        Assert.Contains("Patient attended", versions[1].NewValuesJson);
    }
}
