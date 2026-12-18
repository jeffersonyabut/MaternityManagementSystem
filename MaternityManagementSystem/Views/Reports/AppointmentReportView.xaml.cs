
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

public partial class AppointmentReportView : UserControl
{
    private readonly AppointmentReportViewModel _viewModel;

    private const double PageWidth = ReportPrintComponents.LandscapePageWidth;
    private const double PageHeight = ReportPrintComponents.LandscapePageHeight;
    private const double MarginSize = ReportPrintComponents.LandscapeMargin;
    private const double ContentWidth = ReportPrintComponents.LandscapeContentWidth;
    private const double FooterTop = ReportPrintComponents.LandscapeFooterTop;
    private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;

    public event Action? BackRequested;

    public AppointmentReportView(
        AppointmentReportViewModel viewModel)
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
            !_viewModel.HasAppointments)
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
                "Goldi | Appointment Report - Print Preview",
                $"{clinicName} - Appointment Report",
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
        AppointmentReport report,
        string clinicName,
        RegionalSettingsService regionalSettingsService)
    {
        var document = new FixedDocument();

        document.DocumentPaginator.PageSize =
            new Size(PageWidth, PageHeight);

        var composer = new ReportPageComposer(
            report,
            clinicName,
            regionalSettingsService);

        composer.AddReportSummary();
        composer.AddAppointments();

        composer.AddText(
            "END OF APPOINTMENT REPORT",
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



    private static string FormatTime(TimeOnly time)
    {
        return time.ToString("hh:mm tt");
    }

    private static string FormatTime(TimeOnly? time)
    {
        return time.HasValue
            ? FormatTime(time.Value)
            : "—";
    }



    private sealed class ReportPageComposer
    {
        private static readonly string[] TableHeaders =
        [
            "Date",
            "Start Time",
            "End Time",
            "Patient No.",
            "Patient Name",
            "Purpose",
            "Status"
        ];

        private static readonly double[] ColumnWidths =
        [
            105,
            85,
            85,
            105,
            170,
            220,
            166
        ];

        private const double CellFontSize = 7.5;
        private const double CellHorizontalPadding = 8;
        private const double CellVerticalPadding = 4;
        private const double MinimumRowHeight = 24;

        public List<FixedPage> Pages { get; } = [];

        private readonly AppointmentReport _report;
        private readonly string _clinicName;
        private readonly RegionalSettingsService _regionalSettingsService;

        private FixedPage _currentPage = null!;
        private double _currentTop;

        public ReportPageComposer(
            AppointmentReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService)
        {
            _report = report;
            _clinicName = clinicName;
            _regionalSettingsService = regionalSettingsService;

            CreateNewPage();
        }

        private void CreateNewPage()
        {
            _currentPage = ReportPrintComponents.CreateLandscapePage();

            Pages.Add(_currentPage);

            ReportPrintComponents.AddReportHeader(
                _currentPage,
                _clinicName,
                "APPOINTMENT REPORT",
                $"Generated: {_regionalSettingsService.FormatDateTime(_report.GeneratedAtUtc)}",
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

        private void AddSectionTitle(string title)
        {
            EnsureSpace(42);
            ReportPrintComponents.AddSectionHeading(_currentPage, title, MarginSize, _currentTop, ContentWidth);
            _currentTop += 38;
        }

        public void AddReportSummary()
        {
            AddSectionTitle("REPORT SUMMARY");

            var rows = new List<string[]>
            {
                new[]
                {
                    "Total Appointments",
                    _report.TotalAppointments.ToString(),
                    "Unique Patients",
                    _report.UniquePatientCount.ToString()
                },
                new[]
                {
                    "Appointment Date From",
                    _report.StartDate.HasValue
                        ? _regionalSettingsService.FormatDate(_report.StartDate.Value)
                        : "Any",
                    "Appointment Date To",
                    _report.EndDate.HasValue
                        ? _regionalSettingsService.FormatDate(_report.EndDate.Value)
                        : "Any",
                },
                new[]
                {
                    "Patient Search",
                    Display(_report.SearchTerm),
                    "Appointment Status",
                    Display(_report.Status)
                }
            };

            AddTable(
                ["Filter / Metric", "Value", "Filter / Metric", "Value"],
                rows,
                [145, 343, 145, 343],
                30);

            _currentTop += 16;
        }

        public void AddAppointments()
        {
            EnsureSpace(98); // Keep section heading, table header, and at least one row together.
            AddSectionTitle("APPOINTMENT RECORDS");

            AddTableHeader();

            if (_report.Appointments.Count == 0)
            {
                AddText(
                    "NO APPOINTMENTS FOUND",
                    13,
                    FontWeights.Bold,
                    ReportPrintComponents.PrimaryTextBrush,
                    TextAlignment.Center,
                    35);

                return;
            }

            foreach (var appointment in _report.Appointments)
            {
                var patient = appointment.Patient;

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

                var values = new[]
                {
                    _regionalSettingsService.FormatDate(appointment.AppointmentDate),
                    FormatTime(appointment.StartTime),
                    FormatTime(appointment.EndTime),
                    Display(patient?.PatientNumber),
                    Display(patientName),
                    Display(appointment.Purpose),
                    Display(appointment.Status)
                };

                AddMeasuredAppointment(values);
            }

            _currentTop += 14;
        }

        private void AddMeasuredAppointment(string[] values)
        {
            var rowHeight = Math.Max(MinimumRowHeight, values.Select((value, index) =>
                ReportPrintComponents.MeasureWrappedTextHeight(value,
                    ColumnWidths[index] - CellHorizontalPadding, CellFontSize, FontWeights.Normal)
                + CellVerticalPadding).Max());
            if (rowHeight <= ContentBottom - 180)
            {
                if (_currentTop + rowHeight > ContentBottom) StartAppointmentContinuation();
                DrawAppointmentRow(values, rowHeight);
                return;
            }

            var remaining = values.ToArray();
            var continued = false;
            while (remaining.Any(value => value.Length > 0))
            {
                if (continued || _currentTop + MinimumRowHeight > ContentBottom) StartAppointmentContinuation();
                var chunkHeight = ContentBottom - _currentTop;
                var chunks = new string[remaining.Length];
                for (var i = 0; i < remaining.Length; i++)
                {
                    chunks[i] = remaining[i].Length == 0 ? string.Empty : ReportPrintComponents.TakeFittingTextPrefix(
                        remaining[i], ColumnWidths[i] - CellHorizontalPadding,
                        chunkHeight - CellVerticalPadding, CellFontSize, FontWeights.Normal);
                    remaining[i] = remaining[i][chunks[i].Length..];
                }
                if (continued)
                {
                    chunks[0] = values[0] + " (continued)";
                    chunks[1] = values[1]; chunks[2] = values[2]; chunks[3] = values[3];
                }
                var actualHeight = Math.Max(MinimumRowHeight, chunks.Select((value, index) =>
                    ReportPrintComponents.MeasureWrappedTextHeight(value,
                        ColumnWidths[index] - CellHorizontalPadding, CellFontSize, FontWeights.Normal)
                    + CellVerticalPadding).Max());
                DrawAppointmentRow(chunks, actualHeight);
                continued = true;
            }
        }

        private void StartAppointmentContinuation()
        {
            CreateNewPage();
            EnsureSpace(98);
            AddSectionTitle("APPOINTMENT RECORDS · CONTINUED");
            AddTableHeader();
        }

        private void DrawAppointmentRow(string[] values, double height)
        {
            if (_currentTop + height > ContentBottom) StartAppointmentContinuation();
            AddTableRow(values, height);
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
                if (_currentTop + rowHeight > ContentBottom)
                {
                    CreateNewPage();
                    AddSimpleTableHeader(headers, columnWidths);
                }

                AddSimpleTableRow(
                    row,
                    columnWidths,
                    rowHeight);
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
            var textBlock = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Arial"),
                FontSize = isHeader ? 8 : CellFontSize,
                FontWeight = isHeader ? FontWeights.Bold : FontWeights.Normal,
                Foreground = isHeader ? ReportPrintComponents.PrimaryTextBrush : foreground,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.None,
                VerticalAlignment = VerticalAlignment.Center
            };
            var border = new Border
            {
                Width = width,
                Height = height,
                Background = isHeader ? Brushes.Transparent : background,
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0.5),
                Padding = new Thickness(4, 2, 4, 2),
                Child = textBlock
            };
            FixedPage.SetLeft(border, left);
            FixedPage.SetTop(border, top);
            _currentPage.Children.Add(border);
        }
    }
}
