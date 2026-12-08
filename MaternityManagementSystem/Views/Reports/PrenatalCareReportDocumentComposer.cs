using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Views.Reports;

/// <summary>
/// Composes the landscape Prenatal Care report. Layout and page flow remain
/// specific to this report; the resulting document is shared by preview/print/PDF.
/// </summary>
internal sealed class PrenatalCareReportDocumentComposer
{
    private const double PageWidth = ReportPrintComponents.LandscapePageWidth;
    private const double PageHeight = ReportPrintComponents.LandscapePageHeight;
    private const double Margin = ReportPrintComponents.LandscapeMargin;
    private const double ContentWidth = ReportPrintComponents.LandscapeContentWidth;
    private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;
    private const double SectionHeight = 30;
    private const double TableHeaderHeight = 32;
    private const double CellPadding = 8;

    private static readonly Brush PrimaryBrush = ReportPrintComponents.PrimaryTextBrush;
    private static readonly Brush BorderBrush = ReportPrintComponents.BorderBrush;
    private static readonly Brush AlternateBrush = CreateFrozenBrush(Color.FromRgb(248, 248, 248));

    private readonly PrenatalCareReport _report;
    private readonly string _clinicName;
    private readonly RegionalSettingsService _regionalSettings;
    private readonly List<FixedPage> _pages = [];
    private FixedPage _page = null!;
    private double _top;
    private VisitContext? _activeVisit;

    private PrenatalCareReportDocumentComposer(
        PrenatalCareReport report,
        string clinicName,
        RegionalSettingsService regionalSettings)
    {
        _report = report;
        _clinicName = clinicName;
        _regionalSettings = regionalSettings;
        CreatePage();
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static FixedDocument Compose(
        PrenatalCareReport report,
        string clinicName,
        RegionalSettingsService regionalSettings)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(clinicName);
        ArgumentNullException.ThrowIfNull(regionalSettings);
        ArgumentNullException.ThrowIfNull(report.PrenatalVisits);

        var composer = new PrenatalCareReportDocumentComposer(report, clinicName, regionalSettings);
        composer.AddSummary();

        if (report.PrenatalVisits.Count == 0)
        {
            composer.AddEmptyState();
        }
        else
        {
            foreach (var visit in report.PrenatalVisits)
            {
                composer.AddVisit(visit);
            }
        }

        composer._activeVisit = null;
        composer.AddEndMarker();
        return composer.BuildDocument();
    }

    private void CreatePage()
    {
        _page = ReportPrintComponents.CreateLandscapePage();
        _pages.Add(_page);
        ReportPrintComponents.AddReportHeader(
            _page,
            _clinicName,
            "PRENATAL CARE REPORT",
            $"Generated: {_regionalSettings.FormatDateTime(_report.GeneratedAtUtc)}",
            9);
        _top = ReportPrintComponents.LandscapeHeaderContentTop;

        if (_activeVisit is not null)
        {
            AddMeasuredText(
                $"PRENATAL VISIT - {_activeVisit.VisitDate} (CONTINUED)",
                Margin,
                122,
                ContentWidth,
                16,
                9,
                FontWeights.Bold,
                PrimaryBrush,
                "visit-continuation");
            var patientLine = $"Patient: {_activeVisit.PatientName}  |  Patient Number: {_activeVisit.PatientNumber}";
            var pregnancyLine = $"Visit Date: {_activeVisit.VisitDate}  |  Pregnancy Status: {_activeVisit.PregnancyStatus}";
            var patientHeight = MeasureHeight(patientLine, ContentWidth, 8, FontWeights.SemiBold);
            AddMeasuredText(patientLine, Margin, 141, ContentWidth, patientHeight, 8, FontWeights.SemiBold, PrimaryBrush, "visit-context");
            var pregnancyHeight = MeasureHeight(pregnancyLine, ContentWidth, 8, FontWeights.Normal);
            AddMeasuredText(pregnancyLine, Margin, 143 + patientHeight, ContentWidth, pregnancyHeight, 8, FontWeights.Normal, Brushes.Gray, "visit-context");
            _top = 148 + patientHeight + pregnancyHeight;
        }
    }

    private void AddSummary()
    {
        var rows = new List<string[]>
        {
            new[] { "Total Patients", _report.TotalPatients.ToString(CultureInfo.InvariantCulture), "Prenatal Visits", _report.TotalPrenatalVisits.ToString(CultureInfo.InvariantCulture), "Vital Sign Records", _report.TotalVitalSigns.ToString(CultureInfo.InvariantCulture) },
            new[] { "Visit Date From", _report.StartDate.HasValue ? _regionalSettings.FormatDate(_report.StartDate.Value) : "Any", "Visit Date To", _report.EndDate.HasValue ? _regionalSettings.FormatDate(_report.EndDate.Value) : "Any", "Search Term", Display(_report.SearchTerm) }
        };
        var summaryWidths = new[] { 120d, 125d, 120d, 125d, 120d, 306d };
        var rowsHeight = rows.Sum(row => MeasureRowHeight(row, summaryWidths));
        AddSectionHeading("REPORT SUMMARY", TableHeaderHeight + rowsHeight + 12);
        AddTable(
            ["Metric", "Value", "Metric", "Value", "Metric", "Value"],
            rows,
            [120, 125, 120, 125, 120, 306],
            "summary");
        _top += 12;
    }

    private void AddEmptyState()
    {
        const string message = "No prenatal visits were found for the selected filters.";
        var height = MeasureHeight(message, ContentWidth, 11, FontWeights.SemiBold);
        EnsureSpace(height + 24);
        AddMeasuredText(message, Margin, _top + 12, ContentWidth, height, 11, FontWeights.SemiBold, Brushes.Gray, "empty-state");
        _top += height + 24;
    }

    private void AddVisit(PrenatalVisit visit)
    {
        var patient = visit.Pregnancy?.Patient;
        var patientName = patient is null
            ? "Unknown patient"
            : string.Join(" ", new[] { patient.FirstName, patient.MiddleName, patient.LastName }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        var context = new VisitContext(
            patientName,
            Display(patient?.PatientNumber),
            _regionalSettings.FormatDate(visit.VisitDate),
            Display(visit.Pregnancy?.Status));
        _activeVisit = context;

        var patientLine = $"Patient: {context.PatientName}  |  Patient Number: {context.PatientNumber}";
        var pregnancyLine = $"Pregnancy Status: {context.PregnancyStatus}";
        var contextHeight = MeasureHeight(patientLine, ContentWidth, 9, FontWeights.SemiBold) +
                            MeasureHeight(pregnancyLine, ContentWidth, 9, FontWeights.Normal);
        var noteLine = MeasureHeight("M", ContentWidth, 9, FontWeights.Normal) + 15;
        AddSectionHeading(
            $"PRENATAL VISIT - {context.VisitDate}",
            contextHeight + noteLine + 12);

        AddMeasuredText(patientLine, Margin, _top, ContentWidth,
            MeasureHeight(patientLine, ContentWidth, 9, FontWeights.SemiBold), 9,
            FontWeights.SemiBold, Brushes.Black, "visit-context");
        _top += MeasureHeight(patientLine, ContentWidth, 9, FontWeights.SemiBold) + 2;
        AddMeasuredText(pregnancyLine, Margin, _top, ContentWidth,
            MeasureHeight(pregnancyLine, ContentWidth, 9, FontWeights.Normal), 9,
            FontWeights.Normal, Brushes.Gray, "visit-context");
        _top += MeasureHeight(pregnancyLine, ContentWidth, 9, FontWeights.Normal) + 5;

        AddWrappedText("Clinical Notes", Display(visit.Notes), 9, "clinical-note");
        AddVitalSigns(visit);
        _activeVisit = null;
        _top += 14;
    }

    private void AddVitalSigns(PrenatalVisit visit)
    {
        var rows = visit.VitalSigns
            .Where(vital => !vital.IsArchived)
            .OrderBy(vital => vital.RecordedAtUtc)
            .Select(vital => new VitalRow(vital.Id, [
                _regionalSettings.FormatDateTime(vital.RecordedAtUtc),
                $"{FormatNumber(vital.SystolicBloodPressure)}/{FormatNumber(vital.DiastolicBloodPressure)}",
                FormatNumber(vital.HeartRate),
                FormatNumber(vital.RespiratoryRate),
                FormatNumber(vital.TemperatureCelsius),
                FormatNumber(vital.OxygenSaturation),
                FormatNumber(vital.WeightKg),
                FormatNumber(vital.FetalHeartRate)
            ])).ToList();
        var headers = new[] { "Recorded", "BP", "HR", "RR", "Temp °C", "SpO₂ %", "Weight kg", "Fetal HR" };
        var widths = new[] { 155d, 125d, 95d, 95d, 115d, 105d, 125d, 131d };
        var firstRowHeight = rows.Count == 0 ? 34 : MeasureRowHeight(rows[0].Values, widths);
        var afterTitle = 21 + TableHeaderHeight + firstRowHeight;
        AddSectionHeading("VITAL SIGNS", afterTitle);
        AddMeasuredText($"Total vital sign records: {rows.Count}", Margin, _top, ContentWidth, 16, 9, FontWeights.Normal, Brushes.Gray, "visit-summary");
        _top += 21;

        if (rows.Count == 0)
        {
            AddMeasuredText("No vital sign records available.", Margin, _top, ContentWidth, 24, 9, FontWeights.Normal, Brushes.Gray, "empty-vitals");
            _top += 32;
            return;
        }

        AddTableHeader(headers, widths, "VITAL SIGNS");
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var rowHeight = MeasureRowHeight(row.Values, widths);
            if (_top + rowHeight > ContentBottom)
            {
                StartContinuedVitalTable(headers, widths, rowHeight);
            }

            AddVitalRow(row, index, widths, rowHeight);
            _top += rowHeight;
        }
    }

    private void AddWrappedText(string label, string value, double fontSize, string tag)
    {
        var remaining = value;
        var first = true;
        while (remaining.Length > 0 || first)
        {
            var displayedLabel = first ? label : $"{label} (continued)";
            var labelHeight = MeasureHeight(displayedLabel, ContentWidth, 8, FontWeights.SemiBold);
            var lineHeight = MeasureHeight("M", ContentWidth, fontSize, FontWeights.Normal);
            EnsureSpace(labelHeight + 4 + lineHeight + 4);
            AddMeasuredText(displayedLabel, Margin, _top, ContentWidth, labelHeight, 8, FontWeights.SemiBold, Brushes.Gray, "field-label");
            _top += labelHeight + 2;

            var available = ContentBottom - _top - 4;
            var chunk = TakeFittingPrefix(remaining, ContentWidth, available, fontSize);
            var chunkHeight = MeasureHeight(chunk, ContentWidth, fontSize, FontWeights.Normal);
            AddMeasuredText(chunk, Margin, _top, ContentWidth, chunkHeight, fontSize, FontWeights.Normal, Brushes.Black, tag);
            _top += chunkHeight + 5;
            remaining = remaining[chunk.Length..];
            first = false;

            if (remaining.Length > 0)
            {
                CreatePage();
            }
        }
    }

    private void AddTable(
        string[] headers,
        IReadOnlyList<string[]> rows,
        double[] widths,
        string tagPrefix)
    {
        var headerHeight = MeasureRowHeight(headers, widths, true);
        var firstHeight = rows.Count == 0 ? 30 : MeasureRowHeight(rows[0], widths);
        EnsureSpace(headerHeight + firstHeight);
        AddTableHeader(headers, widths, tagPrefix);
        for (var index = 0; index < rows.Count; index++)
        {
            var height = MeasureRowHeight(rows[index], widths);
            if (_top + height > ContentBottom)
            {
                CreatePage();
                AddTableHeader(headers, widths, $"{tagPrefix}-continued");
            }
            AddCells(rows[index], widths, height, index, tagPrefix);
            _top += height;
        }
    }

    private void AddTableHeader(string[] headers, double[] widths, string tag)
    {
        var height = MeasureRowHeight(headers, widths, true);
        var x = Margin;
        for (var index = 0; index < headers.Length; index++)
        {
            AddCell(headers[index], x, _top, widths[index], height, Brushes.Transparent, PrimaryBrush,
                FontWeights.Bold, $"{tag}-header-{index}");
            x += widths[index];
        }
        _top += height;
    }

    private void AddCells(string[] values, double[] widths, double height, int rowIndex, string tag)
    {
        var x = Margin;
        for (var index = 0; index < values.Length; index++)
        {
            AddCell(values[index], x, _top, widths[index], height,
                rowIndex % 2 == 0 ? Brushes.White : AlternateBrush,
                Brushes.Black, FontWeights.Normal, $"{tag}-row-{rowIndex}-cell-{index}");
            x += widths[index];
        }
    }

    private void AddVitalRow(VitalRow row, int index, double[] widths, double height)
    {
        var x = Margin;
        for (var cell = 0; cell < row.Values.Length; cell++)
        {
            AddCell(row.Values[cell], x, _top, widths[cell], height,
                index % 2 == 0 ? Brushes.White : AlternateBrush,
                Brushes.Black, FontWeights.Normal, $"vital-row-{row.Id}-cell-{cell}");
            x += widths[cell];
        }
    }

    private void StartContinuedVitalTable(string[] headers, double[] widths, double rowHeight)
    {
        CreatePage();
        AddSectionHeading("VITAL SIGNS (CONTINUED)", TableHeaderHeight + rowHeight);
        AddTableHeader(headers, widths, "VITAL SIGNS-CONTINUED");
    }

    private void AddSectionHeading(string title, double requiredAfter)
    {
        EnsureSpace(SectionHeight + 8 + requiredAfter);
        var border = new Border
        {
            Width = ContentWidth,
            Height = SectionHeight,
            Background = ReportPrintComponents.SectionBackgroundBrush,
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(8, 4, 8, 4),
            Tag = "section-heading",
            Child = new TextBlock
            {
                Text = title,
                FontFamily = new FontFamily("Arial"),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = PrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        FixedPage.SetLeft(border, Margin);
        FixedPage.SetTop(border, _top);
        _page.Children.Add(border);
        _top += SectionHeight + 8;
    }

    private void AddCell(
        string text,
        double left,
        double top,
        double width,
        double height,
        Brush background,
        Brush foreground,
        FontWeight weight,
        string tag)
    {
        var textBlock = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Arial"),
            FontSize = 8,
            FontWeight = weight,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            Tag = tag
        };
        var border = new Border
        {
            Width = width,
            Height = height,
            Background = background,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(4, 2, 4, 2),
            Tag = tag,
            Child = textBlock
        };
        FixedPage.SetLeft(border, left);
        FixedPage.SetTop(border, top);
        _page.Children.Add(border);
    }

    private void AddMeasuredText(
        string text,
        double left,
        double top,
        double width,
        double height,
        double fontSize,
        FontWeight weight,
        Brush foreground,
        string tag)
    {
        var textBlock = new TextBlock
        {
            Text = text,
            Width = width,
            Height = height,
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            Tag = tag
        };
        FixedPage.SetLeft(textBlock, left);
        FixedPage.SetTop(textBlock, top);
        _page.Children.Add(textBlock);
    }

    private void EnsureSpace(double height)
    {
        if (_top + height > ContentBottom)
        {
            CreatePage();
        }
    }

    private void AddEndMarker()
    {
        const string text = "END OF PRENATAL CARE REPORT";
        var height = MeasureHeight(text, ContentWidth, 12, FontWeights.Bold) + 8;
        EnsureSpace(height + 5);
        AddMeasuredText(text, Margin, _top + 4, ContentWidth, height, 12, FontWeights.Bold, PrimaryBrush, "end-marker");
        _top += height + 8;
    }

    private FixedDocument BuildDocument()
    {
        var document = new FixedDocument();
        document.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);
        for (var index = 0; index < _pages.Count; index++)
        {
            ReportPrintComponents.AddPageFooter(_pages[index], index + 1, _pages.Count, _clinicName);
            document.Pages.Add(new PageContent { Child = _pages[index] });
        }
        return document;
    }

    private static double MeasureRowHeight(string[] values, double[] widths, bool header = false)
    {
        const double size = 8;
        var weight = header ? FontWeights.Bold : FontWeights.Normal;
        return Math.Max(header ? TableHeaderHeight : 30,
            values.Select((value, index) => MeasureHeight(value, widths[index] - CellPadding - 2, size, weight) + CellPadding).Max());
    }

    private static double MeasureHeight(string text, double width, double fontSize, FontWeight weight)
    {
        var block = new TextBlock
        {
            Text = string.IsNullOrEmpty(text) ? " " : text,
            Width = width,
            FontFamily = new FontFamily("Arial"),
            FontSize = fontSize,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap
        };
        block.Measure(new Size(width, double.PositiveInfinity));
        return Math.Ceiling(block.DesiredSize.Height + 2);
    }

    private static string TakeFittingPrefix(string text, double width, double maxHeight, double fontSize)
    {
        if (text.Length == 0)
        {
            return " ";
        }
        var low = 1;
        var high = text.Length;
        var best = 0;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (MeasureHeight(text[..middle], width, fontSize, FontWeights.Normal) <= maxHeight)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        if (best == 0)
        {
            throw new InvalidOperationException("Prenatal Care report cannot fit a line of clinical note text above the footer.");
        }
        if (best < text.Length)
        {
            var breakAt = text.LastIndexOfAny([' ', '\t', '\r', '\n'], best - 1, best);
            if (breakAt >= best * 0.75)
            {
                best = breakAt + 1;
            }
            if (best > 0 && best < text.Length && char.IsHighSurrogate(text[best - 1]) && char.IsLowSurrogate(text[best]))
            {
                best--;
            }
            if (best > 0 && best < text.Length && text[best - 1] == '\r' && text[best] == '\n')
            {
                best--;
            }
        }
        return text[..best];
    }

    private string FormatNumber<T>(T? value) where T : struct, IFormattable =>
        value.HasValue ? value.Value.ToString(null, CultureInfo.CurrentCulture) : "—";

    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    private sealed record VisitContext(string PatientName, string PatientNumber, string VisitDate, string PregnancyStatus);
    private sealed record VitalRow(int Id, string[] Values);
}
