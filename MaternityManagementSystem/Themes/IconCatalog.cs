using MaterialDesignThemes.Wpf;

namespace MaternityManagementSystem.Themes;

/// <summary>
/// Semantic PackIcon mappings and standard sizes for the application shell
/// and dashboard. Values are from MaterialDesignInXamlToolkit 5.4.0.
/// </summary>
public static class IconCatalog
{
    public const double NavigationSize = 20;
    public const double DashboardMetricSize = 18;
    public const double ActionSize = 20;
    public const double CompactInlineSize = 16;

    public static PackIconKind Dashboard => PackIconKind.ViewDashboard;
    public static PackIconKind Patients => PackIconKind.AccountMultiple;
    public static PackIconKind Pregnancy => PackIconKind.PregnantWoman;
    public static PackIconKind Appointments => PackIconKind.CalendarMonth;
    public static PackIconKind PrenatalVisits => PackIconKind.Stethoscope;
    public static PackIconKind LaboratoryResults => PackIconKind.Flask;
    public static PackIconKind Reports => PackIconKind.ChartBox;
    public static PackIconKind StaffManagement => PackIconKind.AccountCog;
    public static PackIconKind AuditLog => PackIconKind.ClipboardText;
    public static PackIconKind SmsReminderMonitoring => PackIconKind.MessageText;
    public static PackIconKind SystemSettings => PackIconKind.Cog;
    public static PackIconKind SignOut => PackIconKind.Logout;
    public static PackIconKind ThemeLight => PackIconKind.WeatherSunny;
    public static PackIconKind ThemeDark => PackIconKind.WeatherNight;
    public static PackIconKind ThemeSystem => PackIconKind.Monitor;
}
