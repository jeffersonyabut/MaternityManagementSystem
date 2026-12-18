using System;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels.Reports;

namespace MaternityManagementSystem.Views.Reports;

public partial class PrenatalVisitReportView : UserControl
{
    public event Action? BackRequested;

    public PrenatalVisitReportView()
    {
        InitializeComponent();
    }

    private void BackButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        BackRequested?.Invoke();
    }

    private void PrintPreviewButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            if (DataContext is not PrenatalVisitReportViewModel viewModel ||
                viewModel.Report is null)
            {
                MessageBox.Show(
                    "Please wait until the prenatal visit report has been generated.",
                    "Report Not Ready",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            var app = (App)Application.Current;
            var document = CreatePrintDocument(
                viewModel.Report,
                app.RegionalSettings);

            var previewWindow = new ReportPreviewWindow(
                document,
                "Goldi | Prenatal Visit Report - Print Preview",
                "Goldi | Prenatal Visit Report",
                PageOrientation.Portrait,
                Window.GetWindow(this))
            {
                Width = 1000,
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
        PrenatalVisitReport report,
        RegionalSettingsService regionalSettingsService)
    {
        return PrenatalVisitReportDocumentComposer.Compose(
            report,
            regionalSettingsService);
    }
}
