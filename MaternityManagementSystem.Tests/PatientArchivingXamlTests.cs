using System.Xml.Linq;

namespace MaternityManagementSystem.Tests;

public sealed class PatientArchivingXamlTests
{
    [Fact]
    public void PatientManagementDefaultsToActiveListAndUsesToolbarNavigation()
    {
        XDocument view = XDocument.Load(PathFor("Views", "PatientsView.xaml"));
        XDocument patientList = XDocument.Load(PathFor("Views", "PatientListView.xaml"));
        XDocument archivedList = XDocument.Load(PathFor("Views", "ArchivedPatientListView.xaml"));
        XDocument styles = XDocument.Load(PathFor("Themes", "ControlStyles.xaml"));
        string patientsCodeBehind = File.ReadAllText(PathFor("Views", "PatientsView.xaml.cs"));
        string patientListCodeBehind = File.ReadAllText(PathFor("Views", "PatientListView.xaml.cs"));
        string archivedListCodeBehind = File.ReadAllText(PathFor("Views", "ArchivedPatientListView.xaml.cs"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.DoesNotContain(view.Descendants(presentation + "TabControl"), _ => true);
        Assert.DoesNotContain(view.Descendants(presentation + "TabItem"), _ => true);
        XElement patientContent = Assert.Single(view.Descendants(), item =>
            (string?)item.Attribute(xaml + "Name") == "PatientListContent");
        XElement archiveContent = Assert.Single(view.Descendants(), item =>
            (string?)item.Attribute(xaml + "Name") == "ArchivedPatientListContent");
        Assert.Null(patientContent.Attribute("Visibility"));
        Assert.Equal("Collapsed", (string?)archiveContent.Attribute("Visibility"));
        Assert.Single(view.Descendants(), item =>
            (string?)item.Attribute(xaml + "Name") == "PatientRegistrationContent");
        Assert.Contains("PatientListContent.Visibility = Visibility.Collapsed", patientsCodeBehind);
        Assert.Contains("ArchivedPatientListContent.Visibility = Visibility.Visible", patientsCodeBehind);
        Assert.Contains("PatientListContent.Visibility = Visibility.Visible", patientsCodeBehind);

        XElement headerActions = Assert.Single(patientList.Descendants(presentation + "StackPanel"), panel =>
            (string?)panel.Attribute("Orientation") == "Horizontal" &&
            panel.Elements(presentation + "Button").Any(button => (string?)button.Attribute(xaml + "Name") == "HomeButton"));
        string[] actionNames = headerActions.Elements(presentation + "Button")
            .Select(button => (string?)button.Attribute(xaml + "Name") ?? string.Empty).ToArray();
        Assert.Equal(new[] { "HomeButton", "ArchivedPatientsButton", "RegisterPatientButton" }, actionNames);
        XElement archivedButton = Assert.Single(headerActions.Elements(presentation + "Button"), button =>
            (string?)button.Attribute(xaml + "Name") == "ArchivedPatientsButton");
        Assert.Equal("ArchivedPatientsButton_Click", (string?)archivedButton.Attribute("Click"));
        Assert.Contains("ArchivedPatientsRequested?.Invoke(this, EventArgs.Empty)", patientListCodeBehind);
        Assert.Equal("{StaticResource GoldiSecondaryButtonStyle}", (string?)archivedButton.Attribute("Style"));
        Assert.Equal("40", (string?)archivedButton.Attribute("Height"));
        Assert.Equal("12,7", (string?)archivedButton.Attribute("Padding"));
        Assert.Equal("PatientListView_ArchivedPatientsRequested", (string?)patientContent.Attribute("ArchivedPatientsRequested"));

        XElement returnButton = Assert.Single(archivedList.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "Back to Active Patients");
        Assert.Equal("ActivePatientsButton_Click", (string?)returnButton.Attribute("Click"));
        Assert.Contains("ActivePatientsRequested?.Invoke(this, EventArgs.Empty)", archivedListCodeBehind);
        Assert.Equal("{StaticResource GoldiSecondaryButtonStyle}", (string?)returnButton.Attribute("Style"));
        Assert.Equal("ArchivedPatientListView_ActivePatientsRequested", (string?)archiveContent.Attribute("ActivePatientsRequested"));
        Assert.Contains("ArchivedPatientListContent.Visibility = Visibility.Collapsed", patientsCodeBehind);
        XElement secondaryStyle = Assert.Single(styles.Descendants(presentation + "Style"), style =>
            (string?)style.Attribute(xaml + "Key") == "GoldiSecondaryButtonStyle");
        Assert.Contains(secondaryStyle.Elements(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "Background" &&
            (string?)setter.Attribute("Value") == "{DynamicResource SecondaryButtonBackground}");
        foreach (string themeFile in new[] { "LightTheme.xaml", "DarkTheme.xaml" })
        {
            XDocument theme = XDocument.Load(PathFor("Themes", themeFile));
            XElement brush = Assert.Single(theme.Descendants(presentation + "SolidColorBrush"), item =>
                (string?)item.Attribute(xaml + "Key") == "SecondaryButtonBackground");
            Assert.StartsWith("#FF", (string?)brush.Attribute("Color") ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ArchivedPatientListShowsArchiveMetadataAndRestoreAction()
    {
        XDocument view = XDocument.Load(PathFor("Views", "ArchivedPatientListView.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        Assert.Contains(view.Descendants(presentation + "DataGridTextColumn"),
            column => (string?)column.Attribute("Header") == "Archived Date");
        Assert.Contains(view.Descendants(presentation + "DataGridTextColumn"),
            column => (string?)column.Attribute("Header") == "Archive Reason");
        Assert.Contains(view.Descendants(presentation + "Button"),
            button => (string?)button.Attribute("Content") == "Restore");
    }

    [Fact]
    public void ArchivedPatientListReusesSharedOpaqueTableAndButtonStyles()
    {
        XDocument view = XDocument.Load(PathFor("Views", "ArchivedPatientListView.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement grid = Assert.Single(view.Descendants(presentation + "DataGrid"));
        Assert.Equal("{StaticResource GoldiDataGridStyle}", (string?)grid.Attribute("Style"));
        Assert.Equal("{StaticResource GoldiPatientDataGridRowStyle}", (string?)grid.Attribute("RowStyle"));
        XDocument activeView = XDocument.Load(PathFor("Views", "PatientListView.xaml"));
        XElement activeGrid = Assert.Single(activeView.Descendants(presentation + "DataGrid"));
        Assert.Equal((string?)activeGrid.Attribute("RowStyle"), (string?)grid.Attribute("RowStyle"));
        Assert.Contains(view.Descendants(presentation + "Border"), border =>
            (string?)border.Attribute("Style") == "{StaticResource GoldiDataGridContainerStyle}");
        Assert.All(view.Descendants(presentation + "DataGridTextColumn"), column =>
            Assert.Equal("{StaticResource GoldiDataGridCenteredHeaderStyle}", (string?)column.Attribute("HeaderStyle")));

        Assert.DoesNotContain(view.Descendants(presentation + "Style"), style =>
            (string?)style.Attribute(xaml + "Key") == "ArchivedPatientTableActionButtonStyle");
        Assert.All(view.Descendants(presentation + "Button").Where(button =>
                (string?)button.Attribute("Content") is "View" or "Restore"),
            button =>
            {
                Assert.Equal("{StaticResource GoldiTableActionButtonStyle}", (string?)button.Attribute("Style"));
                Assert.Equal("8,2", (string?)button.Attribute("Padding"));
                Assert.Equal("10", (string?)button.Attribute("FontSize"));
            });
        XElement activeAction = Assert.Single(activeView.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "Open Profile");
        Assert.Equal((string?)activeAction.Attribute("Style"),
            (string?)view.Descendants(presentation + "Button").First(button => (string?)button.Attribute("Content") == "View").Attribute("Style"));
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "Search" &&
            (string?)button.Attribute("Style") == "{StaticResource GoldiPrimaryButtonStyle}");
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Click") == "Previous_Click");
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Click") == "Next_Click");

    }

    [Fact]
    public void PrenatalVisitAndVitalSignViewsHideWriteActionsForArchivedPatients()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XDocument visits = XDocument.Load(PathFor("Views", "PrenatalVisitView.xaml"));
        XDocument vitals = XDocument.Load(PathFor("Views", "VitalSignsView.xaml"));

        AssertWriteActionIsArchivedOnly(visits, "+ Add Visit", presentation);
        AssertWriteActionIsArchivedOnly(visits, "Edit", presentation);
        AssertWriteActionIsArchivedOnly(vitals, "+ Record Vital Signs", presentation);
        AssertWriteActionIsArchivedOnly(vitals, "Edit", presentation);
        AssertWriteActionIsArchivedOnly(vitals, "Archive", presentation);
        Assert.Contains(vitals.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "History");
        Assert.Contains(visits.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "Generate Visit Report");

        static void AssertWriteActionIsArchivedOnly(XDocument document, string content, XNamespace p)
        {
            XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
            XElement action = Assert.Single(document.Descendants(p + "Button"), button =>
                (string?)button.Attribute("Content") == content);
            Assert.Equal("{StaticResource ArchivedPatientWriteActionStyle}", (string?)action.Attribute("Style"));
            XElement style = Assert.Single(document.Descendants(p + "Style"), item =>
                (string?)item.Attribute(xamlNs + "Key") == "ArchivedPatientWriteActionStyle");
            Assert.Contains(style.Descendants(p + "DataTrigger"), trigger =>
                (string?)trigger.Attribute("Value") == "True");
            Assert.Contains(style.Descendants(p + "Setter"), setter =>
                (string?)setter.Attribute("Property") == "Visibility" &&
                (string?)setter.Attribute("Value") == "Collapsed");
        }
    }

    [Fact]
    public void PatientProfileProvidesArchiveAndRestoreActions()
    {
        XDocument view = XDocument.Load(PathFor("Views", "PatientProfileView.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        Assert.Contains(view.Descendants(presentation + "Button"),
            button => (string?)button.Attribute("Content") == "Archive Patient");
        Assert.Contains(view.Descendants(presentation + "Button"),
            button => (string?)button.Attribute("Content") == "Restore Patient");
    }

    [Fact]
    public void PatientArchiveAndRestoreDialoguesUseStaffFriendlyMessages()
    {
        string codeBehind = File.ReadAllText(PathFor("Views", "PatientProfileView.xaml.cs"));
        string dialogCodeBehind = File.ReadAllText(PathFor("Dialogs", "CustomDialog.xaml.cs"));
        string dialogXaml = File.ReadAllText(PathFor("Dialogs", "CustomDialog.xaml"));

        Assert.Contains("Archiving this patient will remove them from Active Patients", codeBehind);
        Assert.Contains("pregnancy history, appointments, and medical records will remain available in Archived Patients", codeBehind);
        Assert.Contains("inputLabel: \"Reason for archiving\"", codeBehind);
        Assert.Contains("Enter the reason for archiving this patient...", codeBehind);
        Assert.Contains("Please enter a reason before continuing.", dialogCodeBehind);
        Assert.Contains("This patient still has an ongoing pregnancy", codeBehind);
        Assert.Contains("This patient has upcoming appointments", codeBehind);
        Assert.Contains("This patient has been archived successfully and is now available in Archived Patients.", codeBehind);
        Assert.Contains("This patient will be moved back to Active Patients", codeBehind);
        Assert.Contains("This patient has been restored successfully and is now available in Active Patients.", codeBehind);
        Assert.Contains("We couldn't archive this patient right now. Please try again.", codeBehind);
        Assert.Contains("We couldn't restore this patient right now. Please try again.", codeBehind);
        Assert.Contains("We couldn't restore this patient right now. Please try again.",
            File.ReadAllText(PathFor("Views", "ArchivedPatientListView.xaml.cs")));
        Assert.Contains("InputLabelText", dialogXaml);
    }

    [Fact]
    public void ArchivedPatientRestrictionsUseClearRestoreInstructions()
    {
        string[] serviceFiles =
        {
            "PatientService.cs", "PregnancyService.cs", "LaboratoryResultService.cs",
            "PrenatalVisitService.cs", "VitalSignService.cs"
        };
        string allMessages = string.Join("\n", serviceFiles.Select(file =>
            File.ReadAllText(PathFor("Services", file))));
        Assert.Contains("This patient is archived. Restore the patient before making changes.", allMessages);
        Assert.Contains("This patient is archived. Restore the patient before adding a new pregnancy record.", allMessages);
        Assert.Contains("This patient is archived. Restore the patient before adding new laboratory results.", allMessages);
        Assert.Contains("This patient is archived. Restore the patient before recording a new visit.", allMessages);
        Assert.Contains("This patient is archived. Restore the patient before recording new vital signs.", allMessages);
    }

    [Fact]
    public void ArchivedProfileHidesAddActionsAndKeepsHistoricalRecordLists()
    {
        XDocument view = XDocument.Load(PathFor("Views", "PatientProfileView.xaml"));
        string codeBehind = File.ReadAllText(PathFor("Views", "PatientProfileView.xaml.cs"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute(xaml + "Name") == "AddPregnancyActionButton");
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute(xaml + "Name") == "AddLaboratoryResultActionButton");
        Assert.Contains("AddPregnancyActionButton.Visibility", codeBehind);
        Assert.Contains("AddLaboratoryResultActionButton.Visibility", codeBehind);
        Assert.Contains("Visibility.Collapsed", codeBehind);
        Assert.Contains(view.Descendants(presentation + "ItemsControl"), control =>
            (string?)control.Attribute("ItemsSource") == "{Binding Pregnancies}");
        Assert.Contains(view.Descendants(presentation + "ItemsControl"), control =>
            (string?)control.Attribute("ItemsSource") == "{Binding LaboratoryResults}");
        Assert.Contains("RestorePatientActionButton.Visibility", codeBehind);
        XElement writeActionStyle = Assert.Single(view.Descendants(presentation + "Style"), style =>
            (string?)style.Attribute(xaml + "Key") == "ArchivedProfileWriteActionStyle");
        Assert.Contains(writeActionStyle.Descendants(presentation + "Setter"), setter =>
            (string?)setter.Attribute("Property") == "Visibility" &&
            (string?)setter.Attribute("Value") == "Collapsed");
        Assert.All(view.Descendants(presentation + "Button").Where(button =>
                (string?)button.Attribute("Content") is "Edit" or "Archive"),
            button => Assert.Equal("{StaticResource ArchivedProfileWriteActionStyle}",
                (string?)button.Attribute("Style")));

        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "+ Add Pregnancy Record");
        Assert.Contains(view.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute("Content") == "+ Add Laboratory Result");
    }

    private static string PathFor(params string[] parts)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "MaternityManagementSystem.slnx")))
            directory = Directory.GetParent(directory)?.FullName;
        if (directory is null)
            directory = Directory.GetCurrentDirectory();
        string path = Path.Combine(directory, "MaternityManagementSystem");
        foreach (string part in parts)
            path = Path.Combine(path, part);
        return path;
    }
}
