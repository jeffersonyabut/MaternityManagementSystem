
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

public partial class LaboratoryResultsReportView : UserControl
{
    private readonly LaboratoryResultsReportViewModel _viewModel;

    private const double PageWidth = ReportPrintComponents.LandscapePageWidth;
    private const double PageHeight = ReportPrintComponents.LandscapePageHeight;
    private const double MarginSize = ReportPrintComponents.LandscapeMargin;
    private const double ContentWidth = ReportPrintComponents.LandscapeContentWidth;
    private const double FooterTop = ReportPrintComponents.LandscapeFooterTop;
    private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;

    public event Action? BackRequested;

    public LaboratoryResultsReportView(
        LaboratoryResultsReportViewModel viewModel)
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
            !_viewModel.HasLaboratoryResults)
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

            var clinicName = string.IsNullOrWhiteSpace(
                clinicSetting?.Value)
                ? SystemSettingDefaults.Values[
                    SystemSettingKeys.Clinic.Name]
                : clinicSetting.Value;

            var document = CreatePrintDocument(
                _viewModel.Report,
                clinicName,
                app.RegionalSettings);

            var previewWindow = new ReportPreviewWindow(
                document,
                "Goldi | Laboratory Results Report - Print Preview",
                "Goldi | Laboratory Results Report",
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
        LaboratoryResultsReport report,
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

        if (report.LaboratoryResults.Count == 0)
        {
            composer.AddText(
                "NO LABORATORY RECORDS FOUND",
                13,
                FontWeights.Bold,
                ReportPrintComponents.PrimaryTextBrush,
                TextAlignment.Center,
                35);
        }
        else
        {
            composer.AddLaboratoryResults();
        }

        composer.AddText(
            "END OF LABORATORY RESULTS REPORT",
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
        return string.IsNullOrWhiteSpace(value) ? "—" : value;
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
            : "Any";
    }

    private static string FormatRecordDate(
        DateOnly? date,
        RegionalSettingsService regionalSettingsService)
    {
        return LaboratoryResultsReportViewModel.FormatRecordDate(
            date,
            regionalSettingsService);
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
            "STATUS AND DATES",
            "PATIENT AND TEST",
            "RECORDED RESULT DETAILS"
        ];

        private static readonly double[] ColumnWidths =
        [
            300,
            280,
            396
        ];

        private const double TableRowHeight = 72;

        public List<FixedPage> Pages { get; } = [];

        private readonly LaboratoryResultsReport _report;
        private readonly string _clinicName;
        private readonly RegionalSettingsService _regionalSettingsService;

        private FixedPage _currentPage = null!;
        private double _currentTop;
        private string _activeContinuationContext = string.Empty;

        public ReportPageComposer(
            LaboratoryResultsReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService)
        {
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
                "LABORATORY RESULTS REPORT",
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
                    "Total Laboratory Records",
                    _report.TotalLaboratoryRecords.ToString(),
                    "Unique Patients",
                    _report.LaboratoryResults
                        .Select(result => result.PatientId)
                        .Distinct()
                        .Count()
                        .ToString()
                },
                new[]
                {
                    "Requested",
                    _report.RequestedCount.ToString(),
                    "Awaiting Result",
                    _report.AwaitingResultCount.ToString()
                },
                new[]
                {
                    "Resulted",
                    _report.ResultedCount.ToString(),
                    "Unknown / Unclassified",
                    _report.UnknownUnclassifiedCount.ToString()
                },
                new[]
                {
                    "Record Date From",
                    FormatDate(
                        _report.StartDate,
                        _regionalSettingsService),
                    "Record Date To",
                    FormatDate(
                        _report.EndDate,
                        _regionalSettingsService)
                },
                new[]
                {
                    "Patient Search",
                    Display(_report.SearchTerm),
                    "Laboratory Test",
                    Display(_report.TestName)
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

        public void AddLaboratoryResults()
        {
            AddSectionTitle("LABORATORY RESULTS", 70);

            AddTableHeader();

            foreach (var result in _report.LaboratoryResults)
            {
                var patient = result.Patient;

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

                var statusAndDates = string.Join(
                    Environment.NewLine,
                    $"Status: {LaboratoryResultsReportViewModel.GetStatusDisplay(result.Status)}",
                    $"Requested: {FormatRecordDate(result.RequestedDate, _regionalSettingsService)}",
                    $"Test date: {FormatRecordDate(result.TestDate, _regionalSettingsService)}");

                var patientAndTest = string.Join(
                    Environment.NewLine,
                    $"Patient No.: {Display(patient?.PatientNumber)}",
                    $"Patient: {Display(patientName)}",
                    $"Test: {Display(result.TestName)}");
                _activeContinuationContext = $"Patient No.: {Display(patient?.PatientNumber)} | Patient: {Display(patientName)} | Test record continued";

                var resultDetails = new List<string>
                {
                    $"Result: {LaboratoryResultsReportViewModel.FormatResultValue(result.Result)}"
                };

                if (!string.IsNullOrWhiteSpace(result.Unit))
                {
                    resultDetails.Add($"Unit: {result.Unit}");
                }

                if (!string.IsNullOrWhiteSpace(result.ReferenceRange))
                {
                    resultDetails.Add($"Reference range: {result.ReferenceRange}");
                }

                if (!string.IsNullOrWhiteSpace(result.Notes))
                {
                    resultDetails.Add($"Notes: {result.Notes}");
                }

                var values = new[]
                {
                    statusAndDates,
                    patientAndTest,
                    string.Join(Environment.NewLine, resultDetails)
                };

                double rowHeight = CalculateRowHeight(values);

                if (_currentTop + rowHeight > ContentBottom)
                {
                    CreateNewPage();

                    AddSectionTitle("LABORATORY RESULTS · CONTINUED");

                    AddTableHeader();
                }

                if (rowHeight <= ContentBottom - _currentTop)
                    AddTableRow(values, rowHeight);
                else
                    AddOversizedLaboratoryRow(values);
            }

            _currentTop += 14;
        }

        private static double CalculateRowHeight(string[] values)
        {
            return Math.Max(TableRowHeight, values.Select((value, index) =>
                ReportPrintComponents.MeasureWrappedTextHeight(value, ColumnWidths[index] - 12, 7.5, FontWeights.Normal) + 10).Max());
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
                var measuredHeight = Math.Max(rowHeight, row.Select((value, index) => ReportPrintComponents.MeasureWrappedTextHeight(value, columnWidths[index] - 12, 8, FontWeights.Normal) + 10).Max());
                if (_currentTop + measuredHeight > ContentBottom)
                {
                    CreateNewPage();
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

        private void AddOversizedLaboratoryRow(string[] values)
        {
            var remaining = values.ToArray();
            var part = 1;
            while (remaining.Any(value => value.Length > 0))
            {
                if (_currentTop + 70 > ContentBottom)
                {
                    CreateNewPage();
                    if (part > 1)
                    {
                        var contextHeight = ReportPrintComponents.MeasureWrappedTextHeight(_activeContinuationContext, ContentWidth, 9, FontWeights.Bold);
                        var context = new TextBlock { Text = _activeContinuationContext, Width = ContentWidth, Height = contextHeight, FontFamily = new FontFamily("Arial"), FontSize = 9, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
                        FixedPage.SetLeft(context, MarginSize); FixedPage.SetTop(context, _currentTop); _currentPage.Children.Add(context); _currentTop += contextHeight + 4;
                    }
                    AddSectionTitle($"LABORATORY RESULTS — CONTINUED · RECORD PART {part}", 64);
                    AddTableHeader();
                }
                var available = ContentBottom - _currentTop;
                var chunks = remaining.Select((value, index) => ReportPrintComponents.TakeFittingTextPrefix(value, ColumnWidths[index] - 12, available - 10, 7.5, FontWeights.Normal)).ToArray();
                var height = Math.Min(available, Math.Max(TableRowHeight, chunks.Select((chunk, index) => ReportPrintComponents.MeasureWrappedTextHeight(chunk, ColumnWidths[index] - 12, 7.5, FontWeights.Normal) + 10).Max()));
                AddTableRow(chunks, height);
                remaining = remaining.Select((value, index) => value[chunks[index].Length..]).ToArray();
                part++;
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
                    AddSectionTitle("REPORT SUMMARY - CONTINUED", 64);
                    AddSimpleTableHeader(headers, widths);
                }
                var capacity = ContentBottom - _currentTop;
                var chunks = remaining.Select((value, index) => ReportPrintComponents.TakeFittingTextPrefix(value, widths[index] - 12, capacity - 10, 8, FontWeights.Normal)).ToArray();
                var height = Math.Max(30, chunks.Select((chunk, index) => ReportPrintComponents.MeasureWrappedTextHeight(chunk, widths[index] - 12, 8, FontWeights.Normal) + 10).Max());
                AddSimpleTableRow(chunks, widths, height);
                remaining = remaining.Select((value, index) => value[chunks[index].Length..]).ToArray();
                first = false;
            }
        }
    }
}
