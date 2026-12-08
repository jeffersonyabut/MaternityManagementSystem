using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MaternityManagementSystem.Themes;
using HintAssist = MaterialDesignThemes.Wpf.HintAssist;
using SmartHint = MaterialDesignThemes.Wpf.SmartHint;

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
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.CurrentTheme);
        Assert.Equal("occupied", File.ReadAllText(filePath));
    }

    private static double GetContrastRatio(Color foreground, Color background)
    {
        static double Luminance(Color color)
        {
            static double Linearize(byte channel)
            {
                double value = channel / 255d;
                return value <= 0.04045
                    ? value / 12.92
                    : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linearize(color.R)
                 + 0.7152 * Linearize(color.G)
                 + 0.0722 * Linearize(color.B);
        }

        double foregroundLuminance = Luminance(foreground);
        double backgroundLuminance = Luminance(background);
        return (Math.Max(foregroundLuminance, backgroundLuminance) + 0.05)
             / (Math.Min(foregroundLuminance, backgroundLuminance) + 0.05);
    }

    private static void AssertTemplateTriggers(ControlTemplate template, params string[] names)
    {
        string[] actualNames = template.Triggers.OfType<Trigger>()
            .Select(trigger => trigger.Property.Name)
            .ToArray();
        foreach (string name in names)
        {
            Assert.Contains(name, actualNames);
        }
    }

    private static void AssertStyleTriggers(Style style, params string[] names)
    {
        var actualNames = new HashSet<string>(StringComparer.Ordinal);
        for (Style? current = style; current is not null; current = current.BasedOn)
        {
            foreach (Trigger trigger in current.Triggers.OfType<Trigger>())
            {
                actualNames.Add(trigger.Property.Name);
            }
        }

        foreach (string name in names)
        {
            Assert.Contains(name, actualNames);
        }
    }

    private static void VerifySharedControlRendering(
        ResourceDictionary resources,
        ThemeService service,
        Window owner)
    {
        var comboBox = new ComboBox { Width = 180, IsEditable = true, SelectedIndex = 0 };
        comboBox.Items.Add("Selected option");
        comboBox.Items.Add("A longer dropdown option");
        HintAssist.SetHint(comboBox, "Combo hint");
        var datePicker = new DatePicker
        {
            Width = 230,
            SelectedDate = new DateTime(2026, 11, 29),
            IsTodayHighlighted = true
        };
        var textBox = new TextBox
        {
            Width = 230,
            Height = 72,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = "Multiline input"
        };
        HintAssist.SetHint(textBox, "Input hint");
        var passwordBox = new PasswordBox { Width = 230, Password = "secret-value" };
        HintAssist.SetHint(passwordBox, "Password hint");
        string[] buttonStyles =
        {
            "GoldiPrimaryButtonStyle", "GoldiSecondaryButtonStyle", "GoldiOutlinedButtonStyle",
            "GoldiTextButtonStyle", "GoldiIconButtonStyle"
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(comboBox);
        panel.Children.Add(datePicker);
        panel.Children.Add(textBox);
        panel.Children.Add(passwordBox);
        foreach (string styleKey in buttonStyles)
        {
            panel.Children.Add(new Button
            {
                Content = styleKey,
                Style = (Style)resources[styleKey],
                Margin = new Thickness(0, 4, 0, 4)
            });
        }

        var host = new Window { Width = 340, Height = 600, Owner = owner, Content = panel };
        host.Show();
        try
        {
            host.UpdateLayout();
            comboBox.ApplyTemplate();
            var comboHint = Assert.IsType<SmartHint>(comboBox.Template.FindName("Hint", comboBox));
            Assert.Equal("Combo hint", comboHint.Hint);
            Assert.False(comboHint.UseFloating);
            Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(
                comboHint,
                SmartHint.HintProxyProperty));
            Assert.False(comboHint.HintProxy!.IsEmpty());
            var editableTextBox = Assert.IsType<TextBox>(
                comboBox.Template.FindName("PART_EditableTextBox", comboBox));
            Assert.Equal(Visibility.Visible, editableTextBox.Visibility);
            Assert.IsType<ToggleButton>(comboBox.Template.FindName("DropDownToggle", comboBox));
            var comboPopup = Assert.IsType<Popup>(comboBox.Template.FindName("PART_Popup", comboBox));
            Assert.Same(comboBox, comboPopup.PlacementTarget);
            Assert.Equal(PlacementMode.Bottom, comboPopup.Placement);
            comboBox.IsDropDownOpen = true;
            host.UpdateLayout();
            var comboPopupSurface = Assert.IsType<Border>(comboPopup.Child);
            Assert.InRange(comboPopupSurface.ActualWidth, comboBox.ActualWidth - 1, comboBox.ActualWidth + 1);
            comboBox.IsDropDownOpen = false;
            host.UpdateLayout();

            datePicker.ApplyTemplate();
            Assert.IsType<DatePickerTextBox>(datePicker.Template.FindName("PART_TextBox", datePicker));
            Assert.IsType<Button>(datePicker.Template.FindName("PART_Button", datePicker));
            var datePopup = Assert.IsType<Popup>(datePicker.Template.FindName("PART_Popup", datePicker));
            Assert.Same(datePicker, datePopup.PlacementTarget);
            Assert.Equal(PlacementMode.Bottom, datePopup.Placement);
            Assert.True(datePopup.AllowsTransparency);
            Assert.Equal(PopupAnimation.Fade, datePopup.PopupAnimation);
            var datePopupBinding = System.Windows.Data.BindingOperations.GetBindingExpression(
                datePopup,
                Popup.IsOpenProperty);
            Assert.NotNull(datePopupBinding);
            Assert.Equal("IsDropDownOpen", datePopupBinding!.ParentBinding.Path.Path);
            var calendar = Assert.IsType<Calendar>(datePopup.Child);
            Assert.Equal(1, calendar.BorderThickness.Left);
            Assert.Equal(datePicker.SelectedDate, calendar.SelectedDate);
            calendar.SelectedDate = new DateTime(2026, 11, 30);
            Assert.Equal(calendar.SelectedDate, datePicker.SelectedDate);
            Assert.Same(resources["GoldiReportCalendarStyle"], datePicker.CalendarStyle);
            Assert.Same(resources["GoldiCalendarDayButtonStyle"], calendar.CalendarDayButtonStyle);
            Assert.Same(resources["GoldiCalendarButtonStyle"], calendar.CalendarButtonStyle);
            AssertTemplateTriggers(comboBox.Template,
                "IsMouseOver", "IsKeyboardFocusWithin", "IsDropDownOpen", "IsEnabled", "IsEditable");
            AssertStyleTriggers((Style)resources["GoldiCalendarDayButtonStyle"],
                "IsInactive", "IsEnabled", "IsMouseOver", "IsToday", "IsKeyboardFocused",
                "IsBlackedOut", "IsSelected");
            AssertStyleTriggers((Style)resources["GoldiCalendarButtonStyle"],
                "IsInactive", "IsMouseOver", "IsKeyboardFocused", "IsPressed", "IsEnabled");

            textBox.ApplyTemplate();
            var textContentHost = Assert.IsType<ScrollViewer>(
                textBox.Template.FindName("PART_ContentHost", textBox));
            Assert.Equal(ScrollBarVisibility.Auto,
                textContentHost.GetValue(ScrollViewer.VerticalScrollBarVisibilityProperty));
            var textHint = Assert.IsType<SmartHint>(textBox.Template.FindName("Hint", textBox));
            Assert.Equal("Input hint", textHint.Hint);
            Assert.False(textHint.UseFloating);
            Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(
                textHint,
                SmartHint.HintProxyProperty));
            Assert.False(textHint.HintProxy!.IsEmpty());
            textBox.Clear();
            host.UpdateLayout();
            Assert.True(textHint.HintProxy.IsEmpty());
            AssertTemplateTriggers(textBox.Template,
                "IsMouseOver", "IsKeyboardFocused", "IsEnabled", "HasError");

            passwordBox.ApplyTemplate();
            Assert.IsType<ScrollViewer>(passwordBox.Template.FindName("PART_ContentHost", passwordBox));
            var passwordHint = Assert.IsType<SmartHint>(passwordBox.Template.FindName("Hint", passwordBox));
            Assert.Equal("Password hint", passwordHint.Hint);
            Assert.False(passwordHint.UseFloating);
            Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(
                passwordHint,
                SmartHint.HintProxyProperty));
            Assert.False(passwordHint.HintProxy!.IsEmpty());
            Assert.Equal("secret-value", passwordBox.Password);
            AssertTemplateTriggers(passwordBox.Template,
                "IsMouseOver", "IsKeyboardFocused", "IsEnabled", "HasError");
            Assert.Same(resources[typeof(TextBox)],
                ((Style)resources["GoldiLoginTextBoxStyle"]).BasedOn);
            Assert.Same(resources[typeof(PasswordBox)],
                ((Style)resources["GoldiLoginPasswordBoxStyle"]).BasedOn);

            var buttonTemplate = Assert.IsType<ControlTemplate>(resources["GoldiButtonTemplate"]);
            foreach (DependencyProperty property in new[]
                     {
                         UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty,
                         ButtonBase.IsPressedProperty, UIElement.IsEnabledProperty
                     })
            {
                Assert.Contains(buttonTemplate.Triggers.OfType<Trigger>(),
                    trigger => trigger.Property == property);
            }
            foreach (string styleKey in buttonStyles)
            {
                AssertStyleTriggers((Style)resources[styleKey], "IsMouseOver", "IsPressed", "IsEnabled");
            }

            foreach (EffectiveTheme theme in Enum.GetValues<EffectiveTheme>())
            {
                Assert.True(service.SetPreference(theme == EffectiveTheme.Dark
                    ? ThemePreference.Dark
                    : ThemePreference.Light));
                host.UpdateLayout();
                Assert.Equal(((SolidColorBrush)resources["SurfaceBackground"]).Color,
                    ((SolidColorBrush)comboPopupSurface.Background).Color);
                Assert.Equal(((SolidColorBrush)resources["SurfaceBackground"]).Color,
                    ((SolidColorBrush)calendar.Background).Color);
                Assert.Equal(((SolidColorBrush)resources["SecondaryText"]).Color,
                    ((SolidColorBrush)textHint.Foreground).Color);
                Assert.Equal(((SolidColorBrush)resources["SecondaryText"]).Color,
                    ((SolidColorBrush)passwordHint.Foreground).Color);
                Assert.InRange(comboPopupSurface.ActualWidth, comboBox.ActualWidth - 1, comboBox.ActualWidth + 1);

                VerifyButtonContrast(resources, theme);
            }
        }
        finally
        {
            host.Close();
        }
    }

    private static void VerifyButtonContrast(ResourceDictionary resources, EffectiveTheme theme)
    {
        void AssertContrast(string foregroundKey, string backgroundKey, string state)
        {
            Assert.True(GetContrastRatio(
                    ((SolidColorBrush)resources[foregroundKey]).Color,
                    ((SolidColorBrush)resources[backgroundKey]).Color) >= 4.5,
                $"{state} contrast is insufficient in {theme} mode.");
        }

        foreach (string background in new[]
                 {
                     "PrimaryButtonBackground", "PrimaryButtonHover", "PrimaryButtonPressed"
                 })
        {
            AssertContrast("PrimaryButtonForeground", background, "Primary button");
        }

        foreach (string background in new[]
                 {
                     "SecondaryButtonBackground", "InteractiveSurfaceHover", "ButtonPressedBackground"
                 })
        {
            AssertContrast("SecondaryButtonForeground", background, "Secondary button");
        }

        foreach (string background in new[]
                 {
                     "SurfaceBackground", "AccentSurface", "ButtonPressedBackground"
                 })
        {
            AssertContrast("PrimaryAccent", background, "Outlined, text, and icon button");
        }

        AssertContrast("DisabledButtonForeground", "DisabledButtonBackground", "Disabled button");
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
        WpfTestHost.Run(application =>
        {
            MainWindow? window = null;
            Window? dashboardTooltipHost = null;
            Window? comboHost = null;
            ComboBox? comboBox = null;
            MaternityManagementSystem.Dialogs.CustomDialog? semanticDialog = null;
            MaternityManagementSystem.Dialogs.CustomDialog? warningDialogForAssertions = null;
            Window? warningBackdropForAssertions = null;
            MaternityManagementSystem.Views.DashboardView? dashboardView = null;
            RoutedEventHandler? dashboardUnloadedHandler = null;
            try
            {
                using var directory = new TemporaryDirectory();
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
                Assert.Same(window, application.MainWindow);

                semanticDialog = new MaternityManagementSystem.Dialogs.CustomDialog();
                semanticDialog.SetSemanticAppearance("!", "StatusWarningAccent");
                semanticDialog.Show();
                semanticDialog.UpdateLayout();
                var dialogIcon = Assert.IsType<TextBlock>(semanticDialog.FindName("IconText"));
                var dialogConfirm = Assert.IsType<Button>(semanticDialog.FindName("ConfirmButton"));
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusWarningAccent"]).Color,
                    ((SolidColorBrush)dialogIcon.Foreground).Color);

                var staffDialog = new MaternityManagementSystem.Dialogs.StaffEditDialog(
                    new MaternityManagementSystem.Models.StaffDisplayModel
                    {
                        Id = 2,
                        Username = "nurse",
                        IsActive = true
                    });
                var staffStatus = Assert.IsType<TextBlock>(staffDialog.FindName("AccountStatusText"));
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusSuccessAccent"]).Color,
                    ((SolidColorBrush)staffStatus.Foreground).Color);
                var inactiveStaffDialog = new MaternityManagementSystem.Dialogs.StaffEditDialog(
                    new MaternityManagementSystem.Models.StaffDisplayModel
                    {
                        Id = 3,
                        Username = "former-nurse",
                        IsActive = false
                    });
                var inactiveStatus = Assert.IsType<TextBlock>(
                    inactiveStaffDialog.FindName("AccountStatusText"));
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusInactiveAccent"]).Color,
                    ((SolidColorBrush)inactiveStatus.Foreground).Color);

                var settingsView = new MaternityManagementSystem.Views.SystemSettingsView();
                var saveSettingsButton = Assert.IsType<Button>(settingsView.FindName("SaveSettingsButton"));
                Assert.Same(resources["GoldiPrimaryButtonStyle"], saveSettingsButton.Style);
                Assert.Equal(40, saveSettingsButton.MinHeight);
                Assert.NotNull(saveSettingsButton.Style.Setters.OfType<Setter>().FirstOrDefault(
                    setter => setter.Property == Control.TemplateProperty));

                dashboardView = new MaternityManagementSystem.Views.DashboardView();
                var dashboardLoadedHandler = dashboardView.GetType().GetMethod(
                    "DashboardView_Loaded",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var dashboardUnloadedMethod = dashboardView.GetType().GetMethod(
                    "DashboardView_Unloaded",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(dashboardLoadedHandler);
                Assert.NotNull(dashboardUnloadedMethod);
                var dashboardLoadedDelegate = (RoutedEventHandler)Delegate.CreateDelegate(
                    typeof(RoutedEventHandler),
                    dashboardView,
                    dashboardLoadedHandler);
                dashboardUnloadedHandler = (RoutedEventHandler)Delegate.CreateDelegate(
                    typeof(RoutedEventHandler),
                    dashboardView,
                    dashboardUnloadedMethod);
                dashboardView.Loaded -= dashboardLoadedDelegate;
                dashboardView.Unloaded -= dashboardUnloadedHandler;
                dashboardTooltipHost = new Window
                {
                    Content = dashboardView,
                    Width = 1280,
                    Height = 1000
                };
                dashboardTooltipHost.Show();
                dashboardTooltipHost.UpdateLayout();
                dashboardView.UpdateLayout();
                var appointmentDistributionChart = Assert.IsType<
                    LiveChartsCore.SkiaSharpView.WPF.PieChart>(
                    dashboardView.FindName("AppointmentDistributionChart"));
                Assert.Equal(300, Assert.IsType<Grid>(appointmentDistributionChart.Parent).Height);
                var kpiTooltipOwners = FindVisualChildren<Border>(dashboardView)
                    .Where(border => border.ToolTip is ToolTip)
                    .ToArray();
                var kpiTooltips = kpiTooltipOwners
                    .Select(border => (ToolTip)border.ToolTip)
                    .ToArray();
                Assert.Equal(4, kpiTooltips.Length);
                Assert.Equal(
                    new[]
                    {
                        "Open Patient Management",
                        "View patient and pregnancy records",
                        "Open Appointment Management",
                        "Open Patient Management to select a pregnancy"
                    },
                    kpiTooltips.Select(tooltip => tooltip.Content).ToArray());
                for (int index = 0; index < kpiTooltips.Length; index++)
                {
                    var tooltip = kpiTooltips[index];
                    tooltip.PlacementTarget = kpiTooltipOwners[index];
                    tooltip.IsOpen = true;
                    tooltip.UpdateLayout();
                    Assert.Equal(
                        ((SolidColorBrush)resources["SurfaceBackground"]).Color,
                        ((SolidColorBrush)tooltip.Background).Color);
                    Assert.Equal(
                        ((SolidColorBrush)resources["PrimaryText"]).Color,
                        ((SolidColorBrush)tooltip.Foreground).Color);
                    tooltip.IsOpen = false;
                }

                kpiTooltips[0].IsOpen = true;
                kpiTooltips[0].UpdateLayout();

                Assert.True(service.SetPreference(ThemePreference.Dark));
                window.UpdateLayout();
                dashboardTooltipHost.UpdateLayout();
                semanticDialog.UpdateLayout();
                dashboardView.UpdateLayout();
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusWarningAccent"]).Color,
                    ((SolidColorBrush)dialogIcon.Foreground).Color);
                Assert.Equal(
                    ((SolidColorBrush)resources["PrimaryButtonBackground"]).Color,
                    ((SolidColorBrush)dialogConfirm.Background).Color);
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusSuccessAccent"]).Color,
                    ((SolidColorBrush)staffStatus.Foreground).Color);
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusInactiveAccent"]).Color,
                    ((SolidColorBrush)inactiveStatus.Foreground).Color);
                for (int index = 0; index < kpiTooltips.Length; index++)
                {
                    var tooltip = kpiTooltips[index];
                    tooltip.PlacementTarget = kpiTooltipOwners[index];
                    tooltip.IsOpen = true;
                    tooltip.UpdateLayout();
                    Assert.Equal(
                        ((SolidColorBrush)resources["SurfaceBackground"]).Color,
                        ((SolidColorBrush)tooltip.Background).Color);
                    Assert.Equal(
                        ((SolidColorBrush)resources["PrimaryText"]).Color,
                        ((SolidColorBrush)tooltip.Foreground).Color);
                    if (index != 0)
                    {
                        tooltip.IsOpen = false;
                    }
                }
                kpiTooltips[0].IsOpen = false;
                semanticDialog.SetSemanticAppearance("✓", "StatusSuccessAccent");
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusSuccessAccent"]).Color,
                    ((SolidColorBrush)dialogIcon.Foreground).Color);
                semanticDialog.SetSemanticAppearance("!", "StatusErrorAccent", destructive: true);
                Assert.Equal(
                    ((SolidColorBrush)resources["StatusErrorAccent"]).Color,
                    ((SolidColorBrush)dialogConfirm.Background).Color);
                var buttonTemplate = Assert.IsType<ControlTemplate>(resources["GoldiButtonTemplate"]);
                Assert.Contains(buttonTemplate.Triggers.OfType<Trigger>(),
                    trigger => trigger.Property == UIElement.IsMouseOverProperty);
                Assert.Contains(buttonTemplate.Triggers.OfType<Trigger>(),
                    trigger => trigger.Property == UIElement.IsKeyboardFocusedProperty);
                Assert.Contains(buttonTemplate.Triggers.OfType<Trigger>(),
                    trigger => trigger.Property == ButtonBase.IsPressedProperty);
                Assert.Contains(buttonTemplate.Triggers.OfType<Trigger>(),
                    trigger => trigger.Property == UIElement.IsEnabledProperty);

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

                const string themeSaveWarning =
                    "The theme changed for this session, but your preference could not be saved. It may need to be selected again next time you sign in.";
                var warningTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(100)
                };
                warningTimer.Tick += (_, _) =>
                {
                    warningTimer.Stop();
                    var warningDialog = Assert.Single(
                        application.Windows.Cast<Window>(),
                        dialog => dialog is MaternityManagementSystem.Dialogs.CustomDialog customDialog &&
                                  Assert.IsType<TextBlock>(customDialog.FindName("MessageText")).Text == themeSaveWarning)
                        as MaternityManagementSystem.Dialogs.CustomDialog;
                    Assert.NotNull(warningDialog);
                    Assert.Equal("Theme Preference Not Saved",
                        Assert.IsType<TextBlock>(warningDialog!.FindName("TitleText")).Text);
                    Assert.Equal(themeSaveWarning,
                        Assert.IsType<TextBlock>(warningDialog.FindName("MessageText")).Text);
                    var warningIcon = Assert.IsType<TextBlock>(warningDialog.FindName("IconText"));
                    Assert.Equal("!", warningIcon.Text);
                    var backdrop = Assert.IsType<Window>(warningDialog.Owner);
                    Assert.NotSame(window, backdrop);
                    Assert.Same(window, backdrop.Owner);
                    Assert.True(backdrop.IsVisible);
                    Assert.Contains(backdrop, application.Windows.Cast<Window>());
                    warningDialogForAssertions = warningDialog;
                    warningBackdropForAssertions = backdrop;
                    Assert.Equal(Visibility.Collapsed,
                        Assert.IsType<Button>(warningDialog.FindName("CancelButton")).Visibility);

                    service.SetPreference(ThemePreference.Light);
                    warningDialog.UpdateLayout();
                    Assert.Equal(
                        ((SolidColorBrush)resources["StatusWarningAccent"]).Color,
                        ((SolidColorBrush)warningIcon.Foreground).Color);
                    warningDialog.Close();
                };
                warningTimer.Start();
                new MaternityManagementSystem.Dialogs.DialogService().ShowWarning(
                    "Theme Preference Not Saved",
                    themeSaveWarning);
                Assert.NotNull(warningDialogForAssertions);
                Assert.Same(window, warningDialogForAssertions!.Owner);
                Assert.NotNull(warningBackdropForAssertions);
                Assert.False(warningBackdropForAssertions!.IsVisible);

                semanticDialog.Close();
                VerifySharedControlRendering(resources, service, window);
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
                if (dashboardView is not null && dashboardUnloadedHandler is not null)
                {
                    dashboardView.Unloaded -= dashboardUnloadedHandler;
                }
                dashboardTooltipHost?.Close();
                semanticDialog?.Close();
                window?.Close();
            }
        });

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

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent)
        where T : DependencyObject
    {
        int childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < childCount; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
