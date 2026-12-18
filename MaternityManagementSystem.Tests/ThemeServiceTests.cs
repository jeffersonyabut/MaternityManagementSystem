using System.Xml.Linq;
using System.Windows.Controls;
using System.Windows.Media;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView.WPF;
using MaternityManagementSystem.Themes;
using MaternityManagementSystem.ViewModels;
using MaternityManagementSystem.Views;

namespace MaternityManagementSystem.Tests;

public sealed class ThemeServiceTests
{
    private static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..", "..", "..", ".."));

    private sealed class RecordingThemeResourceApplier : IThemeResourceApplier
    {
        public List<EffectiveTheme> AppliedThemes { get; } = new();

        public void Apply(EffectiveTheme theme) => AppliedThemes.Add(theme);
    }

    private sealed class FakeSystemThemeMonitor(EffectiveTheme currentTheme)
        : ISystemThemeMonitor, IDisposable
    {
        public EffectiveTheme CurrentTheme { get; private set; } = currentTheme;
        public bool IsDisposed { get; private set; }
        public event EventHandler? ThemeChanged;

        public void SetTheme(EffectiveTheme theme)
        {
            CurrentTheme = theme;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"goldi-theme-tests-{Guid.NewGuid():N}");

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
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(
            store, new FakeSystemThemeMonitor(EffectiveTheme.Light), applier);
        service.LoadPreferenceForStaff(14);

        Assert.True(service.SetPreference(ThemePreference.Dark));
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.AppliedThemes.Last());
        Assert.Equal(ThemePreference.Dark, store.Load(14));

        Assert.True(service.SetPreference(ThemePreference.Light));
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        Assert.Equal(ThemePreference.Light, store.Load(14));
    }

    [Fact]
    public void SetTemporaryPreference_AppliesWithoutChangingSavedStaffPreference()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(store, monitor, applier);
        service.LoadPreferenceForStaff(19);
        Assert.True(service.SetPreference(ThemePreference.Dark));

        service.SetTemporaryPreference(ThemePreference.Light);
        Assert.Equal(ThemePreference.Light, service.Preference);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        Assert.Equal(ThemePreference.Dark, store.Load(19));

        service.SetTemporaryPreference(ThemePreference.System);
        monitor.SetTheme(EffectiveTheme.Dark);
        Assert.Equal(ThemePreference.System, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.False(service.SetPreference(ThemePreference.Light));
        Assert.Equal(ThemePreference.Dark, store.Load(19));
    }

    [Fact]
    public void ChangingPreference_NotifiesThemeConsumers()
    {
        using var directory = new TemporaryDirectory();
        var service = new ThemeService(
            new ThemePreferenceStore(directory.Path),
            new FakeSystemThemeMonitor(EffectiveTheme.Light),
            new RecordingThemeResourceApplier());
        ThemeChangedEventArgs? change = null;
        service.ThemeChanged += (_, args) => change = args;

        service.LoadPreferenceForStaff(16);
        service.SetPreference(ThemePreference.Dark);

        Assert.NotNull(change);
        Assert.Equal(ThemePreference.Dark, change.Preference);
        Assert.Equal(EffectiveTheme.Dark, change.EffectiveTheme);
        service.Dispose();
    }

    [Fact]
    public void ExplicitPreference_IsNotOverriddenBySystemThemeChanges()
    {
        using var directory = new TemporaryDirectory();
        var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(
            new ThemePreferenceStore(directory.Path), monitor, applier);

        service.LoadPreferenceForStaff(8);
        Assert.True(service.SetPreference(ThemePreference.Dark));
        monitor.SetTheme(EffectiveTheme.Light);

        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.AppliedThemes.Last());
    }

    [Fact]
    public void LoadPreferenceForStaff_RestoresIndependentPreferences()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);
        Assert.True(store.TrySave(3, ThemePreference.Dark));
        Assert.True(store.TrySave(4, ThemePreference.Light));
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(
            store, new FakeSystemThemeMonitor(EffectiveTheme.Light), applier);

        service.LoadPreferenceForStaff(3);
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        service.LoadPreferenceForStaff(4);
        Assert.Equal(ThemePreference.Light, service.Preference);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
    }

    [Fact]
    public void PreferenceStore_MissingOrMalformedFile_FallsBackToSystem()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.Equal(ThemePreference.System, store.Load(5));
        Directory.CreateDirectory(directory.Path);
        File.WriteAllText(Path.Combine(directory.Path, "theme-5.json"), "{ invalid json");
        Assert.Equal(ThemePreference.System, store.Load(5));
    }

    [Fact]
    public void PreferenceStore_UsesAtomicReplacementWithoutLeavingTemporaryFiles()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.True(store.TrySave(19, ThemePreference.Light));
        Assert.True(store.TrySave(19, ThemePreference.Dark));

        Assert.Equal(ThemePreference.Dark, store.Load(19));
        Assert.Equal(new[] { "theme-19.json" },
            Directory.GetFiles(directory.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void PreferenceStore_InvalidStaffIdsAreRejected()
    {
        using var directory = new TemporaryDirectory();
        var store = new ThemePreferenceStore(directory.Path);

        Assert.Throws<ArgumentOutOfRangeException>(() => store.Load(0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => store.TrySave(-1, ThemePreference.Dark));
    }

    [Fact]
    public void PreferenceStore_FailingStorageDoesNotPreventThemeApplication()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(directory.Path);
        string filePath = Path.Combine(directory.Path, "not-a-directory");
        File.WriteAllText(filePath, "occupied");
        var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        using var service = new ThemeService(new ThemePreferenceStore(filePath), monitor, applier);
        service.LoadPreferenceForStaff(12);

        Assert.False(service.SetPreference(ThemePreference.Dark));
        Assert.Equal(ThemePreference.Dark, service.Preference);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.AppliedThemes.Last());
        Assert.Equal("occupied", File.ReadAllText(filePath));
    }

    [Fact]
    public void SystemPreference_FollowsWindowsThemeChanges()
    {
        var applier = new RecordingThemeResourceApplier();
        var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var service = new ThemeService(CreatePreferenceStore(), monitor, applier);
        service.LoadPreferenceForStaff(17);

        Assert.Equal(ThemePreference.System, service.Preference);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        monitor.SetTheme(EffectiveTheme.Dark);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.Equal(EffectiveTheme.Dark, applier.AppliedThemes.Last());
        Assert.True(service.SetPreference(ThemePreference.Dark));
        monitor.SetTheme(EffectiveTheme.Light);
        Assert.Equal(EffectiveTheme.Dark, service.EffectiveTheme);
        Assert.True(service.SetPreference(ThemePreference.Light));
        monitor.SetTheme(EffectiveTheme.Dark);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
    }

    [Fact]
    public void ThemePreference_RestoresPersistedTheme()
    {
        var store = CreatePreferenceStore();
        Assert.True(store.TrySave(4, ThemePreference.Dark));
        Assert.True(store.TrySave(9, ThemePreference.Light));
        Assert.Equal(ThemePreference.Dark, store.Load(4));
        Assert.Equal(ThemePreference.Light, store.Load(9));
    }

    [Fact]
    public void LegacyApplicationPreferenceIsPreservedAndUsedForStaffWithoutSavedChoice()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        string legacyFile = Path.Combine(directory, "theme-preference.txt");
        File.WriteAllText(legacyFile, "Dark");
        var store = new ThemePreferenceStore(Path.Combine(directory, "staff"), legacyFile);

        Assert.Equal(ThemePreference.Dark, store.Load(10));
        Assert.True(store.TrySave(10, ThemePreference.System));
        Assert.Equal(ThemePreference.System, store.Load(10));
        Assert.Equal(ThemePreference.Dark, store.Load(11));
        Assert.Equal("Dark", File.ReadAllText(legacyFile));
    }

    [Fact]
    public void ThemeService_DisposesWindowsThemeMonitor()
    {
        var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
        var applier = new RecordingThemeResourceApplier();
        var service = new ThemeService(CreatePreferenceStore(), monitor, applier);
        service.LoadPreferenceForStaff(3);
        service.Dispose();

        monitor.SetTheme(EffectiveTheme.Dark);
        Assert.Equal(EffectiveTheme.Light, service.EffectiveTheme);
        Assert.True(monitor.IsDisposed);
    }

    [Fact]
    public void WpfResourceApplier_SwitchesActivePaletteDictionary()
    {
        WpfTestHost.Run(() =>
        {
            var resources = new System.Windows.ResourceDictionary();
            var applier = new WpfThemeResourceApplier(resources);
            applier.Apply(EffectiveTheme.Dark);
            Assert.Equal(Color.FromRgb(18, 18, 18),
                ((System.Windows.Media.SolidColorBrush)resources["AppBackground"]).Color);
            applier.Apply(EffectiveTheme.Light);
            Assert.Equal(Color.FromRgb(250, 250, 249),
                ((System.Windows.Media.SolidColorBrush)resources["AppBackground"]).Color);
            Assert.Single(resources.MergedDictionaries);
        });
    }

    [Fact]
    public void LiveChartsWpfControls_UseDynamicBackgroundAsCanvasBackColor()
    {
        WpfTestHost.Run(app =>
        {
            var applier = new WpfThemeResourceApplier(app.Resources);
            var cartesian = new CartesianChart();
            var pie = new PieChart();
            cartesian.SetResourceReference(Control.BackgroundProperty, "SurfaceBackground");
            pie.SetResourceReference(Control.BackgroundProperty, "SurfaceBackground");
            var panel = new StackPanel();
            panel.Children.Add(cartesian);
            panel.Children.Add(pie);
            var window = new System.Windows.Window { Content = panel, Width = 320, Height = 240 };

            try
            {
                window.Show();
                window.UpdateLayout();
                applier.Apply(EffectiveTheme.Light);
                window.UpdateLayout();
                AssertChartBackColor((IChartView)cartesian, Color.FromRgb(255, 255, 255));
                AssertChartBackColor((IChartView)pie, Color.FromRgb(255, 255, 255));

                applier.Apply(EffectiveTheme.Dark);
                window.UpdateLayout();
                AssertChartBackColor((IChartView)cartesian, Color.FromRgb(30, 30, 30));
                AssertChartBackColor((IChartView)pie, Color.FromRgb(30, 30, 30));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Dashboard_ResubscribesOnLoadAndAvoidsDuplicateThemeHandlers()
    {
        WpfTestHost.Run(app =>
        {
            var monitor = new FakeSystemThemeMonitor(EffectiveTheme.Light);
            var service = new ThemeService(
                CreatePreferenceStore(), monitor,
                new WpfThemeResourceApplier(app.Resources));
            var property = typeof(App).GetProperty(nameof(App.ThemeService));
            object? previousService = property!.GetValue(app);
            property.SetValue(app, service);
            try
            {
                var testFactory = new TestClinicDbContextFactory(
                    Path.Combine(
                        Path.GetTempPath(),
                        $"GoldiDashboardTheme_{Guid.NewGuid():N}.db"));
                var dashboard = new DashboardView(testFactory);
                var viewModel = Assert.IsType<DashboardViewModel>(dashboard.DataContext);
                dashboard.ConnectThemeService();
                dashboard.ConnectThemeService();

                int legendPaintUpdates = 0;
                viewModel.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(viewModel.ChartLegendTextPaint))
                    {
                        legendPaintUpdates++;
                    }
                };

                service.SetTemporaryPreference(ThemePreference.Dark);
                Assert.Equal(1, legendPaintUpdates);
                Assert.Equal(ToSkiaColor(AccentColorCatalog.GetColor(
                    AccentColorRole.ChartPrimaryLabel, EffectiveTheme.Dark)),
                    viewModel.ChartLegendTextPaint.Color);

                dashboard.DisconnectThemeService();
                service.SetTemporaryPreference(ThemePreference.Light);
                Assert.Equal(ToSkiaColor(AccentColorCatalog.GetColor(
                    AccentColorRole.ChartPrimaryLabel, EffectiveTheme.Dark)),
                    viewModel.ChartLegendTextPaint.Color);

                dashboard.ConnectThemeService();
                Assert.Equal(ToSkiaColor(AccentColorCatalog.GetColor(
                    AccentColorRole.ChartPrimaryLabel, EffectiveTheme.Light)),
                    viewModel.ChartLegendTextPaint.Color);
                dashboard.DisconnectThemeService();
            }
            finally
            {
                service.Dispose();
                property.SetValue(app, previousService);
            }
        });
    }

    [Fact]
    public void DashboardWindow_UsesTheSharedApplicationPalette()
    {
        WpfTestHost.Run(() =>
        {
            var resources = new System.Windows.ResourceDictionary();
            new WpfThemeResourceApplier(resources).Apply(EffectiveTheme.Dark);
            Assert.Equal(Color.FromRgb(30, 30, 30),
                ((SolidColorBrush)resources["SurfaceBackground"]).Color);
            Assert.Equal(Color.FromRgb(51, 51, 51),
                ((SolidColorBrush)resources["Border"]).Color);
        });
    }

    [Fact]
    public void Dashboard_ThemeSelectorOffersSystemLightAndDark()
    {
        string dashboardXaml = File.ReadAllText(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "DashboardWindow.xaml"));

        Assert.Contains("Header=\"Light\"", dashboardXaml);
        Assert.Contains("Header=\"Dark\"", dashboardXaml);
        Assert.Contains("Header=\"System\"", dashboardXaml);
    }

    [Fact]
    public void AccountDropdown_UsesSharedIconAndHeaderColumns()
    {
        XDocument dashboard = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "DashboardWindow.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace materialDesign = "http://materialdesigninxaml.net/winfx/xaml/themes";

        XElement identityItem = Assert.Single(dashboard.Descendants(presentation + "MenuItem"),
            element => (string?)element.Attribute(xaml + "Name") == "AccountIdentityMenuItem");
        Assert.Equal("12,8", (string?)identityItem.Attribute("Padding"));
        Assert.Equal("{Binding Text, ElementName=AccountIdentityText}",
            (string?)identityItem.Attribute("AutomationProperties.Name"));
        XElement identityHeader = identityItem.Element(presentation + "MenuItem.Header")!
            .Element(presentation + "StackPanel")!;
        Assert.Equal("-32,0,0,0", (string?)identityHeader.Attribute("Margin"));
        XElement avatar = identityHeader.Element(presentation + "Border")!;
        XElement avatarIcon = Assert.Single(avatar.Elements(materialDesign + "PackIcon"));
        AssertSquareSlotIcon(avatarIcon);
        Assert.Equal("32", (string?)avatar.Attribute("Width"));
        Assert.Equal("32", (string?)avatar.Attribute("Height"));
        Assert.Equal("16", (string?)avatar.Attribute("CornerRadius"));
        Assert.Equal("{DynamicResource InteractiveSurfaceHover}",
            (string?)avatar.Attribute("Background"));
        Assert.Equal("Account", (string?)avatarIcon.Attribute("Kind"));
        XElement[] identityText = identityHeader.Elements(presentation + "StackPanel")
            .Single().Elements(presentation + "TextBlock").ToArray();
        Assert.Equal(new[] { "AccountIdentityText", "AccountRoleText" },
            identityText.Select(element => (string?)element.Attribute(xaml + "Name")));
        Assert.Equal("4,0,8,0", (string?)identityHeader.Element(presentation + "StackPanel")!
            .Attribute("Margin"));

        XElement appearanceItem = Assert.Single(dashboard.Descendants(presentation + "MenuItem"),
            element => (string?)element.Attribute("StaysOpenOnClick") == "True"
                && element.Descendants(presentation + "TextBlock")
                    .Any(text => (string?)text.Attribute("Text") == "Appearance"));
        Assert.Equal("Appearance", (string?)appearanceItem.Attribute("AutomationProperties.Name"));
        XElement appearanceHeader = appearanceItem.Element(presentation + "MenuItem.Header")!
            .Element(presentation + "StackPanel")!;
        Assert.Equal("-32,0,0,0", (string?)appearanceHeader.Attribute("Margin"));
        XElement appearanceIcon = appearanceHeader.Element(presentation + "Border")!;
        Assert.Equal("32", (string?)appearanceIcon.Attribute("Width"));
        Assert.Equal("32", (string?)appearanceIcon.Attribute("Height"));
        Assert.Equal("Transparent", (string?)appearanceIcon.Attribute("Background"));
        XElement appearanceGlyph = Assert.Single(appearanceIcon.Elements(materialDesign + "PackIcon"));
        AssertSquareSlotIcon(appearanceGlyph);
        Assert.Equal("{x:Static icons:IconCatalog.Appearance}",
            (string?)appearanceGlyph.Attribute("Kind"));
        Assert.Equal("True", (string?)appearanceItem.Attribute("StaysOpenOnClick"));

        XElement signOutItem = Assert.Single(dashboard.Descendants(presentation + "MenuItem"),
            element => (string?)element.Attribute("Click") == "AccountLogoutMenuItem_Click");
        XElement signOutHeader = signOutItem.Element(presentation + "MenuItem.Header")!
            .Element(presentation + "StackPanel")!;
        Assert.Equal("-32,0,0,0", (string?)signOutHeader.Attribute("Margin"));
        XElement signOutSlot = signOutHeader.Element(presentation + "Border")!;
        Assert.Equal("32", (string?)signOutSlot.Attribute("Width"));
        Assert.Equal("32", (string?)signOutSlot.Attribute("Height"));
        XElement signOutIcon = Assert.Single(signOutSlot.Elements(materialDesign + "PackIcon"));
        AssertSquareSlotIcon(signOutIcon);
        Assert.Equal("{x:Static icons:IconCatalog.SignOut}",
            (string?)signOutIcon.Attribute("Kind"));
        XElement signOutLabel = Assert.Single(signOutHeader.Elements(presentation + "AccessText"));
        Assert.Equal("_Sign out", (string?)signOutLabel.Attribute("Text"));
        Assert.Equal("AccountLogoutMenuItem_Click", (string?)signOutItem.Attribute("Click"));

        XElement accountButton = Assert.Single(dashboard.Descendants(presentation + "Button"),
            element => (string?)element.Attribute(xaml + "Name") == "AccountMenuButton");
        Assert.Equal("{Binding Text, ElementName=AccountButtonNameText}",
            (string?)accountButton.Attribute("AutomationProperties.Name"));
        XElement accountButtonContent = Assert.Single(accountButton.Elements(presentation + "StackPanel"));
        XElement buttonAvatar = Assert.Single(accountButtonContent.Descendants(materialDesign + "PackIcon"),
            element => (string?)element.Attribute("Kind") == "Account");
        AssertSquareSlotIcon(buttonAvatar);
        XElement buttonChevron = Assert.Single(accountButtonContent.Descendants(presentation + "Viewbox"),
            element => element.Elements(materialDesign + "PackIcon")
                .Any(icon => (string?)icon.Attribute("Kind") == "ChevronDown"));
        AssertUniformIconViewbox(buttonChevron, "16");
    }

    private static void AssertUniformIconViewbox(XElement viewbox, string size = "18")
    {
        Assert.Equal(size, (string?)viewbox.Attribute("Width"));
        Assert.Equal(size, (string?)viewbox.Attribute("Height"));
        Assert.Equal("Uniform", (string?)viewbox.Attribute("Stretch"));
        XElement icon = Assert.Single(viewbox.Elements(), element =>
            element.Name.LocalName == "PackIcon");
        Assert.Equal("24", (string?)icon.Attribute("Width"));
        Assert.Equal("24", (string?)icon.Attribute("Height"));
    }

    private static void AssertSquareSlotIcon(XElement icon)
    {
        Assert.Equal("18", (string?)icon.Attribute("Width"));
        Assert.Equal("18", (string?)icon.Attribute("Height"));
        Assert.Equal("Center", (string?)icon.Attribute("HorizontalAlignment"));
        Assert.Equal("Center", (string?)icon.Attribute("VerticalAlignment"));
    }

    [Fact]
    public void DarkPalette_UsesSpecifiedSemanticTokens()
    {
        XDocument palette = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "DarkTheme.xaml"));
        AssertBrush(palette, "AppBackground", "#FF121212");
        AssertBrush(palette, "SurfaceBackground", "#FF1E1E1E");
        AssertBrush(palette, "ElevatedSurface", "#FF262626");
        AssertBrush(palette, "PrimaryText", "#FFF5F5F5");
        AssertBrush(palette, "SecondaryText", "#FFA3A3A3");
        AssertBrush(palette, "Border", "#FF333333");
        AssertBrush(palette, "PrimaryAccent", "#FF0D9488");
        AssertBrush(palette, "AccentHover", "#FF0F766E");
        AssertBrush(palette, "AccentSurface", "#FF262626");
        AssertBrush(palette, "ChartSurface", "#FF1E1E1E");
        AssertBrush(palette, "ChartGrid", "#FF333333");
        AssertBrush(palette, "MetricIconBackground", "#FF262626");
    }

    [Fact]
    public void LightPalette_UsesSpecifiedTealDesignTokens()
    {
        XDocument palette = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "LightTheme.xaml"));

        AssertBrush(palette, "PrimaryAccent", "#FF0D9488");
        AssertBrush(palette, "PrimaryButtonBackground", "#FF0D9488");
        AssertBrush(palette, "PrimaryButtonHover", "#FF0F766E");
        AssertBrush(palette, "PrimaryButtonPressed", "#FF0F766E");
        AssertBrush(palette, "AccentSurface", "#FFCCFBF1");
        AssertBrush(palette, "MetricIconBackground", "#FFF0F0F0");
        AssertBrush(palette, "AppBackground", "#FFFAFAF9");
        AssertBrush(palette, "SurfaceBackground", "#FFFFFFFF");
        AssertBrush(palette, "PrimaryText", "#FF1C1917");
        AssertBrush(palette, "SecondaryText", "#FF78716C");
        AssertBrush(palette, "Border", "#FFE7E5E4");
    }

    [Fact]
    public void Dashboard_UsesSharedThemePalette()
    {
        XDocument dashboard = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Views", "DashboardView.xaml"));

        Assert.DoesNotContain("x:Key=\"PrimaryText\"", dashboard.ToString());
        Assert.DoesNotContain("x:Key=\"ContentBackground\"", dashboard.ToString());
        XElement iconContainerStyle = dashboard.Descendants()
            .Single(element => element.Name.LocalName == "Style"
                && (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))
                    == "SummaryIconContainerStyle");
        Assert.Contains("{DynamicResource MetricIconBackground}", iconContainerStyle.ToString());
        Assert.DoesNotContain("DrawMarginFrame", dashboard.ToString());
        Assert.Contains("Background=\"{DynamicResource SurfaceBackground}\"", dashboard.ToString());
    }

    [Fact]
    public void DashboardSemanticAccentColorsRemainDistinct()
    {
        Assert.Equal(Color.FromRgb(21, 101, 192),
            AccentColorCatalog.GetColor(AccentColorRole.PatientMetric, EffectiveTheme.Light));
        Assert.Equal(Color.FromRgb(0, 105, 92),
            AccentColorCatalog.GetColor(AccentColorRole.PrenatalChart, EffectiveTheme.Light));
        Assert.Equal(Color.FromRgb(180, 83, 9),
            AccentColorCatalog.GetColor(AccentColorRole.AppointmentScheduled, EffectiveTheme.Light));
        Assert.Equal(4, new[]
        {
            AccentColorCatalog.GetColor(AccentColorRole.PatientMetric, EffectiveTheme.Dark),
            AccentColorCatalog.GetColor(AccentColorRole.ActivePregnancyMetric, EffectiveTheme.Dark),
            AccentColorCatalog.GetColor(AccentColorRole.AppointmentMetric, EffectiveTheme.Dark),
            AccentColorCatalog.GetColor(AccentColorRole.PrenatalVisitMetric, EffectiveTheme.Dark)
        }.Distinct().Count());
    }

    [Fact]
    public void DarkChartColorsAdaptWhileSemanticSeriesColorsStayDistinct()
    {
        Assert.Equal(Color.FromRgb(245, 245, 245),
            AccentColorCatalog.GetColor(AccentColorRole.ChartPrimaryLabel, EffectiveTheme.Dark));
        Assert.Equal(Color.FromRgb(30, 30, 30),
            AccentColorCatalog.GetColor(AccentColorRole.ChartSurface, EffectiveTheme.Dark));
        Assert.Equal(AccentColorCatalog.GetColor(AccentColorRole.PatientMetric, EffectiveTheme.Light),
            AccentColorCatalog.GetColor(AccentColorRole.PatientMetric, EffectiveTheme.Dark));
    }

    [Fact]
    public void SharedControlsUseTealAccentResources()
    {
        string styles = File.ReadAllText(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "ControlStyles.xaml"));

        Assert.Contains("TargetType=\"Hyperlink\"", styles);
        Assert.Contains("DynamicResource PrimaryAccent", styles);
        Assert.Contains("DynamicResource FocusBorder", styles);
    }

    private static void AssertBrush(XDocument document, string key, string expectedColor)
    {
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement brush = Assert.Single(document.Descendants(),
            element => (string?)element.Attribute(xaml + "Key") == key);
        Assert.Equal(expectedColor, (string?)brush.Attribute("Color"));
    }

    private static void AssertChartBackColor(IChartView chart, Color expected)
    {
        Assert.Equal(expected.R, chart.BackColor.R);
        Assert.Equal(expected.G, chart.BackColor.G);
        Assert.Equal(expected.B, chart.BackColor.B);
        Assert.Equal(expected.A, chart.BackColor.A);
    }

    private static SkiaSharp.SKColor ToSkiaColor(Color color) =>
        new(color.R, color.G, color.B, color.A);

    private static ThemePreferenceStore CreatePreferenceStore() =>
        new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
}
