
using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Input;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Views.Reports;

public partial class IndividualPatientRecordReportView : UserControl
{
    private readonly IndividualPatientRecordReport _report;

    public event Action? BackRequested;
    public event Action? AllReportsRequested;

    private const double PageWidth = ReportPrintComponents.LandscapePageWidth;
    private const double PageHeight = ReportPrintComponents.LandscapePageHeight;
    private const double MarginSize = ReportPrintComponents.LandscapeMargin;
    private const double ContentWidth = ReportPrintComponents.LandscapeContentWidth;
    private const double FooterTop = ReportPrintComponents.LandscapeFooterTop;
    private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;

    public IndividualPatientRecordReportView(
        IndividualPatientRecordReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(report.Patient);

        InitializeComponent();

        _report = report;
        DataContext = _report;
    }

    private void BackButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        BackRequested?.Invoke();
    }

    private void AllReportsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        AllReportsRequested?.Invoke();
    }

    private async void PrintPreviewButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            var app = (App)Application.Current;
            var sessionService = app.SessionService;

            var authorizationService =
                new AuthorizationService(sessionService);

            var systemSettingService = new SystemSettingService(
                new SystemSettingRepository(),
                authorizationService,
                sessionService);

            string clinicName;

            try
            {
                var setting = await systemSettingService.GetByKeyAsync(
                    SystemSettingKeys.Clinic.Name);

                clinicName = string.IsNullOrWhiteSpace(setting?.Value)
                    ? SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]
                    : setting.Value;
            }
            catch
            {
                clinicName =
                    SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name];
            }

            var document = CreatePrintDocument(
                _report,
                clinicName,
                app.RegionalSettings);

            var previewWindow = new ReportPreviewWindow(
                document,
                "Goldi | Individual Patient Record - Print Preview",
                "Goldi | Individual Patient Record",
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
        IndividualPatientRecordReport report,
        string clinicName,
        RegionalSettingsService regionalSettingsService)
    {
        ArgumentNullException.ThrowIfNull(regionalSettingsService);

        var document = new FixedDocument();

        document.DocumentPaginator.PageSize =
            new Size(PageWidth, PageHeight);

        var patientFullName = string.Join(
            " ",
            new[]
            {
                report.Patient.FirstName,
                report.Patient.MiddleName,
                report.Patient.LastName
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

        var composer = new ReportPageComposer(
            clinicName,
            patientFullName,
            regionalSettingsService);

        composer.AddPatientInformation(report.Patient);
        composer.AddObstetricHistory(report);
        composer.AddPregnancies(report.Pregnancies);
        composer.AddPrenatalVisits(report.PrenatalVisits);
        composer.AddVitalSigns(report.VitalSigns);
        composer.AddLaboratoryResults(report.LaboratoryResults);

        composer.AddText(
            "END OF INDIVIDUAL PATIENT RECORD",
            12,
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
        DateOnly? date,
        RegionalSettingsService regionalSettingsService)
    {
        return date.HasValue
            ? regionalSettingsService.FormatDate(date.Value)
            : "—";
    }

    private static string FormatDate(
        DateOnly date,
        RegionalSettingsService regionalSettingsService)
    {
        return regionalSettingsService.FormatDate(date);
    }

    private static string FormatDateTime(
        DateTime utc,
        RegionalSettingsService regionalSettingsService)
    {
        return regionalSettingsService.FormatDateTime(utc);
    }

    private static string FormatNumber<T>(T? value)
        where T : struct, IFormattable
    {
        return value.HasValue
            ? value.Value.ToString(null, null)
            : "—";
    }

    private sealed class ReportPageComposer
    {
        private readonly string _clinicName;
        private readonly string _reportPatientName;
        private string _reportPatientNumber = "";
        private string _currentSectionTitle = "PATIENT RECORD";
        private readonly RegionalSettingsService _regionalSettingsService;

        public List<FixedPage> Pages { get; } = [];

        private FixedPage _currentPage = null!;
        private double _currentTop;

        public ReportPageComposer(
            string clinicName,
            string patientName,
            RegionalSettingsService regionalSettingsService)
        {
            _clinicName = clinicName;
            _reportPatientName = string.IsNullOrWhiteSpace(patientName)
                ? "Patient"
                : patientName;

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
                "INDIVIDUAL PATIENT RECORD",
                $"Patient: {Display(_reportPatientName)}",
                10);

            _currentTop = ReportPrintComponents.LandscapeHeaderContentTop;
            if (Pages.Count > 1)
            {
                var context = $"Patient No.: {Display(_reportPatientNumber)} | Patient: {Display(_reportPatientName)} | CONTINUED";
                AddMeasuredText(context, MarginSize, _currentTop, ContentWidth, 9, FontWeights.Bold);
                _currentTop += ReportPrintComponents.MeasureWrappedTextHeight(context, ContentWidth, 9, FontWeights.Bold) + 4;
            }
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
            EnsureSpace(38 + 70);
            _currentSectionTitle = title;
            ReportPrintComponents.AddSectionHeading(_currentPage, title, MarginSize, _currentTop, ContentWidth);
            _currentTop += 38;
        }

        private void AddFieldPair(
            string label,
            string value,
            double left,
            double top,
            double width)
        {
            AddMeasuredText(_currentPage, label, left, top, width, 8, FontWeights.Normal);
            var labelHeight = ReportPrintComponents.MeasureWrappedTextHeight(label, width, 8, FontWeights.Normal);
            AddMeasuredText(_currentPage, Display(value), left, top + labelHeight, width, 9, FontWeights.SemiBold);
        }

        public void AddPatientInformation(Patient patient)
        {
            _reportPatientNumber = patient.PatientNumber ?? "";
            AddSectionTitle("1. PATIENT INFORMATION");

            double columnWidth = ContentWidth / 3;

            var fields = new (string Label, string Value)[]
            {
                ("Patient Number", Display(patient.PatientNumber)),
                ("First Name", Display(patient.FirstName)),
                ("Middle Name", Display(patient.MiddleName)),
                ("Last Name", Display(patient.LastName)),
                ("Date of Birth", FormatDate(
                    patient.DateOfBirth,
                    _regionalSettingsService)),
                ("Sex", Display(patient.Sex)),
                ("Civil Status", Display(patient.CivilStatus)),
                ("Contact Number", Display(patient.ContactNumber)),
                ("Email Address", Display(patient.Email))
            };

            for (var i = 0; i < fields.Length; i++)
            {
                var row = i / 3;
                var column = i % 3;

                var fieldHeight = Math.Max(34, MeasureFieldHeight(fields.Skip(row * 3).Take(3), columnWidth - 16));
                if (column == 0) { EnsureSpace(fieldHeight); _currentTop = Math.Max(_currentTop, ReportPrintComponents.LandscapeHeaderContentTop); }
                AddFieldPair(
                    fields[i].Label,
                    fields[i].Value,
                    MarginSize + (column * columnWidth) + 8,
                    _currentTop,
                    columnWidth - 16);
                if (column == 2) _currentTop += fieldHeight;
            }

            var halfFieldWidth = ContentWidth / 2 - 16;
            var addressHeight = Math.Max(
                MeasureFieldHeight([("Residential Address", Display(patient.Address))], halfFieldWidth),
                MeasureFieldHeight([("Registration Date", FormatDateTime(patient.CreatedAtUtc, _regionalSettingsService))], halfFieldWidth));
            EnsureSpace(addressHeight + 8);
            AddFieldPair(
                "Residential Address",
                Display(patient.Address),
                MarginSize + 8,
                _currentTop,
                halfFieldWidth);

            AddFieldPair(
                "Registration Date",
                FormatDateTime(
                    patient.CreatedAtUtc,
                    _regionalSettingsService),
                MarginSize + ContentWidth / 2,
                _currentTop,
                halfFieldWidth);

            _currentTop += addressHeight + 8;

            var emergencyHeight = Math.Max(
                MeasureFieldHeight([("Emergency Contact Name", Display(patient.EmergencyContactName))], halfFieldWidth),
                MeasureFieldHeight([("Emergency Contact Number", Display(patient.EmergencyContactNumber))], halfFieldWidth));
            EnsureSpace(emergencyHeight + 8);
            AddFieldPair(
                "Emergency Contact Name",
                Display(patient.EmergencyContactName),
                MarginSize + 8,
                _currentTop,
                halfFieldWidth);

            AddFieldPair(
                "Emergency Contact Number",
                Display(patient.EmergencyContactNumber),
                MarginSize + ContentWidth / 2,
                _currentTop,
                halfFieldWidth);

            _currentTop += emergencyHeight + 8;
        }

        public void AddObstetricHistory(
            IndividualPatientRecordReport report)
        {
            AddSectionTitle("2. PREGNANCY AND OBSTETRIC HISTORY");

            var summary = report.ObstetricHistory;

            AddTable(
                ["G", "T", "P", "A", "L", "Unclassified"],
                [
                    [
                        summary.Gravida.ToString(),
                        summary.Term.ToString(),
                        summary.Preterm.ToString(),
                        summary.Abortion.ToString(),
                        summary.LivingChildrenDisplay,
                        summary.UnclassifiedPregnancies.ToString()
                    ]
                ],
                [150, 150, 150, 150, 180, 196]);

            _currentTop += 10;
        }

        public void AddPregnancies(List<Pregnancy> pregnancies)
        {
            AddSectionTitle("3. PREGNANCY RECORDS");

            var rows = pregnancies.Select(p => new string[]
            {
                Display(p.Status),
                FormatDate(p.LastMenstrualPeriod, _regionalSettingsService),
                FormatDate(p.EstimatedDueDate, _regionalSettingsService),
                Display(p.PregnancyOutcome),
                Display(p.DeliveryMethod),
                FormatNumber(p.GestationalAgeAtEndWeeks),
                FormatNumber(p.LivingChildrenCount)
            }).ToList();

            AddTable(
                ["Status", "LMP", "EDD", "Outcome", "Delivery Method", "Weeks", "Living"],
                rows,
                [110, 125, 125, 160, 190, 110, 146]);
        }

        public void AddPrenatalVisits(List<PrenatalVisit> visits)
        {
            AddSectionTitle("4. PRENATAL VISIT HISTORY");

            var rows = visits.Select(v => new string[]
            {
                FormatDate(v.VisitDate, _regionalSettingsService),
                Display(v.Notes)
            }).ToList();

            AddTable(
                ["Visit Date", "Clinical Notes"],
                rows,
                [180, ContentWidth - 180]);
        }

        public void AddVitalSigns(List<VitalSign> vitalSigns)
        {
            AddSectionTitle("5. VITAL SIGNS HISTORY");

            var rows = vitalSigns.Select(v => new string[]
            {
                FormatDateTime(v.RecordedAtUtc, _regionalSettingsService),
                $"{FormatNumber(v.SystolicBloodPressure)}/{FormatNumber(v.DiastolicBloodPressure)}",
                FormatNumber(v.HeartRate),
                FormatNumber(v.RespiratoryRate),
                FormatNumber(v.TemperatureCelsius),
                FormatNumber(v.OxygenSaturation),
                FormatNumber(v.WeightKg),
                FormatNumber(v.FetalHeartRate)
            }).ToList();

            AddTable(
                ["Recorded", "BP", "HR", "RR", "Temp °C", "SpO₂", "Weight kg", "Fetal HR"],
                rows,
                [160, 125, 95, 95, 115, 105, 125, 131]);
        }

        public void AddLaboratoryResults(List<LaboratoryResult> results)
        {
            AddSectionTitle("6. LABORATORY RESULTS");

            var rows = results.Select(r => new string[]
            {
                FormatDate(r.TestDate, _regionalSettingsService),
                Display(r.TestName),
                Display(r.Result),
                Display(r.Unit),
                Display(r.ReferenceRange),
                Display(r.Notes)
            }).ToList();

            AddTable(
                ["Test Date", "Test Name", "Result", "Unit", "Reference Range", "Notes"],
                rows,
                [120, 170, 140, 90, 180, 251]);
        }

        private void AddTable(
            string[] headers,
            List<string[]> rows,
            double[] columnWidths)
        {
            AddTableHeader(headers, columnWidths);

            if (rows.Count == 0)
            {
                AddTableRow(
                    ["No records available."],
                    [ContentWidth],
                    34,
                    false);

                return;
            }

            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var rowHeight = MeasureRowHeight(rows[rowIndex], columnWidths, 8);
                if (_currentTop + rowHeight > ContentBottom)
                {
                    CreateNewPage();
                    ReportPrintComponents.AddSectionHeading(_currentPage, $"{_currentSectionTitle} - CONTINUED", MarginSize, _currentTop, ContentWidth);
                    _currentTop += 38;
                    AddTableHeader(headers, columnWidths);
                }

                if (rowHeight > ContentBottom - _currentTop)
                {
                    AddOversizedRow(rows[rowIndex], columnWidths, headers);
                    continue;
                }

                AddTableRow(
                    rows[rowIndex],
                    columnWidths,
                    rowHeight,
                    rowIndex % 2 == 1);
            }
        }

        private void AddTableHeader(
            string[] headers,
            double[] columnWidths)
        {
            EnsureSpace(64);

            var left = MarginSize;

            for (var i = 0; i < headers.Length; i++)
            {
                AddCell(
                    headers[i],
                    left,
                    _currentTop,
                    columnWidths[i],
                    32,
                    ReportPrintComponents.PrimaryTextBrush,
                    Brushes.White,
                    true);

                left += columnWidths[i];
            }

            _currentTop += 32;
        }

        private void AddTableRow(
            string[] values,
            double[] columnWidths,
            double height,
            bool alternate)
        {
            var left = MarginSize;

            if (values.Length == 1 && columnWidths.Length == 1)
            {
                AddCell(
                    values[0],
                    left,
                    _currentTop,
                    columnWidths[0],
                    height,
                    Brushes.WhiteSmoke,
                    Brushes.Gray,
                    false);

                _currentTop += height;
                return;
            }

            for (var i = 0; i < values.Length; i++)
            {
                AddCell(
                    values[i],
                    left,
                    _currentTop,
                    columnWidths[i],
                    height,
                    alternate ? Brushes.WhiteSmoke : Brushes.White,
                    Brushes.Black,
                    false);

                left += columnWidths[i];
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
            var fontSize = isHeader ? 8 : 8;
            var textBlock = new TextBlock { Text = text, FontFamily = new FontFamily("Arial"), FontSize = fontSize, FontWeight = isHeader ? FontWeights.Bold : FontWeights.Normal, Foreground = isHeader ? ReportPrintComponents.PrimaryTextBrush : foreground, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 2, 4, 2) };
            var border = new Border { Width = width, Height = height, Background = isHeader ? Brushes.Transparent : background, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0.5), Child = textBlock };
            FixedPage.SetLeft(border, left); FixedPage.SetTop(border, top); _currentPage.Children.Add(border);
        }

        private static double MeasureRowHeight(string[] values, double[] widths, double fontSize) => Math.Max(38, values.Select((value, i) => ReportPrintComponents.MeasureWrappedTextHeight(value, widths[i] - 12, fontSize, FontWeights.Normal) + 10).Max());

        private static double MeasureFieldHeight(IEnumerable<(string Label, string Value)> fields, double width) => fields.Select(field => 14 + ReportPrintComponents.MeasureWrappedTextHeight(field.Value, width, 9, FontWeights.SemiBold)).DefaultIfEmpty(34).Max();

        private static void AddMeasuredText(FixedPage page, string text, double left, double top, double width, double fontSize, FontWeight weight)
        {
            var height = ReportPrintComponents.MeasureWrappedTextHeight(text, width, fontSize, weight);
            var block = new TextBlock { Text = text, Width = width, Height = height, FontFamily = new FontFamily("Arial"), FontSize = fontSize, FontWeight = weight, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
            FixedPage.SetLeft(block, left); FixedPage.SetTop(block, top); page.Children.Add(block);
        }

        private void AddMeasuredText(string text, double left, double top, double width, double fontSize, FontWeight weight) =>
            AddMeasuredText(_currentPage, text, left, top, width, fontSize, weight);

        private void AddOversizedRow(string[] values, double[] widths, string[] headers)
        {
            var rest = values.ToArray();
            var firstSegment = true;
            while (rest.Any(value => value.Length > 0))
            {
                if (!firstSegment)
                {
                    CreateNewPage();
                    ReportPrintComponents.AddSectionHeading(_currentPage, $"{_currentSectionTitle} - CONTINUED", MarginSize, _currentTop, ContentWidth); _currentTop += 38;
                    AddTableHeader(headers, widths);
                }
                var capacity = ContentBottom - _currentTop;
                var chunks = rest.Select((value, i) => ReportPrintComponents.TakeFittingTextPrefix(value, widths[i] - 12, capacity - 10, 8, FontWeights.Normal)).ToArray();
                var height = MeasureRowHeight(chunks, widths, 8);
                AddTableRow(chunks, widths, height, false);
                rest = rest.Select((value, i) => value[chunks[i].Length..]).ToArray();
                firstSegment = false;
            }
        }
    }
}
