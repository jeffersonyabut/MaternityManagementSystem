using MaternityManagementSystem.Repositories;

namespace MaternityManagementSystem.Services;

/// <summary>Marks eligible past appointments as No-show using the clinic calendar date.</summary>
public sealed class AppointmentMissedDetectionService
{
    private readonly AppointmentRepository _appointmentRepository;
    private readonly RegionalSettingsService _regionalSettingsService;
    private readonly IClock _clock;

    public AppointmentMissedDetectionService(
        AppointmentRepository appointmentRepository,
        RegionalSettingsService regionalSettingsService,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(appointmentRepository);
        ArgumentNullException.ThrowIfNull(regionalSettingsService);

        _appointmentRepository = appointmentRepository;
        _regionalSettingsService = regionalSettingsService;
        _clock = clock ?? new SystemClock();
    }

    public Task<int> DetectMissedAppointmentsAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTime utcNow = nowUtc ?? _clock.UtcNow;
        if (utcNow.Kind == DateTimeKind.Local)
        {
            utcNow = utcNow.ToUniversalTime();
        }
        else if (utcNow.Kind == DateTimeKind.Unspecified)
        {
            utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        }

        DateOnly clinicToday = DateOnly.FromDateTime(
            _regionalSettingsService.ConvertUtcToLocal(utcNow));
        return _appointmentRepository.MarkPastEligibleAppointmentsNoShowAsync(
            clinicToday,
            utcNow,
            cancellationToken);
    }
}
