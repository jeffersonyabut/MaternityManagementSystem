using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text.RegularExpressions;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Tests;

public sealed class ClinicalReportPaginationTests
{
    [Fact]
    public void Normal_clinical_reports_remain_single_page_and_preserve_record_order()
    {
        RunOnSta(() =>
        {
            var patient = Patient();
            var lab = new LaboratoryResultsReport { GeneratedAtUtc = DateTime.UtcNow };
            lab.LaboratoryResults.AddRange([
                new LaboratoryResult { PatientId = 1, Patient = patient, TestName = "A first", Result = "Normal", Status = LaboratoryResultStatus.Resulted },
                new LaboratoryResult { PatientId = 1, Patient = patient, TestName = "B second", Result = "Normal", Status = LaboratoryResultStatus.Resulted }
            ]);
            var labDocument = Compose<LaboratoryResultsReportView>(lab);
            Assert.Single(labDocument.Pages);
            Assert.True(Text(labDocument).IndexOf("A first", StringComparison.Ordinal) < Text(labDocument).IndexOf("B second", StringComparison.Ordinal));

            var pregnancy = new PregnancySummaryReport { GeneratedAtUtc = DateTime.UtcNow };
            pregnancy.Pregnancies.AddRange([
                new Pregnancy { Id = 1, PatientId = 1, Patient = patient, Status = "Preg-A" },
                new Pregnancy { Id = 2, PatientId = 1, Patient = patient, Status = "Preg-B" }
            ]);
            var pregnancyDocument = Compose<PregnancySummaryReportView>(pregnancy);
            Assert.Single(pregnancyDocument.Pages);
            Assert.True(Text(pregnancyDocument).IndexOf("Preg-A", StringComparison.Ordinal) < Text(pregnancyDocument).IndexOf("Preg-B", StringComparison.Ordinal));

            var record = new IndividualPatientRecordReport { GeneratedAtUtc = DateTime.UtcNow, Patient = patient };
            var recordDocument = Compose<IndividualPatientRecordReportView>(record);
            Assert.NotEmpty(recordDocument.Pages);
            Assert.Contains("No records available.", Text(recordDocument));
            AssertPagesSafe(labDocument);
            AssertPagesSafe(pregnancyDocument);
            AssertPagesSafe(recordDocument);
        });
    }

    [Fact]
    public void Laboratory_report_preserves_long_values_and_prints_empty_state()
    {
        RunOnSta(() =>
        {
            var note = string.Concat(Enumerable.Repeat("Full laboratory observation. ", 1400));
            var report = new LaboratoryResultsReport { GeneratedAtUtc = DateTime.UtcNow };
            var document = Compose<LaboratoryResultsReportView>(report);
            Assert.Contains("NO LABORATORY RECORDS FOUND", Text(document));
            report.LaboratoryResults.Add(new LaboratoryResult
            {
                PatientId = 1,
                Patient = Patient(),
                TestName = "Long test name " + note,
                Result = "Result " + note,
                Notes = note,
                Status = LaboratoryResultStatus.Resulted
            });
            document = Compose<LaboratoryResultsReportView>(report);
            Assert.True(document.Pages.Count > 1);
            Assert.True(Regex.Matches(Text(document), "Full laboratory observation").Count > 3000);
            Assert.Contains("RECORDED RESULT DETAILS", Text(document));
            Assert.Contains("Patient No.: TEST-001", Text(document));
            Assert.Contains("CONTINUED", Text(document));
            AssertPagesSafe(document);
        });
    }

    [Fact]
    public void Individual_record_repeats_patient_identity_and_preserves_long_history()
    {
        RunOnSta(() =>
        {
            var note = string.Concat(Enumerable.Repeat("Clinical note detail. ", 1200));
            var report = new IndividualPatientRecordReport
            {
                GeneratedAtUtc = DateTime.UtcNow,
                Patient = Patient(),
                PrenatalVisits = [new PrenatalVisit { VisitDate = new DateOnly(2026, 1, 1), Notes = note }]
            };
            var document = Compose<IndividualPatientRecordReportView>(report);
            Assert.True(document.Pages.Count > 1);
            Assert.Contains("Clinical", Text(document));
            Assert.True(Regex.Matches(Text(document), "Clinical note detail").Count > 1000);
            var all = Text(document);
            Assert.Contains("Patient No.: TEST-001", all);
            Assert.Contains("CONTINUED", all);
            Assert.Contains("Clinical Notes", all);
            Assert.Contains("No records available.", all);
            AssertPagesSafe(document);
        });
    }

    [Fact]
    public void Pregnancy_summary_preserves_oversized_complications_and_empty_state()
    {
        RunOnSta(() =>
        {
            var report = new PregnancySummaryReport { GeneratedAtUtc = DateTime.UtcNow };
            var document = Compose<PregnancySummaryReportView>(report);
            Assert.Contains("NO PREGNANCY RECORDS FOUND", Text(document));
            var note = string.Concat(Enumerable.Repeat("Complication and clinical note detail. ", 1600));
            report.Pregnancies.Add(new Pregnancy { PatientId = 1, Patient = Patient(), Complications = note, Notes = note });
            document = Compose<PregnancySummaryReportView>(report);
            Assert.True(document.Pages.Count > 1);
            Assert.True(Regex.Matches(Text(document), "Complication and clinical note detail").Count > 1000);
            Assert.Contains("Patient No.: TEST-001", Text(document));
            Assert.Contains("PREGNANCY RECORDS", Text(document));
            AssertPagesSafe(document);
        });
    }

    private static FixedDocument Compose<TView>(object report) where TView : class =>
        (FixedDocument)(typeof(TView).GetMethod("CreatePrintDocument", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [report, "Test Clinic", new RegionalSettingsService(new SystemSettingRepository())])!);

    private static Patient Patient() => new() { PatientNumber = "TEST-001", FirstName = "Ada", LastName = "Test", Address = "12 Clinic Road" };

    private static string Text(FixedDocument document) => string.Join("\n", Pages(document).SelectMany(page => Blocks(page)).Select(block => block.Text));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", "");

    private static IEnumerable<FixedPage> Pages(FixedDocument document) => document.Pages.Cast<PageContent>().Select(page => (FixedPage)page.Child);

    private static IEnumerable<TextBlock> Blocks(DependencyObject root)
    {
        if (root is TextBlock block) yield return block;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Blocks(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static void AssertPagesSafe(FixedDocument document)
    {
        var pages = Pages(document).ToArray();
        for (var index = 0; index < pages.Length; index++)
        {
            var text = string.Join("\n", Blocks(pages[index]).Select(block => block.Text));
            Assert.Contains($"Page {index + 1} of {pages.Length}", text);
            foreach (var element in pages[index].Children.OfType<FrameworkElement>())
            {
                if (FixedPage.GetTop(element) >= 774) continue;
                Assert.True(FixedPage.GetTop(element) + element.Height <= 756.1, "Report content overlaps the footer boundary.");
                Assert.True(FixedPage.GetLeft(element) + element.Width <= 1056.1, "Report content extends beyond the page.");
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
