
using System;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels.Reports;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Views
{
    public partial class PatientMasterListReportView : UserControl
    {
        private readonly PatientMasterListViewModel _viewModel;

        private const double PageWidth = 1056;
        private const double PageHeight = 816;
        private const double MarginSize = 40;
        private const double ContentWidth = PageWidth - (MarginSize * 2);
        private const double ContentBottom = ReportPrintComponents.LandscapeContentBottom;

        private static readonly double[] ColumnWidths =
        [
            100, 180, 105, 65, 100, 120, 306
        ];

        private static readonly string[] Headers =
        [
            "Patient No.",
            "Full Name",
            "Birth Date",
            "Sex",
            "Civil Status",
            "Contact",
            "Address"
        ];



        public PatientMasterListReportView(
            PatientMasterListViewModel viewModel)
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
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                dashboard.ShowReports();
            }
        }


        private async void PrintPreviewButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                var report = _viewModel.Report;

                if (report is null)
                {
                    MessageBox.Show(
                        "Generate a report before opening Print Preview.",
                        "No Report Available",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    return;
                }

                var app = (App)Application.Current;

                var sessionService = app.SessionService;

                var authorizationService = new AuthorizationService(
                    sessionService);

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
                    report,
                    clinicName,
                    app.RegionalSettings);

                var previewWindow = new ReportPreviewWindow(
                    document,
                    "Goldi | Patient Master List - Print Preview",
                    "Goldi | Patient Master List",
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
                MessageBox.Show(
                    ex.ToString(),
                    "Print Preview Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }



        private static FixedDocument CreatePrintDocument(
            PatientMasterListReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService)
        {
            var document = new FixedDocument();

            document.DocumentPaginator.PageSize =
                new Size(PageWidth, PageHeight);

            var patients = report.Patients;

            var pages = new List<FixedPage>();
            var page = CreatePatientPage(pages, report, clinicName, regionalSettingsService);
            // The first-page table header ends at y=279; start patient rows below it.
            var top = 279d;
            if (patients.Count == 0)
            {
                AddText(page, "No matching patient records found.", MarginSize, top + 30,
                    ContentWidth, 35, 13, Brushes.Gray, FontWeights.SemiBold, TextAlignment.Center);
            }
            else
            {
                for (var patientIndex = 0; patientIndex < patients.Count; patientIndex++)
                {
                    var patient = patients[patientIndex];
                    var values = PatientValues(patient, regionalSettingsService);
                    var rowHeight = RowHeight(values);
                    if (rowHeight <= ContentBottom - 140)
                    {
                        if (top + rowHeight > ContentBottom)
                        {
                            page = CreatePatientPage(pages, report, clinicName, regionalSettingsService);
                            top = 139;
                        }
                        AddPatientValues(page, values, top, rowHeight, patientIndex % 2 == 1);
                        top += rowHeight;
                        continue;
                    }

                    var remainingValues = values.ToArray();
                    var continued = false;
                    while (remainingValues.Any(value => value.Length > 0))
                    {
                        if (continued || top + 24 > ContentBottom)
                        {
                            page = CreatePatientPage(pages, report, clinicName, regionalSettingsService);
                            top = 139;
                        }
                        var chunkHeight = ContentBottom - top;
                        var chunks = new string[values.Length];
                        for (var i = 0; i < values.Length; i++)
                        {
                            chunks[i] = remainingValues[i].Length == 0 ? string.Empty : ReportPrintComponents.TakeFittingTextPrefix(
                                remainingValues[i], ColumnWidths[i] - 18, chunkHeight - 8, 8, FontWeights.Normal);
                            remainingValues[i] = remainingValues[i][chunks[i].Length..];
                        }
                        if (continued)
                        {
                            chunks[0] = values[0];
                        }
                        var chunkRowHeight = Math.Max(24, RowHeight(chunks));
                        AddPatientValues(page, chunks, top, chunkRowHeight, patientIndex % 2 == 1);
                        top += chunkRowHeight;
                        continued = true;
                    }
                }
            }

            for (var index = 0; index < pages.Count; index++)
            {
                AddPageFooter(pages[index], index + 1, pages.Count, clinicName);
                document.Pages.Add(new PageContent { Child = pages[index] });
            }

            return document;
        }

        private static FixedPage CreatePatientPage(List<FixedPage> pages, PatientMasterListReport report,
            string clinicName, RegionalSettingsService regionalSettingsService)
        {
            var page = CreatePage();
            var pageNumber = pages.Count + 1;
            AddPageHeading(page, pageNumber, report, clinicName, regionalSettingsService);
            var tableTop = pageNumber == 1 ? 245 : 105;
            AddTableHeader(page, tableTop);
            pages.Add(page);
            return page;
        }

        private static string[] PatientValues(Patient patient, RegionalSettingsService regionalSettingsService)
        {
            var fullName = string.Join(" ", new[] { patient.FirstName, patient.MiddleName, patient.LastName }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            return [patient.PatientNumber, fullName,
                patient.DateOfBirth.HasValue ? regionalSettingsService.FormatDate(patient.DateOfBirth.Value) : "—",
                patient.Sex ?? "", patient.CivilStatus ?? "", patient.ContactNumber ?? "", patient.Address ?? ""];
        }

        private static double RowHeight(string[] values) => Math.Max(24, values.Select((value, index) =>
            ReportPrintComponents.MeasureWrappedTextHeight(value, ColumnWidths[index] - 18, 8, FontWeights.Normal) + 8).Max());

        private static void AddPatientValues(FixedPage page, string[] values, double top, double height, bool alternate)
        {
            var left = MarginSize;
            var background = alternate ? Brushes.WhiteSmoke : Brushes.White;
            for (var index = 0; index < values.Length; index++)
            {
                AddCell(page, values[index], left, top, ColumnWidths[index], height, background, Brushes.Black, false);
                left += ColumnWidths[index];
            }
        }


        private static FixedPage CreatePage()
        {
            return new FixedPage
            {
                Width = PageWidth,
                Height = PageHeight,
                Background = Brushes.White
            };
        }

        private static void AddPageHeading(
            FixedPage page,
            int pageNumber,
            PatientMasterListReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService)
        {
            if (pageNumber == 1)
            {
                AddText(
                    page,
                    clinicName,
                    MarginSize,
                    32,
                    ContentWidth,
                    20,
                    11,
                    Brushes.Black,
                    FontWeights.Bold,
                    TextAlignment.Center);

                AddText(
                    page,
                    "PATIENT MASTER LIST",
                    MarginSize,
                    55,
                    ContentWidth,
                    30,
                    20,
                    Brushes.Black,
                    FontWeights.Bold,
                    TextAlignment.Center);

                AddText(
                    page,
                    "Registered Patient Records",
                    MarginSize,
                    86,
                    ContentWidth,
                    20,
                    10,
                    Brushes.Gray,
                    FontWeights.Normal,
                    TextAlignment.Center);

                string generatedAt =
                    regionalSettingsService.FormatDateTime(
                        report.GeneratedAtUtc);

                // Generated — left side
                AddText(
                    page,
                    $"Generated: {generatedAt}",
                    MarginSize,
                    120,
                    450,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                AddText(
                    page,
                    ReportPrintComponents.GetGeneratedByText(),
                    MarginSize,
                    145,
                    450,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                // Registration From — right side
                AddText(
                    page,
                    $"Registration From: {(report.StartDate.HasValue
                        ? regionalSettingsService.FormatDate(report.StartDate.Value)
                        : "Any")}",
                    MarginSize + 480,
                    120,
                    230,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                // Registration To — beside Registration From
                AddText(
                    page,
                    $"Registration To: {(report.EndDate.HasValue
                        ? regionalSettingsService.FormatDate(report.EndDate.Value)
                        : "Any")}",
                    MarginSize + 710,
                    120,
                    270,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                // Sex — left side
                AddText(
                    page,
                    $"Sex: {report.Sex ?? "All"}",
                    MarginSize,
                    170,
                    450,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                // Search Term — left side, next row
                AddText(
                    page,
                    $"Search Term: {report.SearchTerm ?? "None"}",
                    MarginSize,
                    195,
                    450,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Normal);

                AddText(
                    page,
                    $"TOTAL MATCHING PATIENTS: {report.TotalPatients}",
                    MarginSize,
                    220,
                    ContentWidth,
                    20,
                    11,
                    Brushes.Black,
                    FontWeights.Bold);
            }
            else
            {
                AddText(
                    page,
                    clinicName,
                    MarginSize,
                    35,
                    ContentWidth,
                    20,
                    10,
                    Brushes.Black,
                    FontWeights.Bold);

                AddText(
                    page,
                    "PATIENT MASTER LIST",
                    MarginSize,
                    57,
                    ContentWidth,
                    22,
                    14,
                    Brushes.Black,
                    FontWeights.Bold);
            }
        }

        private static void AddTableHeader(
            FixedPage page,
            double top)
        {
            var left = MarginSize;

            for (var i = 0; i < Headers.Length; i++)
            {
                AddCell(
                    page,
                    Headers[i],
                    left,
                    top,
                    ColumnWidths[i],
                    34,
                    Brushes.Black,
                    Brushes.White,
                    true);

                left += ColumnWidths[i];
            }
        }

        private static void AddCell(
            FixedPage page,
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
                FontSize = isHeader ? 9 : 8,
                FontWeight = isHeader
                    ? FontWeights.Bold
                    : FontWeights.Normal,
                Foreground = isHeader ? Brushes.Black : foreground,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.None,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var border = new Border
            {
                Width = width,
                Height = height,
                Background = isHeader ? Brushes.Transparent : background,
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0.5),
                Padding = new Thickness(5, 3, 5, 3),
                Child = textBlock
            };

            FixedPage.SetLeft(border, left);
            FixedPage.SetTop(border, top);

            page.Children.Add(border);
        }

        private static void AddText(
            FixedPage page,
            string text,
            double left,
            double top,
            double width,
            double height,
            double fontSize,
            Brush foreground,
            FontWeight fontWeight,
            TextAlignment alignment = TextAlignment.Left)
        {
            var textBlock = new TextBlock
            {
                Text = text,
                Width = width,
                Height = height,
                FontFamily = new FontFamily("Arial"),
                FontSize = fontSize,
                FontWeight = fontWeight,
                Foreground = foreground,
                TextAlignment = alignment,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            FixedPage.SetLeft(textBlock, left);
            FixedPage.SetTop(textBlock, top);

            page.Children.Add(textBlock);
        }

        private static void AddPageFooter(
            FixedPage page,
            int pageNumber,
            int totalPages,
            string clinicName)
        {
            var footerTop = PageHeight - 35;

            var separator = new Border
            {
                Width = ContentWidth,
                Height = 0.7,
                Background = Brushes.LightGray
            };

            FixedPage.SetLeft(separator, MarginSize);
            FixedPage.SetTop(separator, footerTop);

            page.Children.Add(separator);

            AddText(
                page,
                clinicName,
                MarginSize,
                footerTop + 5,
                ContentWidth / 2,
                18,
                8,
                Brushes.Gray,
                FontWeights.Normal);

            AddText(
                page,
                $"Page {pageNumber} of {totalPages}",
                MarginSize + ContentWidth / 2,
                footerTop + 5,
                ContentWidth / 2,
                18,
                8,
                Brushes.Gray,
                FontWeights.Normal,
                TextAlignment.Right);
        }
    }
}
