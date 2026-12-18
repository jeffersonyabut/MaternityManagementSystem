using System.Xml.Linq;

namespace MaternityManagementSystem.Tests;

public sealed class StaffManagementStatusBadgeTests
{
    private static readonly XNamespace Presentation =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml =
        "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void StaffStatusBadge_UsesTransparentBackgroundAndThemeAwareOutlines()
    {
        XDocument view = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Views", "StaffManagementView.xaml"));
        XElement badge = Assert.Single(view.Descendants(Presentation + "Border"), element =>
            (string?)element.Attribute(Xaml + "Name") == "StatusBadge");
        XElement activeText = Assert.Single(view.Descendants(Presentation + "TextBlock"), element =>
            (string?)element.Attribute(Xaml + "Name") == "StatusText");
        XElement inactiveTrigger = Assert.Single(view.Descendants(Presentation + "DataTrigger"), element =>
            (string?)element.Attribute("Value") == "False"
            && (string?)element.Attribute("Binding") == "{Binding IsActive}");

        Assert.Equal("Transparent", (string?)badge.Attribute("Background"));
        Assert.Equal("{DynamicResource StaffActiveStatusAccent}",
            (string?)badge.Attribute("BorderBrush"));
        Assert.Equal("1", (string?)badge.Attribute("BorderThickness"));
        Assert.Equal("12", (string?)badge.Attribute("CornerRadius"));
        Assert.Equal("10,5", (string?)badge.Attribute("Padding"));
        Assert.Equal("Active", (string?)activeText.Attribute("Text"));
        Assert.Equal("{DynamicResource StaffActiveStatusAccent}",
            (string?)activeText.Attribute("Foreground"));

        var setters = inactiveTrigger.Elements(Presentation + "Setter")
            .ToDictionary(setter => (string)setter.Attribute("Property")!,
                setter => (string?)setter.Attribute("Value"));
        Assert.Equal("{DynamicResource StaffInactiveStatusAccent}", setters["BorderBrush"]);
        Assert.Equal("{DynamicResource StaffInactiveStatusAccent}", setters["Foreground"]);
        Assert.Equal("Inactive", setters["Text"]);
        Assert.DoesNotContain("Background", setters.Keys);
    }

    [Theory]
    [InlineData("LightTheme.xaml", "#FF2E7D32", "#FFC62828")]
    [InlineData("DarkTheme.xaml", "#FF81C784", "#FFEF9A9A")]
    public void StaffStatusAccents_AreDistinctAndReadableByTheme(
        string paletteFile, string activeColor, string inactiveColor)
    {
        XDocument palette = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", paletteFile));

        Assert.Equal(activeColor, ResourceColor(palette, "StaffActiveStatusAccent"));
        Assert.Equal(inactiveColor, ResourceColor(palette, "StaffInactiveStatusAccent"));
        Assert.NotEqual(activeColor, inactiveColor);
    }

    [Fact]
    public void SharedTableActionButtonStyle_IsCompactOutlinedAndKeptOnHover()
    {
        XDocument controls = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "ControlStyles.xaml"));
        XElement style = Assert.Single(controls.Descendants(Presentation + "Style"), element =>
            (string?)element.Attribute(Xaml + "Key") == "GoldiTableActionButtonStyle");
        var setters = style.Elements(Presentation + "Setter")
            .ToDictionary(setter => (string)setter.Attribute("Property")!,
                setter => (string?)setter.Attribute("Value"));

        Assert.Null(style.Attribute("BasedOn"));
        Assert.Equal("28", setters["Height"]);
        Assert.Equal("28", setters["MinHeight"]);
        Assert.Equal("28", setters["MaxHeight"]);
        Assert.Equal("Transparent", setters["Background"]);
        Assert.Equal("{DynamicResource TableActionButtonBorder}", setters["BorderBrush"]);
        Assert.Equal("1", setters["BorderThickness"]);
        Assert.Equal("Center", setters["HorizontalAlignment"]);

        XElement template = Assert.Single(controls.Descendants(Presentation + "ControlTemplate"), element =>
            (string?)element.Attribute(Xaml + "Key") == "GoldiTableActionButtonTemplate");
        XElement chrome = Assert.Single(template.Elements(Presentation + "Border"));
        Assert.Equal("4", (string?)chrome.Attribute("CornerRadius"));
        Assert.Equal("{TemplateBinding BorderThickness}",
            (string?)chrome.Attribute("BorderThickness"));

        XElement hover = Assert.Single(style.Descendants(Presentation + "Trigger"), element =>
            (string?)element.Attribute("Property") == "IsMouseOver"
            && (string?)element.Attribute("Value") == "True");
        var hoverSetters = hover.Elements(Presentation + "Setter")
            .ToDictionary(setter => (string)setter.Attribute("Property")!,
                setter => (string?)setter.Attribute("Value"));
        Assert.Equal("{DynamicResource TableActionButtonHoverBackground}", hoverSetters["Background"]);
        Assert.Equal("{DynamicResource TableActionButtonBorder}", hoverSetters["BorderBrush"]);
        XElement pressed = Assert.Single(style.Descendants(Presentation + "Trigger"), element =>
            (string?)element.Attribute("Property") == "IsPressed"
            && (string?)element.Attribute("Value") == "True");
        Assert.Equal(hoverSetters["Background"],
            (string?)Assert.Single(pressed.Elements(Presentation + "Setter"), element =>
                (string?)element.Attribute("Property") == "Background").Attribute("Value"));

        string[] tableViews =
        ["StaffManagementView.xaml", "AppointmentOverviewView.xaml", "PatientListView.xaml"];
        int totalButtons = 0;
        foreach (string viewFile in tableViews)
        {
            XDocument view = XDocument.Load(Path.Combine(
                ProjectRoot, "MaternityManagementSystem", "Views", viewFile));
            var buttons = view.Descendants(Presentation + "Button")
                .Where(button => (string?)button.Attribute("Style") ==
                    "{StaticResource GoldiTableActionButtonStyle}")
                .ToArray();
            Assert.NotEmpty(buttons);
            Assert.All(buttons, button => Assert.Null(button.Attribute("MinHeight")));
            Assert.All(buttons, button => Assert.Null(button.Attribute("Width")));
            totalButtons += buttons.Length;
        }

        Assert.Equal(7, totalButtons);
    }

    [Theory]
    [InlineData("LightTheme.xaml", "#FFF5F5F4", "#FFD6D3D1")]
    [InlineData("DarkTheme.xaml", "#FF303030", "#FF525252")]
    public void TableActionButtonHoverResources_AreThemeAware(
        string paletteFile, string hoverColor, string borderColor)
    {
        XDocument palette = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", paletteFile));

        Assert.Equal(hoverColor, ResourceColor(palette, "TableActionButtonHoverBackground"));
        Assert.Equal(borderColor, ResourceColor(palette, "TableActionButtonBorder"));
    }

    [Fact]
    public void PatientListLightRowHover_ContrastsWithSharedActionButtonFill()
    {
        XDocument view = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Views", "PatientListView.xaml"));
        XElement grid = Assert.Single(view.Descendants(Presentation + "DataGrid"));
        Assert.Equal("{StaticResource GoldiPatientDataGridRowStyle}",
            (string?)grid.Attribute("RowStyle"));

        XDocument controls = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "ControlStyles.xaml"));
        XElement rowStyle = Assert.Single(controls.Descendants(Presentation + "Style"), element =>
            (string?)element.Attribute(Xaml + "Key") == "GoldiPatientDataGridRowStyle");
        Assert.Equal("{StaticResource GoldiDataGridRowStyle}",
            (string?)rowStyle.Attribute("BasedOn"));
        XElement rowHover = Assert.Single(rowStyle.Descendants(Presentation + "Trigger"), element =>
            (string?)element.Attribute("Property") == "IsMouseOver"
            && (string?)element.Attribute("Value") == "True");
        Assert.Equal("{DynamicResource AccentSurface}",
            (string?)Assert.Single(rowHover.Elements(Presentation + "Setter"), element =>
                (string?)element.Attribute("Property") == "Background").Attribute("Value"));

        XDocument lightTheme = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Themes", "LightTheme.xaml"));
        Assert.Equal("#FFF5F5F4", ResourceColor(lightTheme, "TableActionButtonHoverBackground"));
        Assert.Equal("#FFCCFBF1", ResourceColor(lightTheme, "AccentSurface"));
        Assert.NotEqual(ResourceColor(lightTheme, "TableActionButtonHoverBackground"),
            ResourceColor(lightTheme, "AccentSurface"));
    }

    [Fact]
    public void StaffManagementRowActions_UseAppointmentOverviewSpacing()
    {
        XDocument staffView = XDocument.Load(Path.Combine(
            ProjectRoot, "MaternityManagementSystem", "Views", "StaffManagementView.xaml"));
        XElement actionColumn = Assert.Single(staffView.Descendants(Presentation + "DataGridTemplateColumn"),
            element => (string?)element.Attribute("Header") == "ACTIONS");
        XElement actionPanel = Assert.Single(actionColumn
            .Element(Presentation + "DataGridTemplateColumn.CellTemplate")!
            .Element(Presentation + "DataTemplate")!
            .Elements(Presentation + "StackPanel"));
        XElement[] buttons = actionPanel.Elements(Presentation + "Button").ToArray();

        Assert.Equal(new string?[] { "Edit", "Activate", "Deactivate", "Reset Password" },
            buttons.Select(button => (string?)button.Attribute("Content")));
        Assert.Null(buttons[0].Attribute("Margin"));
        Assert.All(buttons.Skip(1), button =>
        {
            Assert.Equal("4,0,0,0", (string?)button.Attribute("Margin"));
            Assert.Equal("{StaticResource GoldiTableActionButtonStyle}",
                (string?)button.Attribute("Style"));
        });
    }

    private static string? ResourceColor(XDocument document, string key) =>
        (string?)Assert.Single(document.Descendants(Presentation + "SolidColorBrush"), element =>
            (string?)element.Attribute(Xaml + "Key") == key).Attribute("Color");
}
