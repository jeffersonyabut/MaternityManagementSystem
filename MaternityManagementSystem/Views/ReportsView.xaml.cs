
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Services.Reports;
using MaternityManagementSystem.ViewModels.Reports;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Views
{
    public partial class ReportsView : UserControl
    {
        private readonly PatientMasterListViewModel _viewModel;
        private readonly PrenatalCareReportViewModel _prenatalCareViewModel;
        private readonly LaboratoryResultsReportViewModel _laboratoryResultsViewModel;
        private readonly AppointmentReportViewModel _appointmentReportViewModel;
        private readonly PregnancySummaryReportViewModel _pregnancySummaryViewModel;
        private readonly ClinicActivityReportViewModel _clinicActivityViewModel;

        public ReportsView()
        {
            InitializeComponent();

            var app = (App)Application.Current;

            var authorizationService = new AuthorizationService(
                app.SessionService);

            var patientService = new PatientService(
                new PatientRepository(),
                authorizationService,
                app.SessionService,
                app.RegionalSettings);

            // Patient Master List
            var patientReportService =
                new PatientReportService(
                    patientService,
                    app.RegionalSettings);

            _viewModel = new PatientMasterListViewModel(
                patientReportService);

            // Prenatal Care Report
            var prenatalCareReportService =
                new PrenatalCareReportService(patientService);

            _prenatalCareViewModel =
                new PrenatalCareReportViewModel(
                    prenatalCareReportService);

            // Laboratory Results Report
            var laboratoryResultService =
                new LaboratoryResultService(
                    new LaboratoryResultRepository(),
                    new PatientRepository(),
                    new PrenatalVisitRepository(),
                    new PregnancyRepository(),
                    authorizationService,
                    app.SessionService);

            var laboratoryResultsReportService =
                new LaboratoryResultsReportService(
                    laboratoryResultService);

            _laboratoryResultsViewModel =
                new LaboratoryResultsReportViewModel(
                    laboratoryResultsReportService);

            // Appointment Report
            var systemSettingService = new SystemSettingService(
                new SystemSettingRepository(),
                authorizationService,
                app.SessionService);

            var appointmentService =
                new AppointmentService(
                    new AppointmentRepository(),
                    new PatientRepository(),
                    new PregnancyRepository(),
                    authorizationService,
                    app.SessionService,
                    app.RegionalSettings,
                    systemSettingService);

            var appointmentReportService =
                new AppointmentReportService(
                    appointmentService);

            _appointmentReportViewModel =
                new AppointmentReportViewModel(
                    appointmentReportService);

            // Pregnancy Summary Report
            var pregnancyService =
                new PregnancyService(
                    new PregnancyRepository(),
                    new PatientRepository(),
                    authorizationService,
                    app.SessionService,
                    app.RegionalSettings);

            var pregnancySummaryReportService =
                new PregnancySummaryReportService(
                    pregnancyService);

            _pregnancySummaryViewModel =
                new PregnancySummaryReportViewModel(
                    pregnancySummaryReportService);

            // Clinic Activity Report
            var prenatalVisitService =
                new PrenatalVisitService(
                    new PrenatalVisitRepository(),
                    new PregnancyRepository(),
                    authorizationService,
                    app.SessionService);

            var clinicActivityReportService = new ClinicActivityReportService(
                patientService,
                pregnancyService,
                prenatalVisitService,
                laboratoryResultService,
                appointmentService,
                app.RegionalSettings);

            _clinicActivityViewModel =
                new ClinicActivityReportViewModel(
                    clinicActivityReportService,
                    app.RegionalSettings,
                    app.ThemeService.EffectiveTheme);

            DataContext = _viewModel;
        }

        private void PatientMasterListButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                var reportView =
                    new PatientMasterListReportView(_viewModel);

                dashboard.NavigateToReportView(reportView);
            }
        }

        private void IndividualPatientRecordButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                dashboard.ShowIndividualPatientRecordSelection();
            }
        }

        private void PrenatalCareReportButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                var reportView =
                    new PrenatalCareReportView(_prenatalCareViewModel);

                reportView.BackRequested += dashboard.ShowReports;

                dashboard.NavigateToReportView(reportView);
            }
        }

        private void LaboratoryResultsReportButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                var reportView =
                    new LaboratoryResultsReportView(
                        _laboratoryResultsViewModel);

                reportView.BackRequested += dashboard.ShowReports;

                dashboard.NavigateToReportView(reportView);
            }
        }

        private void AppointmentReportButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                var reportView =
                    new AppointmentReportView(
                        _appointmentReportViewModel);

                reportView.BackRequested += dashboard.ShowReports;

                dashboard.NavigateToReportView(reportView);
            }
        }

        private void PregnancySummaryReportButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            try
            {
                if (Window.GetWindow(this) is DashboardWindow dashboard)
                {
                    var reportView =
                        new PregnancySummaryReportView(
                            _pregnancySummaryViewModel);

                    reportView.BackRequested += dashboard.ShowReports;

                    dashboard.NavigateToReportView(reportView);
                }
            }
            catch (Exception ex)
            {
                MaternityManagementSystem.Services.SafeUserFacingErrors.TraceFailure("report preview", ex);
                MessageBox.Show(
                    "Unable to prepare the report preview. Please try again. If the problem continues, contact support.",
                    "Pregnancy Summary Report Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ClinicActivityReportButton_Click(
            object sender,
            RoutedEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                var reportView =
                    new ClinicActivityReportView
                    {
                        DataContext = _clinicActivityViewModel
                    };

                reportView.BackRequested += (s, args) => dashboard.ShowReports();

                dashboard.NavigateToReportView(reportView);
            }
        }
    }
}
