using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Views;

namespace MaternityManagementSystem.Tests;

public sealed class PrenatalCareReportPaginationTests
{
    [Fact]
    public void Empty_report_has_message_summary_header_footer_and_valid_numbering()
    {
        RunOnSta(() =>
        {
            var document = Compose(new PrenatalCareReport());
            Assert.Single(document.Pages);
            var page = GetPages(document).Single();
            var text = GetText(page);
            Assert.Contains("PRENATAL CARE REPORT", text);
            Assert.Contains("REPORT SUMMARY", text);
            Assert.Contains("No prenatal visits were found for the selected filters.", text);
            Assert.Contains("Page 1 of 1", text);
            Assert.Contains("END OF PRENATAL CARE REPORT", text);
            AssertPageBounds(page);
        });
    }

    [Fact]
    public void Normal_visit_with_vitals_fits_one_page_and_keeps_visit_content_together()
    {
        RunOnSta(() =>
        {
            var report = CreateReport();
            report.PrenatalVisits[0].VitalSigns.Add(CreateVitalSign(10, 1));
            report.PrenatalVisits[0].VitalSigns.Add(CreateVitalSign(20, 2));

            var document = Compose(report);
            Assert.Single(document.Pages);
            var page = GetPages(document).Single();
            var text = GetText(page);
            Assert.Contains("Patient: Ada Test", text);
            Assert.Contains("Patient Number: TEST-001", text);
            Assert.Contains("Pregnancy Status: Current", text);
            Assert.Contains("VITAL SIGNS", text);
            Assert.Contains("Recorded", text);
            Assert.Contains("Page 1 of 1", text);
            AssertPageBounds(page);
        });
    }

    [Fact]
    public void Multiple_visits_preserve_visit_order_and_patient_context()
    {
        RunOnSta(() =>
        {
            var report = CreateReport(2);
            report.PrenatalVisits[0].VisitDate = new DateOnly(2026, 5, 1);
            report.PrenatalVisits[1].VisitDate = new DateOnly(2026, 5, 8);
            var document = Compose(report);
            var text = string.Join("\n", GetPages(document).Select(GetText));
            Assert.True(text.IndexOf("01/05/2026", StringComparison.Ordinal) < text.IndexOf("08/05/2026", StringComparison.Ordinal));
            Assert.Equal(2, Regex.Matches(text, "Patient Number: TEST-001").Count);
            Assert.Equal(2, Regex.Matches(text, "PRENATAL VISIT -").Count);
            Assert.All(GetPages(document), AssertPageBounds);
        });
    }

    [Fact]
    public void Continuing_vital_table_repeats_visit_context_section_and_column_headers_without_duplicate_rows()
    {
        RunOnSta(() =>
        {
            var report = CreateReport();
            for (var index = 1; index <= 65; index++)
            {
                report.PrenatalVisits[0].VitalSigns.Add(CreateVitalSign(index, index));
            }

            var document = Compose(report);
            var pages = GetPages(document).ToArray();
            Assert.True(pages.Length > 1);
            var allText = string.Join("\n", pages.Select(GetText));
            Assert.Contains("VITAL SIGNS (CONTINUED)", allText);

            var rowIds = GetTaggedText(pages, "vital-row-")
                .Select(item => Regex.Match(item.Tag!.ToString()!, @"^vital-row-(\d+)-"))
                .Where(match => match.Success)
                .Select(match => match.Groups[1].Value)
                .ToArray();
            Assert.Equal(65 * 8, rowIds.Length);
            Assert.Equal(65, rowIds.Distinct().Count());
            Assert.All(rowIds.GroupBy(id => id), group => Assert.Equal(8, group.Count()));
            Assert.Equal(Enumerable.Range(1, 65).Select(id => id.ToString()), rowIds.Distinct());

            for (var pageIndex = 1; pageIndex < pages.Length; pageIndex++)
            {
                var pageText = GetText(pages[pageIndex]);
                if (!GetTaggedText([pages[pageIndex]], "vital-row-").Any())
                {
                    continue;
                }
                Assert.Contains("CONTINUED", pageText);
                Assert.Contains("Patient: Ada Test", pageText);
                Assert.Contains("Patient Number: TEST-001", pageText);
                Assert.Contains("Visit Date:", pageText);
                Assert.Contains("Pregnancy Status: Current", pageText);
                Assert.Contains("Recorded", pageText);
                Assert.Contains("BP", pageText);
                AssertPageBounds(pages[pageIndex]);
            }

            AssertPageNumbers(pages);
        });
    }

    [Fact]
    public void Long_clinical_note_wraps_across_pages_without_losing_text_or_context()
    {
        RunOnSta(() =>
        {
            var note = string.Join(" ", Enumerable.Range(0, 3000).Select(index => $"NOTE{index:D5}"));
            var report = CreateReport();
            report.PrenatalVisits[0].Notes = note;
            var document = Compose(report);
            var pages = GetPages(document).ToArray();
            Assert.True(pages.Length > 1);

            var noteText = string.Concat(GetTaggedText(pages, "clinical-note").Select(block => block.Text));
            Assert.Equal(note, noteText);
            Assert.Contains("Clinical Notes (continued)", string.Join("\n", pages.Select(GetText)));
            for (var index = 1; index < pages.Length - 1; index++)
            {
                var pageText = GetText(pages[index]);
                Assert.Contains("CONTINUED", pageText);
                Assert.Contains("Patient: Ada Test", pageText);
                Assert.Contains("Visit Date:", pageText);
                Assert.Contains("Pregnancy Status: Current", pageText);
                AssertPageBounds(pages[index]);
            }
            AssertPageNumbers(pages);
        });
    }

    [Fact]
    public void Oversized_note_record_splits_across_pages_and_preserves_all_characters()
    {
        RunOnSta(() =>
        {
            var note = string.Concat(Enumerable.Range(0, 25000).Select(index => (char)('A' + index % 26)));
            var report = CreateReport();
            report.PrenatalVisits[0].Notes = note;
            var document = Compose(report);
            var pages = GetPages(document).ToArray();
            Assert.True(pages.Length > 2);
            Assert.Equal(note, string.Concat(GetTaggedText(pages, "clinical-note").Select(block => block.Text)));
            Assert.All(pages, AssertPageBounds);
            AssertPageNumbers(pages);
        });
    }

    [Fact]
    public void Every_page_has_final_page_count_and_content_stays_clear_of_footer()
    {
        RunOnSta(() =>
        {
            var report = CreateReport(3);
            for (var visitIndex = 0; visitIndex < report.PrenatalVisits.Count; visitIndex++)
            {
                for (var row = 1; row <= 45; row++)
                {
                    report.PrenatalVisits[visitIndex].VitalSigns.Add(CreateVitalSign(visitIndex * 100 + row, row));
                }
            }
            var pages = GetPages(Compose(report)).ToArray();
            Assert.True(pages.Length > 2);
            AssertPageNumbers(pages);
            Assert.All(pages, AssertPageBounds);
        });
    }

    private static FixedDocument Compose(PrenatalCareReport report)
    {
        var method = typeof(PrenatalCareReportView).GetMethod(
            "CreatePrintDocument",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Prenatal Care document entry point was not found.");
        var settings = new RegionalSettingsService(new SystemSettingRepository());
        return (FixedDocument)(method.Invoke(null, [report, "Test Clinic", settings])
            ?? throw new InvalidOperationException("Prenatal Care document composition returned null."));
    }

    private static PrenatalCareReport CreateReport(int visitCount = 1)
    {
        var patient = new Patient
        {
            PatientNumber = "TEST-001",
            FirstName = "Ada",
            LastName = "Test"
        };
        var pregnancy = new Pregnancy { Patient = patient, PatientId = 1, Status = "Current" };
        var visits = Enumerable.Range(0, visitCount).Select(index => new PrenatalVisit
        {
            Id = index + 1,
            Pregnancy = pregnancy,
            VisitDate = new DateOnly(2026, 5, 1).AddDays(index),
            Notes = "Routine follow-up."
        }).ToList();
        return new PrenatalCareReport
        {
            GeneratedAtUtc = new DateTime(2026, 5, 14, 9, 30, 0, DateTimeKind.Utc),
            PrenatalVisits = visits
        };
    }

    private static VitalSign CreateVitalSign(int id, int minute) => new()
    {
        Id = id,
        RecordedAtUtc = new DateTime(2026, 5, 14, 8, 0, 0, DateTimeKind.Utc).AddMinutes(minute),
        SystolicBloodPressure = 110,
        DiastolicBloodPressure = 70,
        HeartRate = 72,
        RespiratoryRate = 16,
        TemperatureCelsius = 36.5m,
        OxygenSaturation = 98m,
        WeightKg = 62m,
        FetalHeartRate = 140
    };

    private static IEnumerable<FixedPage> GetPages(FixedDocument document)
    {
        foreach (PageContent content in document.Pages)
        {
            yield return (FixedPage)content.Child;
        }
    }

    private static IEnumerable<TextBlock> GetTaggedText(IEnumerable<FixedPage> pages, string prefix) =>
        pages.SelectMany(GetTextBlocks)
            .Where(block => block.Tag?.ToString()?.StartsWith(prefix, StringComparison.Ordinal) == true);

    private static IEnumerable<TextBlock> GetTextBlocks(DependencyObject root)
    {
        if (root is TextBlock textBlock)
        {
            yield return textBlock;
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var child in GetTextBlocks(VisualTreeHelper.GetChild(root, index)))
            {
                yield return child;
            }
        }
    }

    private static string GetText(FixedPage page) =>
        string.Join("\n", GetTextBlocks(page).Select(block => block.Text));

    private static void AssertPageNumbers(IReadOnlyList<FixedPage> pages)
    {
        for (var index = 0; index < pages.Count; index++)
        {
            Assert.Contains($"Page {index + 1} of {pages.Count}", GetText(pages[index]));
        }
    }

    private static void AssertPageBounds(FixedPage page)
    {
        const double contentBottom = 756;
        foreach (var child in page.Children.OfType<FrameworkElement>())
        {
            var tag = child.Tag?.ToString() ?? string.Empty;
            if (tag.StartsWith("footer", StringComparison.Ordinal) ||
                FixedPage.GetTop(child) >= 774)
            {
                continue;
            }
            Assert.True(FixedPage.GetLeft(child) >= 0, $"Element '{tag}' extends left of the page.");
            Assert.True(FixedPage.GetLeft(child) + child.Width <= 1056.1, $"Element '{tag}' extends right of the page.");
            Assert.True(FixedPage.GetTop(child) + child.Height <= contentBottom + 0.1,
                $"Element '{tag}' crosses the reserved footer area.");
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
