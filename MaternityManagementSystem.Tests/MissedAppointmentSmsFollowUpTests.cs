using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class MissedAppointmentSmsFollowUpTests
{
    [Fact]
    public async Task Reconcile_CreatesThreeCalendarDayFollowUpsAtTenClinicLocal()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var reminders = await context.AppointmentSmsReminders
            .Where(row => row.AppointmentId == fixture.AppointmentId)
            .OrderBy(row => row.ReminderType)
            .ToListAsync();

        Assert.Equal(3, reminders.Count);
        Assert.Equal(
            new[]
            {
                AppointmentSmsReminderType.MissedFollowUp1,
                AppointmentSmsReminderType.MissedFollowUp2,
                AppointmentSmsReminderType.MissedFollowUp3
            }, reminders.Select(row => row.ReminderType));
        Assert.Equal(
            new[]
            {
                new DateTime(2026, 12, 10, 2, 0, 0, DateTimeKind.Unspecified),
                new DateTime(2026, 12, 12, 2, 0, 0, DateTimeKind.Unspecified),
                new DateTime(2026, 12, 16, 2, 0, 0, DateTimeKind.Unspecified)
            }, reminders.Select(row => row.ScheduledAtUtc));
        Assert.All(reminders, row => Assert.Equal(FollowUpFixture.DetectedAtUtc,
            AppointmentSmsReminderService.TreatAsUtc(row.NoShowDetectedAtUtcSnapshot!.Value)));
    }

    [Fact]
    public async Task RegularWorkerCycle_DetectsAndSchedulesFollowUpsIdempotently()
    {
        await using var fixture = await FollowUpFixture.CreateAsync(
            hasAutomaticDetection: false);
        DateTime cycleNowUtc = new(2026, 12, 12, 1, 1, 0, DateTimeKind.Utc);
        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await context.Appointments.SingleAsync();
            appointment.Status = "Scheduled";
            appointment.AppointmentDate = new DateOnly(2026, 12, 11);
            appointment.IsNoShowDetectionEligible = true;
            await context.SaveChangesAsync();
        }

        var detectionService = new AppointmentMissedDetectionService(
            new AppointmentRepository(fixture.Database.Factory),
            fixture.RegionalSettings,
            new FixedClock(cycleNowUtc));
        var schedulingService = fixture.CreateService(cycleNowUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(UniSmsOutcome.Accepted));
        var dispatchService = fixture.CreateDispatcher(schedulingService, client);

        // This is the same per-cycle operation invoked by the minute worker;
        // call it twice to cover repeated polling without an app restart.
        await AppointmentSmsReminderWorker.RunMissedAppointmentCycleAsync(
            detectionService,
            schedulingService,
            dispatchService,
            cycleNowUtc);
        List<int> firstIds;
        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await context.Appointments.SingleAsync();
            Assert.Equal("No-show", appointment.Status);
            Assert.Equal(cycleNowUtc, appointment.NoShowDetectedAtUtc);

            var reminders = await context.AppointmentSmsReminders
                .Where(row => row.AppointmentId == fixture.AppointmentId)
                .OrderBy(row => row.ReminderType)
                .ToListAsync();
            Assert.Equal(3, reminders.Count);
            Assert.All(reminders, reminder =>
                Assert.Equal(AppointmentSmsReminderStatus.Pending, reminder.Status));
            Assert.Equal(
                new DateTime(2026, 12, 13, 2, 0, 0, DateTimeKind.Unspecified),
                reminders[0].ScheduledAtUtc);
            firstIds = reminders.Select(reminder => reminder.Id).ToList();
        }

        await AppointmentSmsReminderWorker.RunMissedAppointmentCycleAsync(
            detectionService,
            schedulingService,
            dispatchService,
            cycleNowUtc.AddMinutes(1));

        await using var verification = await fixture.Database.Factory.CreateDbContextAsync();
        var repeated = await verification.AppointmentSmsReminders
            .Where(row => row.AppointmentId == fixture.AppointmentId)
            .OrderBy(row => row.ReminderType)
            .ToListAsync();
        Assert.Equal(firstIds, repeated.Select(reminder => reminder.Id));
        Assert.Equal(3, repeated.Count);
        Assert.Equal(0, client.SendCount);
    }

    [Theory]
    [InlineData(false, "09123456789", true)]
    [InlineData(true, "invalid", true)]
    [InlineData(true, "09123456789", true)]
    public async Task Reconcile_RequiresAutomaticNoShowConsentAndValidPhone(
        bool consent,
        string phone,
        bool hasAutomaticDetection)
    {
        await using var fixture = await FollowUpFixture.CreateAsync(
            consent: consent, phone: phone, hasAutomaticDetection: hasAutomaticDetection);

        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var rows = await context.AppointmentSmsReminders.ToListAsync();
        if (!hasAutomaticDetection)
        {
            Assert.Empty(rows);
        }
        else if (!consent || phone == "invalid")
        {
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row => Assert.Equal(AppointmentSmsReminderStatus.Skipped, row.Status));
        }
        else
        {
            Assert.All(rows, row => Assert.Equal(AppointmentSmsReminderStatus.Pending, row.Status));
        }
    }

    [Fact]
    public async Task Reconcile_ExistingSequenceIsIdempotentAndNeverRestartsAfterCorrection()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);

        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await context.Appointments.SingleAsync();
            appointment.Status = "Completed";
            await context.SaveChangesAsync();
        }

        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc.AddHours(1));
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc.AddHours(2));

        await using var verification = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Equal(3, await verification.AppointmentSmsReminders.CountAsync());
        Assert.All(await verification.AppointmentSmsReminders.ToListAsync(), row =>
            Assert.Equal(AppointmentSmsReminderStatus.Skipped, row.Status));
    }

    [Theory]
    [InlineData("consent")]
    [InlineData("phone")]
    [InlineData("archive")]
    [InlineData("reschedule")]
    [InlineData("cancel")]
    [InlineData("arrived")]
    public async Task Reconcile_SuppressesPendingSequenceAfterEligibilityChanges(string change)
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);

        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var appointment = await context.Appointments.Include(item => item.Patient).SingleAsync();
            switch (change)
            {
                case "consent":
                    appointment.Patient.HasSmsReminderConsent = false;
                    appointment.Patient.SmsReminderConsentGeneration++;
                    break;
                case "phone":
                    appointment.Patient.ContactNumber = "invalid";
                    break;
                case "archive":
                    appointment.IsArchived = true;
                    break;
                case "reschedule":
                    appointment.ScheduleRevision++;
                    appointment.AppointmentDate = appointment.AppointmentDate.AddDays(2);
                    break;
                case "cancel":
                    appointment.Status = "Cancelled";
                    break;
                case "arrived":
                    appointment.AttendanceStatus = AppointmentAttendanceStatus.Arrived;
                    break;
            }
            await context.SaveChangesAsync();
        }

        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc.AddHours(1));

        await using var verify = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.All(await verify.AppointmentSmsReminders.ToListAsync(), row =>
            Assert.Equal(AppointmentSmsReminderStatus.Skipped, row.Status));
    }

    [Fact]
    public async Task ConditionalClaims_OnlyOneWorkerCanClaimFollowUp()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        int reminderId;
        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            reminderId = await context.AppointmentSmsReminders
                .Where(row => row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1)
                .Select(row => row.Id)
                .SingleAsync();
        }

        DateTime sendAt = new(2026, 12, 10, 2, 1, 0, DateTimeKind.Utc);
        var first = new AppointmentSmsReminderRepository(fixture.Database.Factory);
        var second = new AppointmentSmsReminderRepository(fixture.Database.Factory);
        bool[] claims = await Task.WhenAll(
            first.TryClaimPendingReminderAsync(reminderId, sendAt, new DateOnly(2026, 12, 10), new TimeOnly(10, 1)),
            second.TryClaimPendingReminderAsync(reminderId, sendAt, new DateOnly(2026, 12, 10), new TimeOnly(10, 1)));

        Assert.Single(claims, claim => claim);
    }

    [Fact]
    public async Task StaleCandidate_ExpiredBeforeClaimIsNotClaimedOrDispatched()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        var runningService = fixture.CreateService(FollowUpFixture.DetectedAtUtc);
        await runningService.ReconcileAppointmentAsync(
            fixture.AppointmentId,
            FollowUpFixture.NowUtc);

        DateTime scheduledAtUtc = new(2026, 12, 10, 2, 0, 0, DateTimeKind.Utc);
        List<AppointmentSmsReminder> reconciledCandidates =
            await runningService.GetEligiblePendingDueAsync(scheduledAtUtc);
        AppointmentSmsReminder staleCandidate = Assert.Single(
            reconciledCandidates,
            row => row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1);

        DateTime restartedAtUtc = scheduledAtUtc.AddMinutes(10);
        bool claimed = await new AppointmentSmsReminderRepository(fixture.Database.Factory)
            .TryClaimPendingReminderAsync(
                staleCandidate.Id,
                restartedAtUtc,
                new DateOnly(2026, 12, 10),
                new TimeOnly(10, 10),
                applicationStartedAtUtc: restartedAtUtc);

        Assert.False(claimed);

        var restartedService = fixture.CreateService(restartedAtUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(UniSmsOutcome.Accepted));
        var dispatcher = fixture.CreateDispatcher(restartedService, client);
        Assert.Equal(0, await dispatcher.DispatchDueRemindersAsync(restartedAtUtc));
        Assert.Equal(0, client.SendCount);

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var expired = await context.AppointmentSmsReminders.SingleAsync(row =>
            row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1);
        Assert.Equal(AppointmentSmsReminderStatus.Skipped, expired.Status);
        Assert.Equal("followup_expired", expired.SanitizedOutcomeCode);
    }

    [Fact]
    public async Task UnknownProviderOutcome_IsManualReviewAndNeverRetried()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(
            UniSmsOutcome.Unknown,
            ProviderStatus: "pending",
            FailureCode: "network_error"));
        var repository = new AppointmentSmsReminderRepository(fixture.Database.Factory);
        var dispatcher = new AppointmentSmsReminderDispatchService(
            fixture.Service,
            repository,
            fixture.Settings,
            client);
        DateTime sendAt = new(2026, 12, 10, 2, 1, 0, DateTimeKind.Utc);

        Assert.Equal(1, await dispatcher.DispatchDueRemindersAsync(sendAt));
        Assert.Equal(0, await dispatcher.DispatchDueRemindersAsync(sendAt.AddMinutes(1)));
        Assert.Equal(1, client.SendCount);

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var first = await context.AppointmentSmsReminders.SingleAsync(
            row => row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1);
        Assert.Equal(AppointmentSmsReminderStatus.Unknown, first.Status);
        Assert.Equal("network_error", first.SanitizedOutcomeCode);
        Assert.Equal("pending", first.ProviderStatus);
    }

    [Fact]
    public async Task DueFollowUp_DispatchesNormally()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(UniSmsOutcome.Accepted));
        var dispatcher = fixture.CreateDispatcher(fixture.Service, client);
        DateTime dueAtUtc = new(2026, 12, 10, 2, 0, 0, DateTimeKind.Utc);

        Assert.Equal(1, await dispatcher.DispatchDueRemindersAsync(dueAtUtc));
        Assert.Equal(1, client.SendCount);
    }

    [Fact]
    public async Task ConcurrentReconciliation_CreatesOneSequence()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        var other = fixture.CreateService();
        await Task.WhenAll(
            fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc),
            other.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc));

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        Assert.Equal(3, await context.AppointmentSmsReminders.CountAsync());
    }

    [Fact]
    public async Task Restart_ExpiresOverdueFollowUpAndKeepsLaterDatesPending()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        DateTime reopenedAtUtc = new(2026, 12, 10, 2, 10, 0, DateTimeKind.Utc);
        var restartedService = fixture.CreateService(reopenedAtUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(UniSmsOutcome.Accepted));
        var dispatcher = fixture.CreateDispatcher(restartedService, client);

        Assert.Equal(0, await dispatcher.DispatchDueRemindersAsync(reopenedAtUtc));
        Assert.Equal(0, client.SendCount);

        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var rows = await context.AppointmentSmsReminders.OrderBy(row => row.ReminderType).ToListAsync();
        Assert.Equal(AppointmentSmsReminderStatus.Skipped,
            rows.Single(row => row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1).Status);
        Assert.Equal("followup_expired", rows.Single(row =>
            row.ReminderType == AppointmentSmsReminderType.MissedFollowUp1).SanitizedOutcomeCode);
        Assert.All(rows.Where(row => row.ReminderType != AppointmentSmsReminderType.MissedFollowUp1), row =>
            Assert.Equal(AppointmentSmsReminderStatus.Pending, row.Status));
    }

    [Fact]
    public async Task Restart_AfterAllFollowUpDatesExpiresAllWithoutSendingInBurst()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        DateTime reopenedAtUtc = new(2026, 12, 17, 2, 10, 0, DateTimeKind.Utc);
        var restartedService = fixture.CreateService(reopenedAtUtc);
        var client = new RecordingUniSmsClient(new UniSmsApiResult(UniSmsOutcome.Accepted));
        var dispatcher = fixture.CreateDispatcher(restartedService, client);

        Assert.Equal(0, await dispatcher.DispatchDueRemindersAsync(reopenedAtUtc));
        Assert.Equal(0, client.SendCount);
        await using var context = await fixture.Database.Factory.CreateDbContextAsync();
        var rows = await context.AppointmentSmsReminders.ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(AppointmentSmsReminderStatus.Skipped, row.Status);
            Assert.Equal("followup_expired", row.SanitizedOutcomeCode);
        });
    }

    [Fact]
    public async Task InterruptedSending_IsRecoveredAsManualReviewWithoutClearingAttempt()
    {
        await using var fixture = await FollowUpFixture.CreateAsync();
        await fixture.Service.ReconcileAppointmentAsync(fixture.AppointmentId, FollowUpFixture.NowUtc);
        DateTime attemptAtUtc = new(2026, 12, 10, 2, 1, 0, DateTimeKind.Utc);
        int id;
        await using (var context = await fixture.Database.Factory.CreateDbContextAsync())
        {
            var row = await context.AppointmentSmsReminders.SingleAsync(
                item => item.ReminderType == AppointmentSmsReminderType.MissedFollowUp1);
            row.Status = AppointmentSmsReminderStatus.Sending;
            row.AttemptStartedAtUtc = attemptAtUtc;
            id = row.Id;
            await context.SaveChangesAsync();
        }

        await new AppointmentSmsReminderRepository(fixture.Database.Factory)
            .RecoverInterruptedSendingAsUnknownAsync(attemptAtUtc.AddMinutes(1));

        await using var verify = await fixture.Database.Factory.CreateDbContextAsync();
        var recovered = await verify.AppointmentSmsReminders.SingleAsync(row => row.Id == id);
        Assert.Equal(AppointmentSmsReminderStatus.Unknown, recovered.Status);
        Assert.Equal(attemptAtUtc, AppointmentSmsReminderService.TreatAsUtc(recovered.AttemptStartedAtUtc!.Value));
        Assert.Equal("process_interrupted_outcome_unknown", recovered.SanitizedOutcomeCode);
    }

    [Fact]
    public void MonitoringLabelsUnknownAsManualReviewAndShowsSequenceType()
    {
        var record = new AppointmentSmsReminderMonitoringRecord(
            1, "A", "B", null, new DateOnly(2026, 12, 9), new TimeOnly(9, 0),
            AppointmentSmsReminderType.MissedFollowUp2,
            AppointmentSmsReminderStatus.Unknown,
            "outcome_unknown", "pending", DateTime.UtcNow, DateTime.UtcNow,
            DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow);

        Assert.Equal("Unknown — manual review", record.StatusDisplay);
        Assert.Equal("Missed follow-up 2", record.ReminderTypeDisplay);
    }

    private sealed class FollowUpFixture : IAsyncDisposable
    {
        public static readonly DateTime DetectedAtUtc =
            new(2026, 12, 9, 1, 0, 0, DateTimeKind.Utc);
        public static readonly DateTime NowUtc = DetectedAtUtc.AddMinutes(1);

        private readonly SystemSettingRepository _settings;
        public SystemSettingRepository Settings => _settings;
        public TestDatabase Database { get; }
        public int AppointmentId { get; }
        public AppointmentSmsReminderService Service { get; }
        public RegionalSettingsService RegionalSettings { get; }

        private FollowUpFixture(
            TestDatabase database,
            int appointmentId,
            SystemSettingRepository settings,
            RegionalSettingsService regionalSettings)
        {
            Database = database;
            AppointmentId = appointmentId;
            _settings = settings;
            RegionalSettings = regionalSettings;
            Service = new AppointmentSmsReminderService(
                new AppointmentSmsReminderRepository(database.Factory),
                settings,
                regionalSettings,
                DetectedAtUtc);
        }

        public AppointmentSmsReminderService CreateService(DateTime? applicationStartedAtUtc = null) => new(
            new AppointmentSmsReminderRepository(Database.Factory), _settings,
            RegionalSettings, applicationStartedAtUtc ?? DetectedAtUtc);

        public AppointmentSmsReminderDispatchService CreateDispatcher(
            AppointmentSmsReminderService service,
            IUniSmsClient client)
        {
            var repository = new AppointmentSmsReminderRepository(Database.Factory);
            return new AppointmentSmsReminderDispatchService(
                service, repository, _settings, client);
        }

        public static async Task<FollowUpFixture> CreateAsync(
            bool consent = true,
            string phone = "09123456789",
            bool hasAutomaticDetection = true)
        {
            var database = await TestDatabase.CreateAsync();
            await using var context = await database.Factory.CreateDbContextAsync();
            var patient = new Patient
            {
                PatientNumber = $"FUP-{Guid.NewGuid():N}"[..12],
                FirstName = "Test",
                LastName = "Patient",
                ContactNumber = phone,
                HasSmsReminderConsent = consent,
                SmsReminderConsentGeneration = consent ? 2 : 1
            };
            var appointment = new Appointment
            {
                Patient = patient,
                AppointmentDate = new DateOnly(2026, 12, 8),
                StartTime = new TimeOnly(9, 0),
                Purpose = "Appointment",
                Status = "No-show",
                ScheduleRevision = 1,
                NoShowDetectedAtUtc = hasAutomaticDetection ? DetectedAtUtc : null
            };
            context.Appointments.Add(appointment);
            await context.SaveChangesAsync();

            var settings = new SystemSettingRepository(database.Factory);
            await using (var settingsContext = await database.Factory.CreateDbContextAsync())
            {
                settingsContext.SystemSettings.Add(new SystemSetting
                {
                    Key = SystemSettingKeys.Regional.TimeZone,
                    Value = "Singapore Standard Time"
                });
                settingsContext.SystemSettings.AddRange(
                    new SystemSetting
                    {
                        Key = SystemSettingKeys.Notifications.SmsEnabled,
                        Value = "true"
                    },
                    new SystemSetting
                    {
                        Key = SystemSettingKeys.Notifications.AppointmentReminders,
                        Value = "true"
                    },
                    new SystemSetting
                    {
                        Key = SystemSettingKeys.Clinic.Name,
                        Value = "Goldi Clinic"
                    });
                await settingsContext.SaveChangesAsync();
            }
            var regional = new RegionalSettingsService(settings);
            await regional.RefreshAsync();
            return new FollowUpFixture(database, appointment.Id, settings, regional);
        }

        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    private sealed class RecordingUniSmsClient(UniSmsApiResult result) : IUniSmsClient
    {
        public int SendCount { get; private set; }

        public Task<UniSmsSendResult> SendTestSmsAsync(
            string recipient, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UniSmsSendResult("test"));

        public Task<UniSmsApiResult> SendAppointmentReminderAsync(
            string recipient,
            string content,
            CancellationToken cancellationToken = default,
            Action? requestStarting = null)
        {
            SendCount++;
            requestStarting?.Invoke();
            Assert.DoesNotContain("pregnan", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("diagnos", content, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("missed", content, StringComparison.OrdinalIgnoreCase);
            return Task.FromResult(result);
        }

        public Task<UniSmsApiResult> GetDeliveryStatusAsync(
            string referenceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UniSmsApiResult(UniSmsOutcome.Unknown));
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}

