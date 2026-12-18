using System.Xml.Linq;

namespace MaternityManagementSystem.Tests;

public sealed class DashboardDeliveriesCardXamlTests
{
    [Fact]
    public void DashboardPatientCountCardIsLabeledActivePatients()
    {
        string path = Path.Combine(
            FindRepositoryRoot(),
            "MaternityManagementSystem",
            "Views",
            "DashboardView.xaml");
        XDocument document = XDocument.Load(path);
        XNamespace presentation =
            "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        XElement cardLabel = Assert.Single(
            document.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "Active Patients");

        XElement card = Assert.IsType<XElement>(
            cardLabel.Ancestors(presentation + "Border").FirstOrDefault());

        Assert.Contains(
            card.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "{Binding TotalPatients}");
    }

    [Fact]
    public void DashboardContainsDeliveriesCardBoundToMonthlyStatistic()
    {
        string path = Path.Combine(
            FindRepositoryRoot(),
            "MaternityManagementSystem",
            "Views",
            "DashboardView.xaml");
        XDocument document = XDocument.Load(path);
        XNamespace presentation =
            "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        XElement cardLabel = Assert.Single(
            document.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "Deliveries This Month");

        XElement card = Assert.IsType<XElement>(
            cardLabel.Ancestors(presentation + "Border").FirstOrDefault());

        Assert.Contains(
            card.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("Text") ==
                "{Binding DeliveriesThisMonth}");

        Assert.Equal(
            "5",
            (string?)document.Descendants(presentation + "UniformGrid")
                .Single()
                .Attribute("Columns"));
    }

    private static string FindRepositoryRoot(
        [System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        string sourceDirectory = Path.GetDirectoryName(sourceFile) ??
            throw new DirectoryNotFoundException(
                "The test source directory is unavailable.");
        DirectoryInfo? directory = new(sourceDirectory);

        while (directory is not null &&
               !File.Exists(Path.Combine(
                   directory.FullName,
                   "MaternityManagementSystem.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException(
            "Could not locate the solution root from the test source file.");
    }
}
