using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MaternityManagementSystem.Themes;

namespace MaternityManagementSystem.Tests;

public sealed class ThemeServiceTests
{
    private sealed class FakeSystemThemeMonitor : ISystemThemeMonitor
    {
        public EffectiveTheme CurrentTheme { get; private set; }

        public event EventHandler? ThemeChanged;

        public FakeSystemThemeMonitor(EffectiveTheme currentTheme)
        {
            CurrentTheme = currentTheme;
        }

        public void ChangeTheme(EffectiveTheme theme)
        {
            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class RecordingThemeResourceApplier : IThemeResourceApplier
    {
        public EffectiveTheme CurrentTheme { get; private set; }

        public int ApplyCount { get; private set; }

        public void Apply(EffectiveTheme theme)
        {
            CurrentTheme = theme;
            ApplyCount++;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"golddie-theme-tests-{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    [Fact]
    public void SetPreference_LightAndDark_ApplyImmediatelyAndPersistForStaff()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);

        service.LoadPreferenceForStaff(14);
        Assert.Equal(EffectiveTheme.Light, applier.CurrentTheme);

        Assert.True(service.SetPreference(ThemePreference.Dark));
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);
        Assert.Equal(ThemePreference.Dark, store.Load(14));

        Assert.True(service.SetPreference(ThemePreference.Light));
        Assert.Equal(EffectiveTheme.Light, applier.CurrentTheme);
        Assert.Equal(ThemePreference.Light, store.Load(14));
    }

    [Fact]
    public void SystemPreference_FollowsWindowsThemeChanges()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Dark);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);

        service.LoadPreferenceForStaff(22);
        Assert.Equal(ThemePreference.System, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);

        int initialApplyCount = applier.ApplyCount;
        systemTheme.ChangeTheme(EffectiveTheme.Light);

        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Light, applier.CurrentTheme);
        Assert.Equal(initialApplyCount + 1, applier.ApplyCount);
    }

    [Fact]
    public void SetTemporaryPreference_AppliesOverridesWithoutChangingSavedStaffPreference()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);

        service.LoadPreferenceForStaff(19);
        Assert.True(service.SetPreference(ThemePreference.Dark));

        service.SetTemporaryPreference(ThemePreference.Light);

        Assert.Equal(ThemePreference.Light, service.Preference);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        Assert.Equal(ThemePreference.Dark, store.Load(19));

        service.SetTemporaryPreference(ThemePreference.System);
        systemTheme.ChangeTheme(EffectiveTheme.Dark);

        Assert.Equal(ThemePreference.System, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(ThemePreference.Dark, store.Load(19));
    }

    [Fact]
    public void ChangingPreference_NotifiesThemeConsumers()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);
        ThemeChangedEventArgs? change = null;
        service.ThemeChanged += (_, eventArgs) => change = eventArgs;

        service.LoadPreferenceForStaff(16);
        service.SetPreference(ThemePreference.Dark);

        Assert.NotNull(change);
        Assert.Equal(ThemePreference.Dark, change.Preference);
        Assert.Equal(EffectiveTheme.Dark, change.EffectiveTheme);
    }

    [Fact]
    public void ExplicitPreference_IsNotOverriddenBySystemThemeChanges()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);

        service.LoadPreferenceForStaff(8);
        service.SetPreference(ThemePreference.Dark);
        systemTheme.ChangeTheme(EffectiveTheme.Light);

        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);
    }

    [Fact]
    public void LoadPreferenceForStaff_RestoresSeparatePreferencesPerStaff()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        Assert.True(store.TrySave(3, ThemePreference.Dark));
        Assert.True(store.TrySave(4, ThemePreference.Light));

        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);

        service.LoadPreferenceForStaff(3);
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);

        service.LoadPreferenceForStaff(4);
        Assert.Equal(ThemePreference.Light, service.Preference);
        Assert.Equal(EffectiveTheme.Light, applier.CurrentTheme);
    }

    [Fact]
    public void PreferenceStore_MissingOrMalformedFile_FallsBackToSystem()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.Equal(ThemePreference.System, store.Load(5));

        Directory.CreateDirectory(directory.Path);
        File.WriteAllText(
            System.IO.Path.Combine(directory.Path, "theme-5.json"),
            "{ invalid json");

        Assert.Equal(ThemePreference.System, store.Load(5));
    }

    [Fact]
    public void PreferenceStore_UsesAtomicReplacementWithoutLosingSavedChoice()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.True(store.TrySave(19, ThemePreference.Light));
        Assert.True(store.TrySave(19, ThemePreference.Dark));

        Assert.Equal(ThemePreference.Dark, store.Load(19));
        Assert.Single(Directory.GetFiles(directory.Path, "theme-19.json"));
    }

    [Fact]
    public void PreferenceStore_InvalidStaffIdIsRejected()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.Throws<ArgumentOutOfRangeException>(() => store.Load(0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => store.TrySave(-1, ThemePreference.Dark));
    }

    [Fact]
    public void PreferenceStore_InaccessibleDirectoryDoesNotPreventThemeApplication()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(directory.Path);
        string filePath = System.IO.Path.Combine(directory.Path, "not-a-directory");
        File.WriteAllText(filePath, "occupied");

        var store = new ThemePreferenceStore(filePath);
        var systemTheme = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, systemTheme, applier);
        service.LoadPreferenceForStaff(12);

        Assert.False(service.SetPreference(ThemePreference.Dark));
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);
        Assert.Equal("occupied", File.ReadAllText(filePath));
    }

    [Fact]
    public void AccentColorCatalog_ProvidesDistinctThemeAwareMetricAndStatusColors()
    {
        AccentColorRole[] metricRoles =
        {
            AccentColorRole.PatientMetric,
            AccentColorRole.ActivePregnancyMetric,
            AccentColorRole.AppointmentMetric,
            AccentColorRole.PrenatalVisitMetric
        };

        AccentColorRole[] appointmentStatusRoles =
        {
            AccentColorRole.AppointmentScheduled,
            AccentColorRole.AppointmentConfirmed,
            AccentColorRole.AppointmentCompleted,
            AccentColorRole.AppointmentCancelled,
            AccentColorRole.AppointmentNoShow
        };

        foreach (EffectiveTheme theme in Enum.GetValues<EffectiveTheme>())
        {
            Assert.Equal(
                metricRoles.Length,
                metricRoles
                    .Select(role => AccentColorCatalog.GetColor(role, theme))
                    .Distinct()
                    .Count());

            Assert.Equal(
                appointmentStatusRoles.Length,
                appointmentStatusRoles
                    .Select(role => AccentColorCatalog.GetColor(role, theme))
                    .Distinct()
                    .Count());
        }

        foreach (AccentColorRole role in metricRoles.Concat(appointmentStatusRoles))
        {
            Assert.NotEqual(
                AccentColorCatalog.GetColor(role, EffectiveTheme.Light),
                AccentColorCatalog.GetColor(role, EffectiveTheme.Dark));
        }
    }

    [Fact]
    public void SetPreference_LoadsMonochromeToolkitAndSharedSemanticResources()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            App? application = null;
            MainWindow? window = null;
            Window? comboHost = null;
            ComboBox? comboBox = null;
            try
            {
                using var directory = new TemporaryDirectory();
                application = new App();
                application.InitializeComponent();
                application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var resources = application.Resources;
                var resourceApplier = new WpfThemeResourceApplier(resources);
                using var service = new ThemeService(
                    new ThemePreferenceStore(directory.Path),
                    new FakeSystemThemeMonitor(EffectiveTheme.Light),
                    resourceApplier);
                service.LoadPreferenceForStaff(17);

                Assert.Equal(
                    new CornerRadius(10),
                    Assert.IsType<CornerRadius>(resources["GoldiCardCornerRadius"]));
                Assert.Equal(
                    new CornerRadius(6),
                    Assert.IsType<CornerRadius>(resources["GoldiControlCornerRadius"]));

                window = new MainWindow();
                window.Show();
                window.UpdateLayout();
                Assert.True(window.IsVisible);

                var patientsView = new MaternityManagementSystem.Views.PatientsView();
                var patientList = Assert.IsType<MaternityManagementSystem.Views.PatientListView>(
                    patientsView.FindName("PatientListContent"));
                var registrationView = Assert.IsType<MaternityManagementSystem.Views.PatientRegistrationView>(
                    patientsView.FindName("PatientRegistrationContent"));
                var registerButton = Assert.IsType<Button>(
                    patientList.FindName("RegisterPatientButton"));

                registerButton.RaiseEvent(
                    new RoutedEventArgs(Button.ClickEvent, registerButton));

                Assert.Equal(Visibility.Collapsed, patientList.Visibility);
                Assert.Equal(Visibility.Visible, registrationView.Visibility);

                var backButton = Assert.IsType<Button>(
                    registrationView.FindName("BackToPatientListButton"));
                backButton.RaiseEvent(
                    new RoutedEventArgs(Button.ClickEvent, backButton));

                Assert.Equal(Visibility.Visible, patientList.Visibility);
                Assert.Equal(Visibility.Collapsed, registrationView.Visibility);

                comboBox = new ComboBox
                {
                    Width = 154,
                    Height = 36,
                    IsEditable = true,
                    SelectedValuePath = "Tag"
                };
                comboBox.Items.Add(new ComboBoxItem { Content = "Light", Tag = ThemePreference.Light });
                comboBox.Items.Add(new ComboBoxItem { Content = "Dark", Tag = ThemePreference.Dark });
                comboBox.SelectedValue = ThemePreference.Dark;
                comboHost = new Window
                {
                    Width = 210,
                    Height = 90,
                    Content = comboBox,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen
                };
                comboHost.Show();
                comboHost.UpdateLayout();
                var dropdownToggle = Assert.IsType<ToggleButton>(
                    comboBox.Template.FindName("DropDownToggle", comboBox));
                Assert.Equal(40, dropdownToggle.ActualWidth, 1);
                var arrow = Assert.IsType<System.Windows.Shapes.Path>(
                    FindVisualChild<System.Windows.Shapes.Path>(dropdownToggle));
                Assert.Equal(HorizontalAlignment.Center, arrow.HorizontalAlignment);
                Assert.Equal(0d, arrow.Margin.Right);
                Assert.InRange(
                    (dropdownToggle.ActualWidth - arrow.ActualWidth) / 2,
                    15.5,
                    16.5);
                comboBox.IsDropDownOpen = true;
                comboHost.UpdateLayout();
                Assert.Equal(ThemePreference.Dark, comboBox.SelectedValue);
                Assert.True(comboBox.IsDropDownOpen);

                string[] sharedResourceKeys =
                {
                    "MaterialDesign.Brush.Secondary",
                    "MaterialDesign.Brush.Secondary.Foreground",
                    "MaterialDesign.Brush.Secondary.Light",
                    "MaterialDesign.Brush.Secondary.Light.Foreground",
                    "MaterialDesign.Brush.Secondary.Dark",
                    "MaterialDesign.Brush.Secondary.Dark.Foreground",
                    "AppBackground",
                    "SurfaceBackground",
                    "AccentSurface",
                    "Border",
                    "PrimaryText",
                    "SecondaryText",
                    "InputBackground",
                    "InputBorder",
                    "FocusBorder",
                    "DisabledText"
                };

                (string Key, AccentColorRole Role)[] accentResourceRoles =
                {
                    ("MetricPatientAccent", AccentColorRole.PatientMetric),
                    ("MetricPregnancyAccent", AccentColorRole.ActivePregnancyMetric),
                    ("MetricAppointmentAccent", AccentColorRole.AppointmentMetric),
                    ("MetricPrenatalAccent", AccentColorRole.PrenatalVisitMetric),
                    ("ChartPatientAccent", AccentColorRole.PatientChart),
                    ("ChartPrenatalAccent", AccentColorRole.PrenatalChart),
                    ("StatusScheduledAccent", AccentColorRole.AppointmentScheduled),
                    ("StatusConfirmedAccent", AccentColorRole.AppointmentConfirmed),
                    ("StatusCompletedAccent", AccentColorRole.AppointmentCompleted),
                    ("StatusCancelledAccent", AccentColorRole.AppointmentCancelled),
                    ("StatusNoShowAccent", AccentColorRole.AppointmentNoShow),
                    ("StatusSuccessAccent", AccentColorRole.Success),
                    ("StatusWarningAccent", AccentColorRole.Warning),
                    ("StatusErrorAccent", AccentColorRole.Error),
                    ("StatusPendingAccent", AccentColorRole.Pending),
                    ("StatusInactiveAccent", AccentColorRole.Inactive),
                    ("ChartLabel", AccentColorRole.ChartLabel),
                    ("ChartGrid", AccentColorRole.ChartGrid)
                };

                var themePalettes = new[]
                {
                    (
                        Preference: ThemePreference.Light,
                        MarkerColor: Colors.White,
                        PrimaryAccent: Color.FromRgb(29, 78, 216),
                        PrimaryButton: Color.FromRgb(37, 99, 235),
                        PrimaryButtonForeground: Colors.White),
                    (
                        Preference: ThemePreference.Dark,
                        MarkerColor: Colors.Black,
                        PrimaryAccent: Color.FromRgb(147, 197, 253),
                        PrimaryButton: Color.FromRgb(117, 167, 255),
                        PrimaryButtonForeground: Color.FromRgb(8, 17, 31))
                };

                foreach (var (
                             preference,
                             markerColor,
                             expectedPrimaryAccent,
                             expectedPrimaryButton,
                             expectedPrimaryButtonForeground) in themePalettes)
                {
                    Assert.True(service.SetPreference(preference));
                    window.UpdateLayout();
                    comboHost.UpdateLayout();
                    Assert.True(window.IsVisible);

                    ResourceDictionary palette = Assert.Single(
                        resources.MergedDictionaries,
                        dictionary => dictionary.Contains("GolddieThemePaletteMarker"));

                    Assert.Equal(
                        markerColor,
                        Assert.IsType<SolidColorBrush>(
                            palette["GolddieThemePaletteMarker"]).Color);

                    Assert.Equal(
                        expectedPrimaryAccent,
                        Assert.IsType<SolidColorBrush>(palette["PrimaryAccent"]).Color);
                    Assert.Equal(
                        expectedPrimaryButton,
                        Assert.IsType<SolidColorBrush>(palette["PrimaryButtonBackground"]).Color);
                    Assert.Equal(
                        expectedPrimaryButtonForeground,
                        Assert.IsType<SolidColorBrush>(palette["PrimaryButtonForeground"]).Color);

                    foreach (string resourceKey in sharedResourceKeys)
                    {
                        var brush = Assert.IsType<SolidColorBrush>(palette[resourceKey]);
                        Assert.Equal(brush.Color.R, brush.Color.G);
                        Assert.Equal(brush.Color.G, brush.Color.B);
                    }

                    EffectiveTheme effectiveTheme = preference == ThemePreference.Dark
                        ? EffectiveTheme.Dark
                        : EffectiveTheme.Light;

                    foreach (var (resourceKey, role) in accentResourceRoles)
                    {
                        var brush = Assert.IsType<SolidColorBrush>(palette[resourceKey]);
                        Assert.Equal(
                            AccentColorCatalog.GetColor(role, effectiveTheme),
                            brush.Color);
                    }
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                if (comboBox is not null)
                {
                    comboBox.IsDropDownOpen = false;
                }
                comboHost?.Close();
                window?.Close();
                application?.Shutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The WPF smoke test did not finish.");

        Assert.True(failure is null, failure?.ToString());
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        int childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < childCount; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            T? descendant = FindVisualChild<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }
}
