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

/// <summary>
/// Shared theme-aware colors for meaningful dashboard and status indicators.
/// General surfaces and navigation remain neutral in the theme dictionaries.
/// </summary>
public static class AccentColorCatalog
{
    public static readonly Color PatientMetricLight = Color.FromRgb(21, 101, 192);
    public static readonly Color PatientMetricDark = Color.FromRgb(100, 181, 246);
    public static readonly Color ActivePregnancyMetricLight = Color.FromRgb(0, 121, 107);
    public static readonly Color ActivePregnancyMetricDark = Color.FromRgb(77, 182, 172);
    public static readonly Color AppointmentMetricLight = Color.FromRgb(180, 83, 9);
    public static readonly Color AppointmentMetricDark = Color.FromRgb(255, 183, 77);
    public static readonly Color PrenatalVisitMetricLight = Color.FromRgb(46, 125, 50);
    public static readonly Color PrenatalVisitMetricDark = Color.FromRgb(129, 199, 132);

    public static readonly Color PatientChartLight = PatientMetricLight;
    public static readonly Color PatientChartDark = PatientMetricDark;
    public static readonly Color PrenatalChartLight = Color.FromRgb(0, 105, 92);
    public static readonly Color PrenatalChartDark = Color.FromRgb(77, 182, 172);

    public static readonly Color AppointmentScheduledLight = Color.FromRgb(180, 83, 9);
    public static readonly Color AppointmentScheduledDark = Color.FromRgb(255, 183, 77);
    public static readonly Color AppointmentConfirmedLight = Color.FromRgb(21, 101, 192);
    public static readonly Color AppointmentConfirmedDark = Color.FromRgb(100, 181, 246);
    public static readonly Color AppointmentCompletedLight = Color.FromRgb(46, 125, 50);
    public static readonly Color AppointmentCompletedDark = Color.FromRgb(129, 199, 132);
    public static readonly Color AppointmentCancelledLight = Color.FromRgb(198, 40, 40);
    public static readonly Color AppointmentCancelledDark = Color.FromRgb(239, 83, 80);
    public static readonly Color AppointmentNoShowLight = Color.FromRgb(97, 97, 97);
    public static readonly Color AppointmentNoShowDark = Color.FromRgb(189, 189, 189);

    public static readonly Color SuccessLight = Color.FromRgb(46, 125, 50);
    public static readonly Color SuccessDark = Color.FromRgb(129, 199, 132);
    public static readonly Color WarningLight = Color.FromRgb(180, 83, 9);
    public static readonly Color WarningDark = Color.FromRgb(255, 183, 77);
    public static readonly Color ErrorLight = Color.FromRgb(198, 40, 40);
    public static readonly Color ErrorDark = Color.FromRgb(239, 83, 80);
    public static readonly Color PendingLight = Color.FromRgb(180, 83, 9);
    public static readonly Color PendingDark = Color.FromRgb(255, 183, 77);
    public static readonly Color InactiveLight = Color.FromRgb(97, 97, 97);
    public static readonly Color InactiveDark = Color.FromRgb(189, 189, 189);

    public static readonly Color ChartLabelLight = Color.FromRgb(102, 102, 102);
    public static readonly Color ChartLabelDark = Color.FromRgb(163, 163, 163);
    public static readonly Color ChartGridLight = Color.FromRgb(224, 224, 224);
    public static readonly Color ChartGridDark = Color.FromRgb(48, 48, 48);
    public static readonly Color ChartPrimaryLabelLight = Color.FromRgb(31, 41, 55);
    public static readonly Color ChartPrimaryLabelDark = Color.FromRgb(255, 255, 255);
    public static readonly Color ChartSurfaceLight = Color.FromRgb(255, 255, 255);
    public static readonly Color ChartSurfaceDark = Color.FromRgb(20, 20, 20);

    public static Color GetColor(AccentColorRole role, EffectiveTheme theme)
    {
        bool isDark = theme switch
        {
            EffectiveTheme.Light => false,
            EffectiveTheme.Dark => true,
            _ => throw new ArgumentOutOfRangeException(nameof(theme))
        };

        return role switch
        {
            AccentColorRole.PatientMetric => isDark ? PatientMetricDark : PatientMetricLight,
            AccentColorRole.ActivePregnancyMetric => isDark ? ActivePregnancyMetricDark : ActivePregnancyMetricLight,
            AccentColorRole.AppointmentMetric => isDark ? AppointmentMetricDark : AppointmentMetricLight,
            AccentColorRole.PrenatalVisitMetric => isDark ? PrenatalVisitMetricDark : PrenatalVisitMetricLight,
            AccentColorRole.PatientChart => isDark ? PatientChartDark : PatientChartLight,
            AccentColorRole.PrenatalChart => isDark ? PrenatalChartDark : PrenatalChartLight,
            AccentColorRole.AppointmentScheduled => isDark ? AppointmentScheduledDark : AppointmentScheduledLight,
            AccentColorRole.AppointmentConfirmed => isDark ? AppointmentConfirmedDark : AppointmentConfirmedLight,
            AccentColorRole.AppointmentCompleted => isDark ? AppointmentCompletedDark : AppointmentCompletedLight,
            AccentColorRole.AppointmentCancelled => isDark ? AppointmentCancelledDark : AppointmentCancelledLight,
            AccentColorRole.AppointmentNoShow => isDark ? AppointmentNoShowDark : AppointmentNoShowLight,
            AccentColorRole.Success => isDark ? SuccessDark : SuccessLight,
            AccentColorRole.Warning => isDark ? WarningDark : WarningLight,
            AccentColorRole.Error => isDark ? ErrorDark : ErrorLight,
            AccentColorRole.Pending => isDark ? PendingDark : PendingLight,
            AccentColorRole.Inactive => isDark ? InactiveDark : InactiveLight,
            AccentColorRole.ChartLabel => isDark ? ChartLabelDark : ChartLabelLight,
            AccentColorRole.ChartGrid => isDark ? ChartGridDark : ChartGridLight,
            AccentColorRole.ChartPrimaryLabel => isDark ? ChartPrimaryLabelDark : ChartPrimaryLabelLight,
            AccentColorRole.ChartSurface => isDark ? ChartSurfaceDark : ChartSurfaceLight,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }
}
