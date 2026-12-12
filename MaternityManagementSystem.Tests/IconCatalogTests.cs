using MaterialDesignThemes.Wpf;
using MaternityManagementSystem.Themes;

namespace MaternityManagementSystem.Tests;

public sealed class IconCatalogTests
{
    [Fact]
    public void Catalog_MapsExistingConceptsToSupportedToolkitIcons()
    {
        PackIconKind[] catalogIcons =
        [
            IconCatalog.Dashboard,
            IconCatalog.Patients,
            IconCatalog.Pregnancy,
            IconCatalog.Appointments,
            IconCatalog.PrenatalVisits,
            IconCatalog.LaboratoryResults,
            IconCatalog.Reports,
            IconCatalog.StaffManagement,
            IconCatalog.AuditLog,
            IconCatalog.SmsReminderMonitoring,
            IconCatalog.SystemSettings,
            IconCatalog.Appearance,
            IconCatalog.SignOut
        ];

        Assert.All(catalogIcons, kind => Assert.True(Enum.IsDefined(kind)));
        Assert.Equal(PackIconKind.AccountMultiple, IconCatalog.Patients);
        Assert.Equal(PackIconKind.PregnantWoman, IconCatalog.Pregnancy);
        Assert.Equal(PackIconKind.CalendarMonth, IconCatalog.Appointments);
        Assert.Equal(PackIconKind.Stethoscope, IconCatalog.PrenatalVisits);
        Assert.Equal(PackIconKind.Flask, IconCatalog.LaboratoryResults);
        Assert.Equal(PackIconKind.Palette, IconCatalog.Appearance);
    }

    [Fact]
    public void Catalog_ProvidesStandardIconSizes()
    {
        Assert.Equal(20, IconCatalog.NavigationSize);
        Assert.Equal(18, IconCatalog.DashboardMetricSize);
        Assert.Equal(20, IconCatalog.ActionSize);
        Assert.Equal(16, IconCatalog.CompactInlineSize);
    }
}
