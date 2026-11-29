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
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Tests;

public sealed class PrenatalVisitPaginationTests
{
    [Fact]
    public void Normal_visit_with_one_record_per_table_stays_on_one_page()
    {
        RunOnSta(() =>
        {
            var report = CreateReport();
            report.VitalSigns.Add(CreateVitalSign(1));
            report.LaboratoryResults.Add(CreateLaboratoryResult(1));

            var document = Compose(report);
            Assert.Equal(new Size(816, 1056), document.DocumentPaginator.PageSize);
            Assert.Equal(1, document.Pages.Count);

            var page = GetPages(document).Single();
            var text = GetText(page);
            Assert.Contains("Patient: Test Patient", text);
            Assert.Contains("Visit date:", text);
            Assert.Contains("Total vital sign records: 1", text);
            Assert.Contains("Total Laboratory Records: 1", text);
            Assert.Contains("END OF PRENATAL VISIT REPORT", text);
            Assert.Contains("Page 1 of 1", text);
            AssertContentStaysAboveFooter(page);
        });
    }

    [Fact]
    public void Empty_optional_sections_keep_their_existing_empty_messages()
    {
        RunOnSta(() =>
        {
            var document = Compose(CreateReport());
            Assert.Single(document.Pages);

            var text = GetText(GetPages(document).Single());
            Assert.Contains("No records available.", text);
            Assert.Contains("No laboratory records linked to this visit.", text);
            Assert.Contains("—", text);
            Assert.Contains("Page 1 of 1", text);
        });
    }

    [Fact]
    public void Clinical_notes_split_across_two_pages_without_losing_text()
    {
        RunOnSta(() =>
        {
            var note = string.Join(" ", Enumerable.Range(0, 1200).Select(index => $"NOTE{index:D4}"));
            var report = CreateReport(note);

            var document = Compose(report);
            Assert.Equal(2, document.Pages.Count);

            var pages = GetPages(document).ToArray();
            Assert.Equal(note, string.Concat(GetTaggedText(pages, "clinical-notes").Select(block => block.Text)));
            Assert.All(pages, page =>
            {
                var text = GetText(page);
                Assert.Contains("Patient: Test Patient", text);
                Assert.Contains("Visit date:", text);
                AssertContentStaysAboveFooter(page);
            });
            Assert.Contains("CONTINUED FROM PREVIOUS PAGE", GetText(pages[1]));
            Assert.Contains("Page 1 of 2", GetText(pages[0]));
            Assert.Contains("Page 2 of 2", GetText(pages[1]));
        });
    }

    [Fact]
    public void Long_patient_name_wraps_without_truncation()
    {
        RunOnSta(() =>
        {
            var name = string.Join(" ", Enumerable.Range(0, 40).Select(index => $"LongName{index:D2}"));
            var report = CreateReport();
            report.Patient.FirstName = name;

            var document = Compose(report);
            Assert.Contains(name, string.Join("\n", GetPages(document).Select(GetText)));
            Assert.All(GetPages(document), AssertContentStaysAboveFooter);
        });
    }

    [Fact]
    public void Many_vital_and_laboratory_rows_paginate_without_skipping_records()
    {
        RunOnSta(() =>
        {
            var report = CreateReport();
            for (var index = 1; index <= 70; index++)
            {
                report.VitalSigns.Add(CreateVitalSign(index));
                report.LaboratoryResults.Add(CreateLaboratoryResult(index));
            }

            var document = Compose(report);
            Assert.True(document.Pages.Count >= 3);
            var pages = GetPages(document).ToArray();

            Assert.Equal(70, GetUniqueRowIndexes(pages, "vital-sign-row-"));
            Assert.Equal(70, GetUniqueRowIndexes(pages, "laboratory-row-"));
            for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
            {
                var footerText = GetTaggedText([pages[pageIndex]], "footer")
                    .Select(block => block.Text)
                    .ToArray();
                Assert.Contains($"Page {pageIndex + 1} of {pages.Length}", footerText);
                AssertContentStaysAboveFooter(pages[pageIndex]);
            }
        });
    }

    [Fact]
    public void Oversized_single_laboratory_record_splits_and_preserves_all_text()
    {
        RunOnSta(() =>
        {
            var note = string.Join(" ", Enumerable.Range(0, 5000).Select(index => $"REMARK{index:D4}"));
            var report = CreateReport();
            var result = CreateLaboratoryResult(1, note);
            result.TestName = string.Join(" ", Enumerable.Range(0, 80).Select(index => $"LongTest{index:D2}"));
            result.Result = string.Join(" ", Enumerable.Range(0, 100).Select(index => $"LongResult{index:D2}"));
            result.ReferenceRange = string.Join(" ", Enumerable.Range(0, 60).Select(index => $"Range{index:D2}"));
            report.LaboratoryResults.Add(result);

            var document = Compose(report);
            Assert.True(document.Pages.Count >= 2);
            var pages = GetPages(document).ToArray();
            var noteChunks = GetTaggedText(pages, "laboratory-row-0-segment-")
                .Where(item => item.Tag?.ToString()?.EndsWith("-cell-7", StringComparison.Ordinal) == true)
                .Select(item => item.Text);

            Assert.Equal(note, string.Concat(noteChunks));
            Assert.Contains(result.TestName, string.Concat(GetTaggedText(pages, "laboratory-row-0-segment-")
                .Where(item => item.Tag?.ToString()?.EndsWith("-cell-3", StringComparison.Ordinal) == true)
                .Select(item => item.Text)));
            Assert.Contains(result.Result, string.Concat(GetTaggedText(pages, "laboratory-row-0-segment-")
                .Where(item => item.Tag?.ToString()?.EndsWith("-cell-4", StringComparison.Ordinal) == true)
                .Select(item => item.Text)));
            Assert.Contains(result.ReferenceRange, string.Concat(GetTaggedText(pages, "laboratory-row-0-segment-")
                .Where(item => item.Tag?.ToString()?.EndsWith("-cell-6", StringComparison.Ordinal) == true)
                .Select(item => item.Text)));
            Assert.All(pages, AssertContentStaysAboveFooter);
            Assert.Contains("Laboratory record 1", string.Join(" ", pages.Select(GetText)));
        });
    }

    private static FixedDocument Compose(PrenatalVisitReport report)
    {
        var method = typeof(PrenatalVisitReportView).GetMethod(
            "CreatePrintDocument",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Prenatal Visit document entry point was not found.");

        var settings = new RegionalSettingsService(new SystemSettingRepository());
        return (FixedDocument)(method.Invoke(null, [report, settings])
            ?? throw new InvalidOperationException("Prenatal Visit document composition returned null."));
    }

    private static PrenatalVisitReport CreateReport(string? notes = null)
    {
        var patient = new Patient
        {
            PatientNumber = "TEST-001",
            FirstName = "Test",
            LastName = "Patient",
            DateOfBirth = new DateOnly(1990, 1, 1),
            Sex = "Female",
            ContactNumber = "000-000-0000"
        };
        var pregnancy = new Pregnancy
        {
            Patient = patient,
            Status = "Current",
            LastMenstrualPeriod = new DateOnly(2026, 1, 1),
            EstimatedDueDate = new DateOnly(2026, 10, 8)
        };
        var visit = new PrenatalVisit
        {
            Pregnancy = pregnancy,
            VisitDate = new DateOnly(2026, 5, 14),
            Notes = notes
        };

        return new PrenatalVisitReport
        {
            GeneratedAtUtc = new DateTime(2026, 5, 14, 9, 30, 0, DateTimeKind.Utc),
            Patient = patient,
            Pregnancy = pregnancy,
            PrenatalVisit = visit
        };
    }

    private static VitalSign CreateVitalSign(int index)
    {
        return new VitalSign
        {
            Id = index,
            RecordedAtUtc = new DateTime(2026, 5, 14, 8, 0, 0, DateTimeKind.Utc).AddMinutes(index),
            SystolicBloodPressure = 110 + index % 10,
            DiastolicBloodPressure = 70 + index % 10,
            HeartRate = 70 + index % 20,
            RespiratoryRate = 16,
            TemperatureCelsius = 36.5m,
            OxygenSaturation = 98m,
            WeightKg = 62m,
            FetalHeartRate = 140
        };
    }

    private static LaboratoryResult CreateLaboratoryResult(int index, string? notes = null)
    {
        return new LaboratoryResult
        {
            Id = index,
            Status = LaboratoryResultStatus.Resulted,
            RequestedDate = new DateOnly(2026, 5, 1),
            TestDate = new DateOnly(2026, 5, 2),
            TestName = $"Synthetic test {index:D3}",
            Result = $"Result {index:D3}",
            Unit = "unit",
            ReferenceRange = "reference",
            Notes = notes
        };
    }

    private static IEnumerable<FixedPage> GetPages(FixedDocument document)
    {
        foreach (PageContent content in document.Pages)
        {
            yield return (FixedPage)content.Child;
        }
    }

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

    private static IEnumerable<TextBlock> GetTaggedText(IEnumerable<FixedPage> pages, string tagPrefix)
    {
        return pages.SelectMany(GetTextBlocks)
            .Where(block => block.Tag?.ToString()?.StartsWith(tagPrefix, StringComparison.Ordinal) == true);
    }

    private static string GetText(FixedPage page)
    {
        return string.Join("\n", GetTextBlocks(page).Select(block => block.Text));
    }

    private static int GetUniqueRowIndexes(IEnumerable<FixedPage> pages, string prefix)
    {
        var ids = GetTaggedText(pages, prefix)
            .Select(block => Regex.Match(block.Tag!.ToString()!, $"^{Regex.Escape(prefix)}(\\d+)-"))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups[1].Value))
            .Distinct();
        return ids.Count();
    }

    private static void AssertContentStaysAboveFooter(FixedPage page)
    {
        const double contentBottom = 982;
        foreach (var child in page.Children.OfType<FrameworkElement>())
        {
            var tag = child.Tag?.ToString() ?? string.Empty;
            if (tag.StartsWith("header", StringComparison.Ordinal) ||
                tag.StartsWith("footer", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.True(
                FixedPage.GetTop(child) + child.Height <= contentBottom + 0.1,
                $"Content element '{tag}' crosses the reserved footer area.");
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
