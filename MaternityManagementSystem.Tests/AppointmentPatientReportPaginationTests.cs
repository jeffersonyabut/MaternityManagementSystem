using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Views;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Tests;

public sealed class AppointmentPatientReportPaginationTests
{
    [Fact]
    public void Appointment_report_preserves_order_long_content_and_continuation_context()
    {
        RunOnSta(() =>
        {
            var report = new AppointmentReport { GeneratedAtUtc = DateTime.UtcNow };
            var document = Compose<AppointmentReportView>(report);
            Assert.Contains("NO APPOINTMENTS FOUND", Text(document));

            report.Appointments.AddRange([
                new Appointment { Id = 1, PatientId = 1, AppointmentDate = new DateOnly(2026, 1, 2), StartTime = new TimeOnly(9, 0), Patient = Patient("PT-001", "Ada", "One"), Purpose = "Purpose first", Status = "Scheduled" },
                new Appointment { Id = 2, PatientId = 2, AppointmentDate = new DateOnly(2026, 1, 3), StartTime = new TimeOnly(10, 0), Patient = Patient("PT-002", string.Concat(Enumerable.Repeat("LongGivenName ", 90)), "LongFamilyName"), Purpose = "Purpose second " + string.Concat(Enumerable.Repeat("complete appointment purpose detail ", 1300)), Status = "Confirmed" }
            ]);
            document = Compose<AppointmentReportView>(report);
            var all = Text(document);
            Assert.True(document.Pages.Count > 1);
            Assert.True(all.IndexOf("Purpose first", StringComparison.Ordinal) < all.IndexOf("Purpose second", StringComparison.Ordinal));
            Assert.Contains("PT-002", all);
            Assert.Contains("LongGivenName", all);
            Assert.Contains("LongFamilyName", all);
            Assert.Contains("APPOINTMENT RECORDS · CONTINUED", all);
            AssertColumnContains(document, 590, "Purpose second " + string.Concat(Enumerable.Repeat("complete appointment purpose detail ", 1300)), "Purpose");
            AssertDocumentSafe(document, "Purpose", "Patient No.");
        });
    }

    [Fact]
    public void Patient_master_list_measures_rows_and_splits_long_identity_contact_and_address()
    {
        RunOnSta(() =>
        {
            var report = new PatientMasterListReport { GeneratedAtUtc = DateTime.UtcNow };
            var document = Compose<PatientMasterListReportView>(report);
            Assert.Contains("No matching patient records found.", Text(document));

            var longPatient = Patient("PT-002", string.Concat(Enumerable.Repeat("LongGivenName ", 90)), "LongFamilyName");
            longPatient.ContactNumber = string.Concat(Enumerable.Repeat("+639171234567 ", 120));
            longPatient.Address = string.Concat(Enumerable.Repeat("Long street address block, building and barangay ", 900));
            report.Patients.AddRange([Patient("PT-001", "Ada", "One"), longPatient]);
            document = Compose<PatientMasterListReportView>(report);
            var all = Text(document);
            Assert.True(document.Pages.Count > 1);
            AssertMasterListHeadersVisibleOnEveryPage(document);
            Assert.True(all.IndexOf("PT-001", StringComparison.Ordinal) < all.IndexOf("PT-002", StringComparison.Ordinal));
            Assert.Contains("LongGivenName", all);
            Assert.Contains("LongFamilyName", all);
            Assert.Contains("+639171234567", all);
            Assert.Contains("Long street address block", all);
            AssertColumnContains(document, 590, string.Concat(Enumerable.Repeat("+639171234567 ", 120)), "Contact");
            AssertColumnContains(document, 710, string.Concat(Enumerable.Repeat("Long street address block, building and barangay ", 900)), "Address");
            AssertColumnContains(document, 140, string.Concat(Enumerable.Repeat("LongGivenName ", 90)) + "LongFamilyName", "Full Name");
            AssertDocumentSafe(document, "Patient No.", "Address");
        });
    }

    private static FixedDocument Compose<TView>(object report) where TView : class
    {
        var document = (FixedDocument)(typeof(TView).GetMethod(
            "CreatePrintDocument",
            BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [report, "Test Clinic", new RegionalSettingsService(new SystemSettingRepository())])!);
        Assert.Contains(WpfTestHost.GeneratedByText, Text(document));
        return document;
    }

    private static Patient Patient(string number, string first, string last) => new()
    {
        PatientNumber = number, FirstName = first, LastName = last,
        Address = "12 Clinic Road", ContactNumber = "09170000000"
    };

    private static string Text(FixedDocument document) => string.Join("\n", Pages(document)
        .SelectMany(page => Blocks(page)).Select(block => block.Text));

    private static IEnumerable<FixedPage> Pages(FixedDocument document) =>
        document.Pages.Cast<PageContent>().Select(content => (FixedPage)content.Child);

    private static IEnumerable<TextBlock> Blocks(DependencyObject root)
    {
        if (root is TextBlock block) yield return block;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Blocks(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static void AssertColumnContains(FixedDocument document, double left, string expected, string header)
    {
        var text = string.Concat(Pages(document).SelectMany(page => page.Children.OfType<Border>())
            .Where(border => Math.Abs(FixedPage.GetLeft(border) - left) < 0.1)
            .Select(border => (border.Child as TextBlock)?.Text ?? string.Empty)
            .Where(value => !string.Equals(value, header, StringComparison.Ordinal)));
        static string Compact(string value) => Regex.Replace(value, @"\s+", string.Empty);
        var compactExpected = Compact(expected);
        var compactText = Compact(text);
        Assert.Single(Regex.Matches(compactText, Regex.Escape(compactExpected)));
    }

    private static void AssertDocumentSafe(FixedDocument document, string firstHeader, string finalHeader)
    {
        var pages = Pages(document).ToArray();
        for (var index = 0; index < pages.Length; index++)
        {
            var text = string.Join("\n", Blocks(pages[index]).Select(block => block.Text));
            Assert.Contains($"Page {index + 1} of {pages.Length}", text);
            Assert.Contains(firstHeader, text);
            Assert.Contains(finalHeader, text);
            foreach (var element in pages[index].Children.OfType<FrameworkElement>())
            {
                if (FixedPage.GetTop(element) >= 774) continue;
                Assert.True(FixedPage.GetTop(element) + element.Height <= 756.1,
                    "Report content overlaps the footer boundary.");
                Assert.True(FixedPage.GetLeft(element) + element.Width <= 1056.1,
                    "Report content extends beyond the page boundary.");
            }
        }
    }

    private static void AssertMasterListHeadersVisibleOnEveryPage(FixedDocument document)
    {
        string[] expectedHeaders =
        ["Patient No.", "Full Name", "Birth Date", "Sex", "Civil Status", "Contact", "Address"];

        foreach (var page in Pages(document))
        {
            var cells = page.Children.OfType<Border>()
                .Select(border => new
                {
                    Border = border,
                    Text = (border.Child as TextBlock)?.Text ?? string.Empty,
                    Top = FixedPage.GetTop(border)
                })
                .ToArray();
            var firstHeader = Assert.Single(cells, cell => cell.Text == "Patient No.");
            var headerCells = cells.Where(cell => Math.Abs(cell.Top - firstHeader.Top) < 0.1).ToArray();

            Assert.Equal(expectedHeaders.OrderBy(value => value),
                headerCells.Select(cell => cell.Text).OrderBy(value => value));

            var headerBottom = firstHeader.Top + firstHeader.Border.Height;
            Assert.DoesNotContain(cells, cell =>
                !expectedHeaders.Contains(cell.Text, StringComparer.Ordinal)
                && cell.Top >= firstHeader.Top
                && cell.Top < headerBottom);
        }
    }

    private static void RunOnSta(Action action) => WpfTestHost.Run(action);
}
