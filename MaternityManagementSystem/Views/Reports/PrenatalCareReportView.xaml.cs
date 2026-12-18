using System;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels.Reports;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Views
{
    public partial class PrenatalCareReportView : UserControl
    {
        private readonly PrenatalCareReportViewModel _viewModel;

        public event Action? BackRequested;

        public PrenatalCareReportView(PrenatalCareReportViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = _viewModel;
        }

        private void BackButton_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();

        private async void PrintPreviewButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.Report is null)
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
                var clinicSetting = await systemSettingService.GetByKeyAsync(SystemSettingKeys.Clinic.Name);
                var clinicName = string.IsNullOrWhiteSpace(clinicSetting?.Value)
                    ? SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]
                    : clinicSetting.Value;

                var document = CreatePrintDocument(
                    _viewModel.Report,
                    clinicName,
                    app.RegionalSettings);
                var previewWindow = new ReportPreviewWindow(
                    document,
                    "Goldi | Prenatal Care Report - Print Preview",
                    "Goldi | Prenatal Care Report",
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
            PrenatalCareReport report,
            string clinicName,
            RegionalSettingsService regionalSettingsService) =>
            PrenatalCareReportDocumentComposer.Compose(report, clinicName, regionalSettingsService);
    }
}
