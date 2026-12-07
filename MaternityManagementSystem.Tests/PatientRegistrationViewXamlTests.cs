using System.Xml.Linq;

namespace MaternityManagementSystem.Tests;

public sealed class PatientRegistrationViewXamlTests
{
    [Fact]
    public void RegistrationViewDoesNotExposeSexOrGenderSelection()
    {
        string path = Path.Combine(FindRepositoryRoot(),
            "MaternityManagementSystem", "Views", "PatientRegistrationView.xaml");
        XDocument document = XDocument.Load(path);
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        Assert.DoesNotContain(document.Descendants(presentation + "ComboBox"), element =>
            ((string?)element.Attribute("SelectedItem"))?.Contains("Sex", StringComparison.OrdinalIgnoreCase) == true ||
            ((string?)element.Attribute("SelectedValue"))?.Contains("Gender", StringComparison.OrdinalIgnoreCase) == true);
        Assert.DoesNotContain(document.Descendants(presentation + "TextBlock"), element =>
            ((string?)element.Attribute("Text"))?.Contains("Gender", StringComparison.OrdinalIgnoreCase) == true ||
            ((string?)element.Attribute("Text"))?.Contains("Sex", StringComparison.OrdinalIgnoreCase) == true);
    }

    private static string FindRepositoryRoot(
        [System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        string sourceDirectory = Path.GetDirectoryName(sourceFile) ??
            throw new DirectoryNotFoundException("The test source directory is unavailable.");
        DirectoryInfo? directory = new(sourceDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "MaternityManagementSystem.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException(
            "Could not locate the solution root from the test source file.");
    }
}
