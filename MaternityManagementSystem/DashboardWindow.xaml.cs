
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Dialogs;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using MaternityManagementSystem.Navigation;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.Services.Reports;
using MaternityManagementSystem.Themes;
using MaternityManagementSystem.ViewModels;
using MaternityManagementSystem.ViewModels.Reports;
using MaternityManagementSystem.Views;
using MaternityManagementSystem.Views.Reports;

namespace MaternityManagementSystem.Views;

public partial class DashboardWindow : Window
{
    public static readonly DependencyProperty IsDarkModeProperty =
        DependencyProperty.Register(
            nameof(IsDarkMode),
            typeof(bool),
            typeof(DashboardWindow),
            new PropertyMetadata(false));

    private readonly SessionService _sessionService;
    private readonly ThemeService _themeService;
    private bool _isInitializingThemeSelector = true;

    private readonly NavigationService _navigationService =
        new NavigationService();

    private bool _isHandlingSessionExpiration;

    public bool IsDarkMode
    {
        get => (bool)GetValue(IsDarkModeProperty);
        private set => SetValue(IsDarkModeProperty, value);
    }

    public DashboardWindow(SessionService sessionService)
    {
        ArgumentNullException.ThrowIfNull(sessionService);

        InitializeComponent();

        _sessionService = sessionService;
        _themeService = ((App)Application.Current).ThemeService;
        _themeService.ThemeChanged += ThemeService_ThemeChanged;
        IsDarkMode = _themeService.EffectiveTheme == EffectiveTheme.Dark;

        ThemePreferenceComboBox.SelectedValue = _themeService.Preference;
        _isInitializingThemeSelector = false;

        _sessionService.SessionExpired += SessionService_SessionExpired;
        Closed += DashboardWindow_Closed;

        var user = _sessionService.CurrentUser;

        if (user is null)
        {
            Loaded += DashboardWindow_MissingSession;
            return;
        }

        UserInfoText.Text = $"{user.Username} · {user.Role}";

        StaffManagementButton.Visibility = user.IsAdministrator
            ? Visibility.Visible
            : Visibility.Collapsed;

        AuditLogManagementButton.Visibility = user.IsAdministrator
            ? Visibility.Visible
            : Visibility.Collapsed;

        SmsReminderMonitoringButton.Visibility = user.IsAdministrator
            ? Visibility.Visible
            : Visibility.Collapsed;

        SystemSettingsButton.Visibility = user.IsAdministrator
            ? Visibility.Visible
            : Visibility.Collapsed;

        HardwareDiagnosticsButton.Visibility = user.IsAdministrator
            ? Visibility.Visible
            : Visibility.Collapsed;

        AuditLogManagementButton.Click += AuditLogManagementButton_Click;

        StaffManagementButton.Click += StaffManagementButton_Click;

        DataContext = _navigationService;
        _navigationService.PropertyChanged += NavigationService_PropertyChanged;
        UpdateCurrentPageTitle();
        Loaded += DashboardWindow_Loaded;
    }

    private void LogoutButton_Click(
    object sender,
    RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            this,
            "Are you sure you want to sign out?",
            "Confirm Sign Out",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _sessionService.EndSession();

        ReturnToLogin(
            "You have successfully signed out. Please sign in again.",
            "Signed Out");
    }



    private void DashboardWindow_MissingSession(
        object sender,
        RoutedEventArgs e)
    {
        ReturnToLogin(
            "No active session was found. Please sign in again.",
            "Authentication Required");
    }

    private void SessionService_SessionExpired()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(
                new Action(HandleSessionExpired));

            return;
        }

        HandleSessionExpired();
    }

    private void HandleSessionExpired()
    {
        ReturnToLogin(
            "Your session has expired or your account permissions have changed. Please sign in again.",
            "Session Expired");
    }


    private void ReturnToLogin(
        string message,
        string title)
    {
        if (_isHandlingSessionExpiration)
        {
            return;
        }

        _isHandlingSessionExpiration = true;

        _sessionService.SessionExpired -= SessionService_SessionExpired;

        var loginWindow = new MainWindow(message);

        Application.Current.MainWindow = loginWindow;

        loginWindow.Show();
        loginWindow.Activate();

        Close();
    }


    private void DashboardWindow_Closed(
        object? sender,
        EventArgs e)
    {
        _sessionService.SessionExpired -= SessionService_SessionExpired;
        _themeService.ThemeChanged -= ThemeService_ThemeChanged;
    }

    private void ThemeService_ThemeChanged(
        object? sender,
        ThemeChangedEventArgs e)
    {
        IsDarkMode = e.EffectiveTheme == EffectiveTheme.Dark;
        UpdateThemePreferenceSelector(e.Preference);
    }

    private async void DashboardWindow_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        var authorizationService = new AuthorizationService(
            _sessionService);

        var systemSettingService = new SystemSettingService(
            new SystemSettingRepository(),
            authorizationService,
            _sessionService);

        try
        {
            var setting = await systemSettingService.GetByKeyAsync(
                SystemSettingKeys.Clinic.Name);

            SetClinicName(string.IsNullOrWhiteSpace(setting?.Value)
                ? SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]
                : setting.Value);
        }
        catch (UnauthorizedAccessException)
        {
            // Session expiration is handled by SessionService_SessionExpired.
            // A permission denial does not require closing the dashboard.
        }
        catch
        {
            SetClinicName(SystemSettingDefaults.Values[SystemSettingKeys.Clinic.Name]);
        }
    }

    private void SetClinicName(string clinicName)
    {
        ClinicNameText.Text = clinicName;
    }

    private void NavigationService_PropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NavigationService.CurrentPage))
        {
            UpdateCurrentPageTitle();
        }
    }

    private void UpdateCurrentPageTitle()
    {
        CurrentPageTitleText.Text = _navigationService.CurrentPage switch
        {
            "DashboardView" => "Dashboard",
            "PatientsView" => "Patients",
            "PatientProfileView" => "Patient Profile",
            "PatientEditView" => "Edit Patient",
            "PregnancyRegistrationView" => "Register Pregnancy",
            "PregnancyEditView" => "Edit Pregnancy",
            "PrenatalVisitView" => "Prenatal Visits",
            "PrenatalVisitRegistrationView" => "Register Prenatal Visit",
            "PrenatalVisitEditView" => "Edit Prenatal Visit",
            "VitalSignsView" => "Vital Signs",
            "VitalSignRegistrationView" => "Record Vital Signs",
            "VitalSignEditView" => "Edit Vital Signs",
            "LaboratoryResultRegistrationView" => "Register Laboratory Result",
            "LaboratoryResultEditView" => "Edit Laboratory Result",
            "AppointmentOverviewView" => "Appointments",
            "AppointmentRegistrationView" => "Register Appointment",
            "ReportsView" => "Reports",
            "PatientMasterListReportView" => "Patient Master List",
            "ClinicActivityReportView" => "Clinic Activity Report",
            "IndividualPatientRecordSelectionView" => "Patient Record Report",
            "IndividualPatientRecordReportView" => "Patient Record Report",
            "PrenatalVisitReportView" => "Prenatal Visit Report",
            "AppointmentReportView" => "Appointment Report",
            "PregnancySummaryReportView" => "Pregnancy Summary Report",
            "LaboratoryResultsReportView" => "Laboratory Results Report",
            "PrenatalCareReportView" => "Prenatal Care Report",
            "StaffManagementView" => "Staff Management",
            "AuditLogManagementView" => "Audit Log Management",
            "AppointmentSmsReminderMonitoringView" => "SMS Reminder Monitoring",
            "SystemSettingsView" => "System Settings",
            "HardwareDiagnosticsView" => "Hardware Diagnostics",
            _ => "Clinic Management"
        };
    }

    private void DashboardButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _navigationService.NavigateTo<DashboardView>();
    }

    private void PatientsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _navigationService.NavigateTo<PatientsView>();
    }

    public void ShowPatientProfile(int patientId)
    {
        _navigationService.NavigateToView(
            new PatientProfileView(patientId));
    }

    public void ShowPatients()
    {
        _navigationService.NavigateTo<PatientsView>();
    }

    public void ShowPatientEdit(Patient patient)
    {
        var editView = new PatientEditView(patient);

        editView.PatientUpdated += patientId =>
        {
            ShowPatientProfile(patientId);
        };

        _navigationService.NavigateToView(editView);
    }

    public void ShowPregnancyRegistration(int patientId)
    {
        var registrationView = new PregnancyRegistrationView(patientId);

        _navigationService.NavigateToView(registrationView);
    }

    public void ShowPregnancyEdit(Pregnancy pregnancy)
    {
        var editView = new PregnancyEditView(pregnancy);
        _navigationService.NavigateToView(editView);
    }

    public void ShowPrenatalVisits(Pregnancy pregnancy)
    {
        var view = new PrenatalVisitView(pregnancy);

        _navigationService.NavigateToView(view);
    }

    public void ShowPrenatalVisitRegistration(Pregnancy pregnancy)
    {
        var registrationView = new PrenatalVisitRegistrationView(pregnancy);

        registrationView.VisitSaved += () =>
        {
            ShowPrenatalVisits(pregnancy);
        };

        registrationView.CancelRequested += () =>
        {
            ShowPrenatalVisits(pregnancy);
        };

        _navigationService.NavigateToView(registrationView);
    }

    public void ShowPrenatalVisitEdit(
        int visitId,
        Pregnancy pregnancy)
    {
        ArgumentNullException.ThrowIfNull(pregnancy);

        var editView = new PrenatalVisitEditView(visitId);

        editView.VisitUpdated += () =>
        {
            ShowPrenatalVisits(pregnancy);
        };

        editView.CancelRequested += () =>
        {
            ShowPrenatalVisits(pregnancy);
        };

        _navigationService.NavigateToView(editView);
    }

    public void ShowVitalSigns(
        PrenatalVisit visit,
        Pregnancy pregnancy)
    {
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(pregnancy);

        var view = new VitalSignsView(visit, pregnancy);

        _navigationService.NavigateToView(view);
    }

    public void ShowVitalSignRegistration(
        PrenatalVisit visit,
        Pregnancy pregnancy)
    {
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(pregnancy);

        var registrationView = new VitalSignRegistrationView(visit, pregnancy);

        registrationView.VitalSignSaved += () =>
        {
            ShowVitalSigns(visit, pregnancy);
        };

        registrationView.CancelRequested += () =>
        {
            ShowVitalSigns(visit, pregnancy);
        };

        _navigationService.NavigateToView(registrationView);
    }

    public void ShowVitalSignEdit(
        VitalSign vitalSign,
        PrenatalVisit visit,
        Pregnancy pregnancy)
    {
        ArgumentNullException.ThrowIfNull(vitalSign);
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(pregnancy);

        var editView = new VitalSignEditView(vitalSign);

        editView.VitalSignUpdated += () =>
        {
            ShowVitalSigns(visit, pregnancy);
        };

        editView.CancelRequested += () =>
        {
            ShowVitalSigns(visit, pregnancy);
        };

        _navigationService.NavigateToView(editView);
    }

    public void ShowLaboratoryResultRegistration(Patient patient)
    {
        ArgumentNullException.ThrowIfNull(patient);

        var registrationView = new LaboratoryResultRegistrationView(patient);

        _navigationService.NavigateToView(registrationView);
    }

    public void ShowLaboratoryResultEdit(
        int laboratoryResultId,
        int patientId,
        Action? cancelAction = null,
        Action? saveAction = null)
    {
        if (laboratoryResultId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(laboratoryResultId));
        }

        if (patientId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patientId));
        }

        var editView = new LaboratoryResultEditView(
            laboratoryResultId,
            patientId,
            cancelAction,
            saveAction);

        _navigationService.NavigateToView(editView);
    }

    // REPORTS NAVIGATION

    private void ReportsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowReports();
    }

    public void ShowReports()
    {
        _navigationService.NavigateToView(
            new ReportsView());
    }

    public void NavigateToReportView(UserControl reportView)
    {
        ArgumentNullException.ThrowIfNull(reportView);

        _navigationService.NavigateToView(reportView);
    }

    public void ShowIndividualPatientRecordSelection()
    {
        var view = new IndividualPatientRecordSelectionView();

        view.ReportGenerated += ShowIndividualPatientRecordPreview;
        view.BackRequested += ShowReports;

        _navigationService.NavigateToView(view);
    }

    public void ShowIndividualPatientRecordPreview(
        IndividualPatientRecordReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var view = new IndividualPatientRecordReportView(report);

        view.BackRequested += ShowIndividualPatientRecordSelection;

        _navigationService.NavigateToView(view);
    }

    public void ShowPrenatalVisitReport(
        int visitId,
        Pregnancy pregnancy)
    {
        ArgumentNullException.ThrowIfNull(pregnancy);

        if (visitId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(visitId));
        }

        var app = (App)Application.Current;

        var authorizationService = new AuthorizationService(
            app.SessionService);

        var prenatalVisitService = new PrenatalVisitService(
            new PrenatalVisitRepository(),
            new PregnancyRepository(),
            authorizationService,
            app.SessionService);

        var laboratoryResultService = new LaboratoryResultService(
            new LaboratoryResultRepository(),
            new PatientRepository(),
            new PrenatalVisitRepository(),
            new PregnancyRepository(),
            authorizationService,
            app.SessionService);

        var reportService = new PrenatalVisitReportService(
            prenatalVisitService,
            laboratoryResultService);

        var viewModel = new PrenatalVisitReportViewModel(
            reportService,
            visitId);

        var view = new PrenatalVisitReportView
        {
            DataContext = viewModel
        };

        view.BackRequested += () =>
        {
            ShowPrenatalVisits(pregnancy);
        };

        view.Loaded += async (_, _) =>
        {
            await viewModel.GenerateReportCommand.ExecuteAsync(null);
        };

        _navigationService.NavigateToView(view);
    }

    // APPOINTMENT OVERVIEW

    private void AppointmentsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowAppointments();
    }

    public void ShowAppointments()
    {
        _navigationService.NavigateToView(
            new AppointmentOverviewView());
    }

    // APPOINTMENT REGISTRATION

    public void ShowAppointmentRegistration()
    {
        var registrationView = new AppointmentRegistrationView();

        registrationView.AppointmentSaved += ShowAppointments;
        registrationView.CancelRequested += ShowAppointments;

        _navigationService.NavigateToView(registrationView);
    }

    // STAFF MANAGEMENT NAVIGATION

    private void StaffManagementButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowStaffManagement();
    }

    private void AuditLogManagementButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowAuditLogManagement();
    }

    public void ShowStaffManagement()
    {
        var app = (App)Application.Current;

        var sessionService = app.SessionService;

        var authorizationService = new AuthorizationService(
            sessionService);

        var staffRepository = new StaffRepository();

        var auditLogRepository = new AuditLogRepository();

        var auditLogService = new AuditLogService(
            new AuditLogRepository(),
            _sessionService,
            authorizationService,
            app.RegionalSettings);

        var staffManagementService = new StaffManagementService(
            staffRepository,
            authorizationService,
            auditLogService,
            sessionService);

        var viewModel = new StaffManagementViewModel(
            staffManagementService,
            app.RegionalSettings,
            authorizationService);

        var view = new StaffManagementView
        {
            DataContext = viewModel
        };

        _navigationService.NavigateToView(view);

        view.Loaded += async (_, _) =>
        {
            await viewModel.LoadStaffAsync();
        };
    }

    // AUDIT LOG MANAGEMENT NAVIGATION

    public void ShowAuditLogManagement()
    {
        var app = (App)Application.Current;

        var sessionService = app.SessionService;

        var authorizationService = new AuthorizationService(
            sessionService);

        var staffRepository = new StaffRepository();

        var auditLogRepository = new AuditLogRepository();

        var auditLogService = new AuditLogService(
            new AuditLogRepository(),
            _sessionService,
            authorizationService,
            app.RegionalSettings);

        var staffManagementService = new StaffManagementService(
            staffRepository,
            authorizationService,
            auditLogService,
            sessionService);

        var viewModel = new AuditLogManagementViewModel(
            auditLogService,
            staffManagementService,
            app.RegionalSettings);

        var view = new AuditLogManagementView(viewModel);

        view.Loaded += async (_, _) =>
        {
            await viewModel.LoadCommand.ExecuteAsync(null);
        };

        _navigationService.NavigateToView(view);
    }

    // SYSTEM SETTINGS NAVIGATION

    public void ShowSystemSettings()
    {
        var app = (App)Application.Current;

        var sessionService = app.SessionService;

        var authorizationService = new AuthorizationService(
            sessionService);

        if (!authorizationService.CanManageSystemSettings)
        {
            return;
        }

        var systemSettingRepository = new SystemSettingRepository();

        var systemSettingService = new SystemSettingService(
            systemSettingRepository,
            authorizationService,
            sessionService);

        var uniSmsCredentialService = new UniSmsCredentialService(
            authorizationService);

        var viewModel = new SystemSettingsViewModel(
            systemSettingService,
            app.RegionalSettings,
            new DatabaseBackupService(authorizationService),
            uniSmsCredentialService,
            new UniSmsClient(uniSmsCredentialService),
            new DatabaseBackupValidationService(authorizationService),
            new DatabaseRestoreService(
                authorizationService,
                new DatabaseBackupValidationService(authorizationService)));

        var view = new SystemSettingsView
        {
            DataContext = viewModel
        };

        view.Loaded += async (_, _) =>
        {
            await viewModel.LoadSettingsAsync();
            await viewModel.LoadUniSmsConfigurationStatusAsync();
        };

        _navigationService.NavigateToView(view);
    }

    // SMS REMINDER MONITORING NAVIGATION

    public void ShowSmsReminderMonitoring()
    {
        if (_sessionService.CurrentUser?.IsAdministrator != true)
        {
            return;
        }

        var authorizationService = new AuthorizationService(
            _sessionService);
        var reminderRepository = new AppointmentSmsReminderRepository();
        var monitoringService = new AppointmentSmsReminderMonitoringService(
            reminderRepository,
            authorizationService);
        var viewModel = new AppointmentSmsReminderMonitoringViewModel(
            monitoringService);
        var view = new AppointmentSmsReminderMonitoringView(viewModel);

        view.Loaded += async (_, _) =>
        {
            await viewModel.LoadCommand.ExecuteAsync(null);
        };

        _navigationService.NavigateToView(view);
    }

    private void SmsReminderMonitoringButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowSmsReminderMonitoring();
    }

    private void ThemePreferenceComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_isInitializingThemeSelector ||
            ThemePreferenceComboBox.SelectedValue is not ThemePreference preference)
        {
            return;
        }

        if (!_themeService.SetPreference(preference))
        {
            new DialogService().ShowWarning(
                "Theme Preference Not Saved",
                "The theme changed for this session, but your preference could not be saved. It may need to be selected again next time you sign in.");
        }
    }

    private void UpdateThemePreferenceSelector(ThemePreference preference)
    {
        _isInitializingThemeSelector = true;
        ThemePreferenceComboBox.SelectedValue = preference;
        _isInitializingThemeSelector = false;
    }

    private void SystemSettingsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowSystemSettings();
    }

    private void HardwareDiagnosticsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ShowHardwareDiagnostics();
    }

    public void ShowHardwareDiagnostics()
    {
        if (_sessionService.CurrentUser?.IsAdministrator != true)
        {
            return;
        }

        System.Diagnostics.Trace.WriteLine(
            $"[{DateTimeOffset.UtcNow:O}] [ESP32-Navigation] diagnostics view creation started; " +
            $"thread={Environment.CurrentManagedThreadId}");
        IEsp32SerialService serialService =
            ((App)Application.Current).Esp32SerialService;
        var viewModel = new HardwareDiagnosticsViewModel(
            serialService,
            Esp32SerialService.GetAvailablePorts,
            action => Dispatcher.BeginInvoke(
                action,
                System.Windows.Threading.DispatcherPriority.DataBind));
        var view = new HardwareDiagnosticsView(viewModel);
        _navigationService.NavigateToView(view);
        System.Diagnostics.Trace.WriteLine(
            $"[{DateTimeOffset.UtcNow:O}] [ESP32-Navigation] diagnostics view navigation completed; " +
            $"thread={Environment.CurrentManagedThreadId}");
    }
}
