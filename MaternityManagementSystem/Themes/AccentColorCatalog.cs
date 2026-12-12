using System.Windows.Media;

namespace MaternityManagementSystem.Themes;

public enum AccentColorRole
{
    PatientMetric,
    ActivePregnancyMetric,
    AppointmentMetric,
    PrenatalVisitMetric,
    PatientChart,
    PrenatalChart,
    AppointmentScheduled,
    AppointmentConfirmed,
    AppointmentCompleted,
    AppointmentCancelled,
    AppointmentNoShow,
    Success,
    Warning,
    Error,
    Pending,
    Inactive,
    ChartLabel,
    ChartGrid,
    ChartPrimaryLabel,
    ChartSurface
}

/// <summary>Stable semantic colors used by metrics, statuses, and charts.</summary>
public static class AccentColorCatalog
{
    public static readonly Color PatientMetric = Color.FromRgb(21, 101, 192);
    public static readonly Color ActivePregnancyMetric = Color.FromRgb(0, 121, 107);
    public static readonly Color AppointmentMetric = Color.FromRgb(180, 83, 9);
    public static readonly Color PrenatalVisitMetric = Color.FromRgb(46, 125, 50);
    public static readonly Color PatientChart = PatientMetric;
    public static readonly Color PrenatalChart = Color.FromRgb(0, 105, 92);
    public static readonly Color AppointmentScheduled = Color.FromRgb(180, 83, 9);
    public static readonly Color AppointmentConfirmed = Color.FromRgb(21, 101, 192);
    public static readonly Color AppointmentCompleted = Color.FromRgb(46, 125, 50);
    public static readonly Color AppointmentCancelled = Color.FromRgb(198, 40, 40);
    public static readonly Color AppointmentNoShow = Color.FromRgb(97, 97, 97);
    public static readonly Color Success = Color.FromRgb(46, 125, 50);
    public static readonly Color Warning = Color.FromRgb(180, 83, 9);
    public static readonly Color Error = Color.FromRgb(198, 40, 40);
    public static readonly Color Pending = Color.FromRgb(180, 83, 9);
    public static readonly Color Inactive = Color.FromRgb(97, 97, 97);
    public static readonly Color ChartLabel = Color.FromRgb(102, 102, 102);
    public static readonly Color ChartGrid = Color.FromRgb(224, 224, 224);
    public static readonly Color ChartPrimaryLabel = Color.FromRgb(31, 41, 55);
    public static readonly Color ChartSurface = Color.FromRgb(255, 255, 255);

    public static Color GetColor(AccentColorRole role, EffectiveTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));

        if (theme == EffectiveTheme.Dark && role is AccentColorRole.ChartLabel or
            AccentColorRole.ChartGrid or AccentColorRole.ChartPrimaryLabel or
            AccentColorRole.ChartSurface)
        {
            return role switch
            {
                AccentColorRole.ChartLabel => Color.FromRgb(163, 163, 163),
                AccentColorRole.ChartGrid => Color.FromRgb(51, 51, 51),
                AccentColorRole.ChartPrimaryLabel => Color.FromRgb(245, 245, 245),
                AccentColorRole.ChartSurface => Color.FromRgb(30, 30, 30),
                _ => throw new ArgumentOutOfRangeException(nameof(role))
            };
        }

        return role switch
        {
            AccentColorRole.PatientMetric => PatientMetric,
            AccentColorRole.ActivePregnancyMetric => ActivePregnancyMetric,
            AccentColorRole.AppointmentMetric => AppointmentMetric,
            AccentColorRole.PrenatalVisitMetric => PrenatalVisitMetric,
            AccentColorRole.PatientChart => PatientChart,
            AccentColorRole.PrenatalChart => PrenatalChart,
            AccentColorRole.AppointmentScheduled => AppointmentScheduled,
            AccentColorRole.AppointmentConfirmed => AppointmentConfirmed,
            AccentColorRole.AppointmentCompleted => AppointmentCompleted,
            AccentColorRole.AppointmentCancelled => AppointmentCancelled,
            AccentColorRole.AppointmentNoShow => AppointmentNoShow,
            AccentColorRole.Success => Success,
            AccentColorRole.Warning => Warning,
            AccentColorRole.Error => Error,
            AccentColorRole.Pending => Pending,
            AccentColorRole.Inactive => Inactive,
            AccentColorRole.ChartLabel => ChartLabel,
            AccentColorRole.ChartGrid => ChartGrid,
            AccentColorRole.ChartPrimaryLabel => ChartPrimaryLabel,
            AccentColorRole.ChartSurface => ChartSurface,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }
}
