using System.Xml.Linq;

namespace MaternityManagementSystem.Tests;

public sealed class DeviceMeasurementDialogXamlTests
{
    [Fact]
    public void StageThreeShowsOnlyFourMeasurementLabelsAndBoundValues()
    {
        string path = Path.Combine(FindRepositoryRoot(),
            "MaternityManagementSystem", "Views", "DeviceMeasurementDialog.xaml");
        XDocument document = XDocument.Load(path);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        XElement preview = Assert.Single(document.Descendants(presentation + "StackPanel"),
            element => (string?)element.Attribute("Visibility") is { } binding &&
                binding.Contains("IsPreviewStageVisible", StringComparison.Ordinal));
        string[] labels = preview.Descendants(presentation + "TextBlock")
            .Select(element => (string?)element.Attribute("Text"))
            .OfType<string>()
            .Where(text => !text.StartsWith("{Binding", StringComparison.Ordinal))
            .ToArray();

        Assert.Contains("Heart Rate (BPM)", labels);
        Assert.Contains("SpO₂ (%)", labels);
        Assert.Contains("Temperature (°C)", labels);
        Assert.Contains("Blood Pressure (mmHg)", labels);
        Assert.Contains(preview.Descendants(presentation + "TextBlock"), element =>
            ((string?)element.Attribute("Text"))?.Contains("Binding HeartRate", StringComparison.Ordinal) == true);
        Assert.Contains(preview.Descendants(presentation + "TextBlock"), element =>
            ((string?)element.Attribute("Text"))?.Contains("Binding Spo2", StringComparison.Ordinal) == true);
        Assert.Contains(preview.Descendants(presentation + "TextBlock"), element =>
            ((string?)element.Attribute("Text"))?.Contains("Binding ObjectTemperature", StringComparison.Ordinal) == true);
        Assert.Contains(preview.Descendants(presentation + "Run"), element =>
            ((string?)element.Attribute("Text"))?.Contains("SimulatedSystolicBloodPressure", StringComparison.Ordinal) == true);
        Assert.Contains(preview.Descendants(presentation + "Run"), element =>
            ((string?)element.Attribute("Text"))?.Contains("SimulatedDiastolicBloodPressure", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(labels, text => text.Contains("ACTUAL", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("SIMULATED", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("DEMONSTRATION", StringComparison.OrdinalIgnoreCase));
    }

    private static string FindRepositoryRoot(
        [System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        string sourceDirectory = Path.GetDirectoryName(sourceFile) ??
            throw new DirectoryNotFoundException("The XAML test source directory is unavailable.");
        DirectoryInfo? directory = new(sourceDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "MaternityManagementSystem.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException(
            "Could not locate the solution root from the XAML test source file.");
    }
}
