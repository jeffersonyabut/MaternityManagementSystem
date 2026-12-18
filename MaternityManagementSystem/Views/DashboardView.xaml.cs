
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Dialogs;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Themes;
using MaternityManagementSystem.ViewModels;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Views
{
    public partial class DashboardView : UserControl
    {
        private readonly DashboardViewModel _viewModel;
        private readonly AppointmentService _appointmentService;
        private bool _isThemeSubscribed;

        public DashboardView()
            : this(new ClinicDbContextFactory())
        {
        }

        internal DashboardView(
            IDbContextFactory<ClinicDbContext> contextFactory)
        {
            ArgumentNullException.ThrowIfNull(contextFactory);
            InitializeComponent();

            var app = (App)Application.Current;

            var authorizationService = new AuthorizationService(
                app.SessionService);

            var clock = new SystemClock();

            var analyticsService = new DashboardAnalyticsService(
                authorizationService,
                app.RegionalSettings,
                contextFactory,
                clock);

            _viewModel = new DashboardViewModel(analyticsService);
            DataContext = _viewModel;

            Loaded += DashboardView_Loaded;
            Unloaded += DashboardView_Unloaded;

            var systemSettingRepository = new SystemSettingRepository(contextFactory);

            var systemSettingService = new SystemSettingService(
                systemSettingRepository,
                authorizationService,
                app.SessionService);

            _appointmentService = new AppointmentService(
                new AppointmentRepository(contextFactory),
                new PatientRepository(contextFactory),
                new PregnancyRepository(contextFactory),
                authorizationService,
                app.SessionService,
                app.RegionalSettings,
                systemSettingService);

        }

        private async void DashboardView_Loaded(
            object sender,
            RoutedEventArgs e)
        {
            ConnectThemeService();

            try
            {
                await _viewModel.LoadDashboardAsync();
            }
            catch (UnauthorizedAccessException)
            {
                // Session expiration is handled by DashboardWindow.
            }
            catch (Exception)
            {
                MessageBox.Show(
                    "Unable to load dashboard information. Please try again.",
                    "Dashboard Unavailable",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void ThemeService_ThemeChanged(object? sender, EventArgs e)
        {
            ApplyCurrentAppearance();
        }

        private void DashboardView_Unloaded(object sender, RoutedEventArgs e)
        {
            DisconnectThemeService();
        }

        internal void ConnectThemeService()
        {
            var app = (App)Application.Current;
            if (!_isThemeSubscribed)
            {
                app.ThemeService.ThemeChanged += ThemeService_ThemeChanged;
                _isThemeSubscribed = true;
            }
            ApplyCurrentAppearance();
        }

        internal void DisconnectThemeService()
        {
            if (!_isThemeSubscribed) return;
            ((App)Application.Current).ThemeService.ThemeChanged -= ThemeService_ThemeChanged;
            _isThemeSubscribed = false;
        }

        private void ApplyCurrentAppearance()
        {
            var app = (App)Application.Current;
            _viewModel.ApplyAppearance(app.ThemeService.EffectiveTheme);
            RegistrationChart.CoreChart?.Update();
            PrenatalChart.CoreChart?.Update();
            AppointmentDistributionChart.CoreChart?.Update();
        }

        private void NavigateToPatients(
            object sender,
            MouseButtonEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                dashboard.ShowPatients();
            }
        }

        private void NavigateToAppointments(
            object sender,
            MouseButtonEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                dashboard.ShowAppointments();
            }
        }

        private void NavigateToPrenatalCare(
            object sender,
            MouseButtonEventArgs e)
        {
            if (Window.GetWindow(this) is DashboardWindow dashboard)
            {
                dashboard.ShowPatients();
            }
        }

        private async void UpcomingAppointments_MouseDoubleClick(
            object sender,
            MouseButtonEventArgs e)
        {
            if (sender is not DataGrid dataGrid ||
                dataGrid.SelectedItem is not UpcomingAppointment selectedAppointment)
            {
                return;
            }

            try
            {
                var appointment = await _appointmentService.GetByIdAsync(
                    selectedAppointment.AppointmentId);

                if (appointment is null || appointment.IsArchived)
                {
                    MessageBox.Show(
                        "This appointment could not be found or is no longer available.",
                        "Appointment Unavailable",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    await _viewModel.LoadDashboardAsync();
                    return;
                }

                var detailsDialog = new AppointmentDetailsDialog
                {
                    Owner = Window.GetWindow(this),
                    DataContext = appointment
                };

                detailsDialog.ShowDialog();
            }
            catch (UnauthorizedAccessException)
            {
                // Session expiration is handled by DashboardWindow.
            }
            catch (Exception)
            {
                MessageBox.Show(
                    "Unable to load the appointment details. Please try again.",
                    "Unable to Open Appointment",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

    }
}
