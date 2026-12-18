
using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels.Reports;

namespace MaternityManagementSystem.Views.Reports;

public partial class PregnancySummaryReportView : UserControl
{
    private readonly PregnancySummaryReportViewModel _viewModel;

    private const double PageWidth = ReportPrintComponents.LandscapePageWidth;
    private const double PageHeight = ReportPrintComponents.LandscapePageHeight;
    private const double MarginSize = ReportPrintComponents.LandscapeMargin;
    private const double ContentWidth = ReportPrintComponents.LandscapeContentWidth;
    private const double FooterTop = ReportPrintComponents.LandscapeFooterTop;
    private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;

    public event Action? BackRequested;

    public PregnancySummaryReportView(
        PregnancySummaryReportViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();

        _viewModel = viewModel;
        DataContext = _viewModel;
    }

    private void BackButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        BackRequested?.Invoke();
    }

    private async void PrintPreviewButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Report is null ||
            !_viewModel.HasPregnancies)
        {
            return;
        }

        try
        {
            var app = (App)Application.Current;

            var systemSettingService = new SystemSettingService(
                new SystemSettingRepository(),
                new AuthorizationService(app.SessionService),
                app.SessionService);

            var clinicSetting =
                await systemSettingService.GetByKeyAsync(
                    SystemSettingKeys.Clinic.Name);

            var clinicName = string.IsNullOrWhiteSpace(clinicSetting?.Value)
                ? SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]
                : clinicSetting.Value;

            var document = CreatePrintDocument(
                _viewModel.Report,
                clinicName,
                app.RegionalSettings);

            var previewWindow = new ReportPreviewWindow(
                document,
                "Goldi | Pregnancy Summary Report - Print Preview",
                $"{clinicName} - Pregnancy Summary Report",
                PageOrientation.Landscape,
                Window.GetWindow(this))
            {
                Width = 1100,
                Height = 750
            };
            previewWindow.ShowDialog();
        }
        catch (Exception ex)
        {
            MaternityManagementSystem.Services.SafeUserFacingErrors.TraceFailure("report preview", ex);
            MessageBox.Show(
                "Unable to prepare the report preview. Please try again. If the problem continues, contact support.",
                "Print Preview Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static FixedDocument CreatePrintDocument(
        PregnancySummaryReport report,
        string clinicName,
        RegionalSettingsService regionalSettingsService)
    {
        ArgumentNullException.ThrowIfNull(regionalSettingsService);

        var document = new FixedDocument();

        document.DocumentPaginator.PageSize =
            new Size(PageWidth, PageHeight);

        var composer = new ReportPageComposer(
            report,
            clinicName,
            regionalSettingsService);

        composer.AddReportSummary();
        composer.AddPregnancies();

        composer.AddText(
            "END OF PREGNANCY SUMMARY REPORT",
            11,
            FontWeights.Bold,
            ReportPrintComponents.PrimaryTextBrush,
            TextAlignment.Center,
            25);

        var pages = composer.Pages;

        for (var i = 0; i < pages.Count; i++)
        {
            ReportPrintComponents.AddPageFooter(
                pages[i],
                i + 1,
                pages.Count,
                clinicName);

            document.Pages.Add(
                new PageContent
                {
                    Child = pages[i]
                });
        }

        return document;
    }

    private static string Display(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? "—"
            : value.Trim();
    }

    private static string FormatDate(
        DateOnly date,
        RegionalSettingsService regionalSettingsService)
    {
        return regionalSettingsService.FormatDate(date);
    }

    private static string FormatDate(
        DateOnly? date,
        RegionalSettingsService regionalSettingsService)
    {
        return date.HasValue
            ? FormatDate(date.Value, regionalSettingsService)
            : "—";
    }

    private static string FormatDateRange(
        DateOnly? date,
        RegionalSettingsService regionalSettingsService)
    {
        return date.HasValue
            ? FormatDate(date.Value, regionalSettingsService)
            : "Any";
    }

    private static string FormatDateTime(
        DateTime utc,
        RegionalSettingsService regionalSettingsService)
    {
        return regionalSettingsService.FormatDateTime(utc);
    }

    private sealed class ReportPageComposer
    {
        private static readonly string[] TableHeaders =
        [
            "Patient No.",
            "Patient Name",
            "Status",
            "LMP",
            "EDD",
            "End Date",
            "Outcome",
            "Clinical Details"
        ];

        private static readonly double[] ColumnWidths =
        [
            90,
            145,
            75,
            85,
            85,
            85,
            110,
            301
        ];

        private const double TableRowHeight = 76;
        private const double CellPadding = 10;

        public List<FixedPage> Pages { get; } = [];

        private readonly PregnancySummaryReport _report;
        private readonly string _clinicName;
        private readonly RegionalSettingsService _regionalSettingsService;

        private FixedPage _currentPage = null!;
        private double _currentTop;

        public ReportPageComposer(
            PregnancySummaryReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService)
        {
            ArgumentNullException.ThrowIfNull(report);

            _report = report;
            _clinicName = clinicName;

            _regionalSettingsService =
                regionalSettingsService
                ?? throw new ArgumentNullException(
                    nameof(regionalSettingsService));

            CreateNewPage();
        }

        private void CreateNewPage()
        {
            _currentPage = ReportPrintComponents.CreateLandscapePage();

            Pages.Add(_currentPage);

            ReportPrintComponents.AddReportHeader(
                _currentPage,
                _clinicName,
                "PREGNANCY SUMMARY REPORT",
                $"Generated: {FormatDateTime(_report.GeneratedAtUtc, _regionalSettingsService)}",
                9);

            _currentTop = ReportPrintComponents.LandscapeHeaderContentTop;
        }

        private void EnsureSpace(double requiredHeight)
        {
            if (_currentTop + requiredHeight > ContentBottom)
            {
                CreateNewPage();
            }
        }

        public void AddText(
            string text,
            double fontSize,
            FontWeight fontWeight,
            Brush foreground,
            TextAlignment alignment = TextAlignment.Left,
            double height = 24)
        {
            EnsureSpace(height + 5);

            ReportPrintComponents.AddText(
                _currentPage,
                text,
                MarginSize,
                _currentTop,
                ContentWidth,
                height,
                fontSize,
                foreground,
                fontWeight,
                alignment);

            _currentTop += height + 5;
        }

        private void AddSectionTitle(string title, double followingHeight = 0)
        {
            EnsureSpace(38 + followingHeight);
            ReportPrintComponents.AddSectionHeading(_currentPage, title, MarginSize, _currentTop, ContentWidth);
            _currentTop += 38;
        }

        public void AddReportSummary()
        {
            var rows = new List<string[]>
            {
                new[]
                {
                    "Total Pregnancies",
                    _report.TotalPregnancies.ToString(),
                    "Unique Patients",
                    _report.UniquePatientCount.ToString()
                },
                new[]
                {
                    "LMP Start Date",
                    FormatDateRange(
                        _report.StartDate,
                        _regionalSettingsService),
                    "LMP End Date",
                    FormatDateRange(
                        _report.EndDate,
                        _regionalSettingsService)
                },
                new[]
                {
                    "Patient Search",
                    Display(_report.SearchTerm),
                    "Pregnancy Status",
                    Display(_report.Status)
                }
            };

            AddSectionTitle("REPORT SUMMARY", 70);
            AddTable(
                ["Filter / Metric", "Value", "Filter / Metric", "Value"],
                rows,
                [145, 343, 145, 343],
                30);

            _currentTop += 16;
        }

        public void AddPregnancies()
        {
            AddSectionTitle("PREGNANCY RECORDS", 70);

            AddTableHeader();

            if (_report.Pregnancies.Count == 0)
            {
                AddText(
                    "NO PREGNANCY RECORDS FOUND",
                    13,
                    FontWeights.Bold,
                    ReportPrintComponents.PrimaryTextBrush,
                    TextAlignment.Center,
                    35);

                return;
            }

            foreach (var pregnancy in _report.Pregnancies)
            {
                var patient = pregnancy.Patient;

                var patientName = patient is null
                    ? "Unknown patient"
                    : string.Join(
                        " ",
                        new[]
                        {
                            patient.FirstName,
                            patient.MiddleName,
                            patient.LastName
                        }.Where(value =>
                            !string.IsNullOrWhiteSpace(value)));

                var gestationalAge =
                    pregnancy.GestationalAgeAtEndWeeks.HasValue
                        ? $"{pregnancy.GestationalAgeAtEndWeeks.Value} weeks " +
                          $"{pregnancy.GestationalAgeAtEndDays.GetValueOrDefault()} days"
                        : "Not recorded";

                var clinicalDetails = string.Join(
                    "\n",
                    new[]
                    {
                        $"Gestational Age: {gestationalAge}",
                        $"Infants: {pregnancy.NumberOfInfants?.ToString() ?? "—"} | " +
                        $"Living Children: {pregnancy.LivingChildrenCount?.ToString() ?? "—"}",
                        $"Complications: {Display(pregnancy.Complications)}",
                        $"Notes: {Display(pregnancy.Notes)}"
                    });

                var values = new[]
                {
                    Display(patient?.PatientNumber),
                    Display(patientName),
                    Display(pregnancy.Status),
                    FormatDate(
                        pregnancy.LastMenstrualPeriod,
                        _regionalSettingsService),
                    FormatDate(
                        pregnancy.EstimatedDueDate,
                        _regionalSettingsService),
                    FormatDate(
                        pregnancy.PregnancyEndDate,
                        _regionalSettingsService),
                    Display(pregnancy.PregnancyOutcome),
                    clinicalDetails
                };

                var measuredHeight = MeasureRowHeight(values);
                if (_currentTop + measuredHeight > ContentBottom)
                {
                    CreateNewPage();
                    AddSectionTitle("PREGNANCY RECORDS - CONTINUED", 68);
                    AddTableHeader();
                }

                if (measuredHeight <= ContentBottom - _currentTop)
                {
                    AddTableRow(values, measuredHeight);
                }
                else
                {
                    AddOversizedPregnancyRow(values);
                }
            }

            _currentTop += 14;
        }

        private void AddTable(
            string[] headers,
            List<string[]> rows,
            double[] columnWidths,
            double rowHeight)
        {
            AddSimpleTableHeader(headers, columnWidths);

            foreach (var row in rows)
            {
                var measuredHeight = Math.Max(rowHeight, MeasureRowHeight(row, columnWidths, 8));
                if (_currentTop + measuredHeight > ContentBottom)
                {
                    CreateNewPage();
                    ReportPrintComponents.AddSectionHeading(_currentPage, "REPORT SUMMARY - CONTINUED", MarginSize, _currentTop, ContentWidth);
                    _currentTop += 38;
                    AddSimpleTableHeader(headers, columnWidths);
                }

                if (measuredHeight > ContentBottom - _currentTop)
                {
                    AddOversizedSummaryRow(row, columnWidths, headers);
                    continue;
                }

                AddSimpleTableRow(
                    row,
                    columnWidths,
                    measuredHeight);
            }
        }

        private void AddSimpleTableHeader(
            string[] headers,
            double[] columnWidths)
        {
            EnsureSpace(36);

            var left = MarginSize;

            for (var i = 0; i < headers.Length; i++)
            {
                AddCell(
                    headers[i],
                    left,
                    _currentTop,
                    columnWidths[i],
                    30,
                    ReportPrintComponents.PrimaryTextBrush,
                    Brushes.White,
                    true);

                left += columnWidths[i];
            }

            _currentTop += 30;
        }

        private void AddSimpleTableRow(
            string[] values,
            double[] columnWidths,
            double height)
        {
            var left = MarginSize;

            for (var i = 0; i < values.Length; i++)
            {
                AddCell(
                    values[i],
                    left,
                    _currentTop,
                    columnWidths[i],
                    height,
                    Brushes.White,
                    Brushes.Black,
                    false);

                left += columnWidths[i];
            }

            _currentTop += height;
        }

        private void AddTableHeader()
        {
            EnsureSpace(36);

            var left = MarginSize;

            for (var i = 0; i < TableHeaders.Length; i++)
            {
                AddCell(
                    TableHeaders[i],
                    left,
                    _currentTop,
                    ColumnWidths[i],
                    32,
                    ReportPrintComponents.PrimaryTextBrush,
                    Brushes.White,
                    true);

                left += ColumnWidths[i];
            }

            _currentTop += 32;
        }

        private void AddTableRow(
            string[] values,
            double height)
        {
            var left = MarginSize;

            for (var i = 0; i < values.Length; i++)
            {
                AddCell(
                    values[i],
                    left,
                    _currentTop,
                    ColumnWidths[i],
                    height,
                    Brushes.White,
                    Brushes.Black,
                    false);

                left += ColumnWidths[i];
            }

            _currentTop += height;
        }

        private void AddCell(
            string text,
            double left,
            double top,
            double width,
            double height,
            Brush background,
            Brush foreground,
            bool isHeader)
        {
            var textBlock = new TextBlock { Text = text, FontFamily = new FontFamily("Arial"), FontSize = isHeader ? 8 : 7.5, FontWeight = isHeader ? FontWeights.Bold : FontWeights.Normal, Foreground = isHeader ? ReportPrintComponents.PrimaryTextBrush : foreground, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 2, 4, 2) };
            var border = new Border { Width = width, Height = height, Background = isHeader ? Brushes.Transparent : background, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0.5), Child = textBlock };
            FixedPage.SetLeft(border, left); FixedPage.SetTop(border, top); _currentPage.Children.Add(border);
        }

        private static double MeasureRowHeight(string[] values) => Math.Max(TableRowHeight, values.Select((value, index) => ReportPrintComponents.MeasureWrappedTextHeight(value, ColumnWidths[index] - CellPadding, 7.5, FontWeights.Normal) + CellPadding).Max());

        private static double MeasureRowHeight(string[] values, double[] widths, double fontSize) => Math.Max(30, values.Select((value, index) => ReportPrintComponents.MeasureWrappedTextHeight(value, widths[index] - CellPadding, fontSize, FontWeights.Normal) + CellPadding).Max());

        private void AddOversizedPregnancyRow(string[] values)
        {
            var remaining = values.ToArray();
            var firstSegment = true;
            while (remaining.Any(value => value.Length > 0))
            {
                if (!firstSegment && _currentTop + 70 > ContentBottom)
                {
                    CreateNewPage();
                    var context = $"Patient No.: {values[0]} | Patient: {values[1]} | PREGNANCY RECORD CONTINUED";
                    var contextHeight = ReportPrintComponents.MeasureWrappedTextHeight(context, ContentWidth, 9, FontWeights.Bold);
                    var contextBlock = new TextBlock { Text = context, Width = ContentWidth, Height = contextHeight, FontFamily = new FontFamily("Arial"), FontSize = 9, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
                    FixedPage.SetLeft(contextBlock, MarginSize); FixedPage.SetTop(contextBlock, _currentTop); _currentPage.Children.Add(contextBlock); _currentTop += contextHeight + 4;
                    AddSectionTitle("PREGNANCY RECORDS — CONTINUED", 32);
                    AddTableHeader();
                }
                var capacity = ContentBottom - _currentTop;
                var chunks = remaining.Select((value, index) => ReportPrintComponents.TakeFittingTextPrefix(value, ColumnWidths[index] - CellPadding, capacity - CellPadding, 7.5, FontWeights.Normal)).ToArray();
                var height = Math.Min(capacity, MeasureRowHeight(chunks));
                AddTableRow(chunks, height);
                remaining = remaining.Select((value, index) => value[chunks[index].Length..]).ToArray();
                firstSegment = false;
            }
        }

        private void AddOversizedSummaryRow(string[] values, double[] widths, string[] headers)
        {
            var remaining = values.ToArray();
            var first = true;
            while (remaining.Any(value => value.Length > 0))
            {
                if (!first)
                {
                    CreateNewPage();
                    ReportPrintComponents.AddSectionHeading(_currentPage, "REPORT SUMMARY - CONTINUED", MarginSize, _currentTop, ContentWidth);
                    _currentTop += 38;
                    AddSimpleTableHeader(headers, widths);
                }
                var capacity = ContentBottom - _currentTop;
                var chunks = remaining.Select((value, index) => ReportPrintComponents.TakeFittingTextPrefix(value, widths[index] - CellPadding, capacity - CellPadding, 8, FontWeights.Normal)).ToArray();
                var height = Math.Max(30, chunks.Select((chunk, index) => ReportPrintComponents.MeasureWrappedTextHeight(chunk, widths[index] - CellPadding, 8, FontWeights.Normal) + CellPadding).Max());
                AddSimpleTableRow(chunks, widths, height);
                remaining = remaining.Select((value, index) => value[chunks[index].Length..]).ToArray();
                first = false;
            }
        }
    }
}
