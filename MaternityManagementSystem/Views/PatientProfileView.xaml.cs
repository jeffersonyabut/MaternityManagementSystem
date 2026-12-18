
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Dialogs;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class PatientProfileView : UserControl
{
    private readonly PatientProfileViewModel _viewModel;
    private readonly RecordVersionService _recordVersionService;
    private readonly PatientService _patientService;
    private LaboratoryResultsViewModel? _laboratoryResultsViewModel;

    public PatientProfileView(int patientId)
    {
        InitializeComponent();

        var app = (App)Application.Current;

        var authorizationService =
            new AuthorizationService(app.SessionService);

        var patientRepository = new PatientRepository();
        var pregnancyRepository = new PregnancyRepository();

        _patientService = new PatientService(
            patientRepository,
            authorizationService,
            app.SessionService,
            app.RegionalSettings);

        var pregnancyService = new PregnancyService(
            pregnancyRepository,
            patientRepository,
            authorizationService,
            app.SessionService);

        var recordVersionRepository = new RecordVersionRepository();

        _recordVersionService = new RecordVersionService(
            recordVersionRepository,
            authorizationService);

        _viewModel = new PatientProfileViewModel(
            _patientService,
            pregnancyService,
            _recordVersionService,
            app.RegionalSettings,
            patientId);

        DataContext = _viewModel;

        Loaded += PatientProfileView_Loaded;
    }

    private async void PatientProfileView_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        await _viewModel.LoadPatientAsync();

        bool isAdmin = ((App)Application.Current).SessionService.CurrentUser?.IsAdministrator == true;
        ArchivePatientActionButton.Visibility = isAdmin && _viewModel.Patient?.IsArchived != true
            ? Visibility.Visible : Visibility.Collapsed;
        RestorePatientActionButton.Visibility = isAdmin && _viewModel.Patient?.IsArchived == true
            ? Visibility.Visible : Visibility.Collapsed;
        EditPatientActionButton.IsEnabled = _viewModel.Patient?.IsArchived != true;
        AddPregnancyActionButton.Visibility = _viewModel.Patient?.IsArchived == true
            ? Visibility.Collapsed : Visibility.Visible;
        AddLaboratoryResultActionButton.Visibility = _viewModel.Patient?.IsArchived == true
            ? Visibility.Collapsed : Visibility.Visible;
        ArchivedPatientNotice.Visibility = _viewModel.Patient?.IsArchived == true
            ? Visibility.Visible : Visibility.Collapsed;
        if (_viewModel.Patient?.IsArchived == true)
        {
            string archivedDate = _viewModel.Patient.ArchivedAtUtc is DateTime archivedAt
                ? ((App)Application.Current).RegionalSettings.FormatDateTime(archivedAt)
                : "Unknown";
            ArchivedPatientDetails.Text = $"Archived {archivedDate}. Reason: {_viewModel.Patient.ArchiveReason}";
        }

        if (_viewModel.Patient is null || _viewModel.Patient.IsArchived)
        {
            return;
        }

        var app = (App)Application.Current;

        var authorizationService =
            new AuthorizationService(app.SessionService);

        var laboratoryResultService = new LaboratoryResultService(
            new LaboratoryResultRepository(),
            new PatientRepository(),
            new PrenatalVisitRepository(),
            new PregnancyRepository(),
            authorizationService,
            app.SessionService);

        _laboratoryResultsViewModel = new LaboratoryResultsViewModel(
            laboratoryResultService,
            _viewModel.Patient);

        LaboratoryResultsSection.DataContext =
            _laboratoryResultsViewModel;

        await _laboratoryResultsViewModel.LoadLaboratoryResultsAsync();
    }

    private void BackToPatientsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowPatients();
        }
    }

    private void EditPatientButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient is null || _viewModel.Patient.IsArchived)
        {
            return;
        }

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowPatientEdit(_viewModel.Patient);
        }
    }

    private async void ArchivePatientButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Patient is null || _viewModel.Patient.IsArchived) return;
        try
        {
            var assessment = await _patientService.GetArchiveAssessmentAsync(_viewModel.Patient.Id);
            string blockers = assessment.HasCurrentPregnancy
                ? "Current pregnancy: Current. It must be completed or resolved first.\n"
                : string.Empty;
            if (assessment.FutureAppointments.Count > 0)
                blockers += "Future scheduled or confirmed appointments:\n" + string.Join("\n",
                    assessment.FutureAppointments.Select(item => $"- {item.AppointmentDate:d} {item.StartTime:g} ({item.Status})"));
            if (blockers.Length > 0)
            {
                var blockedDialog = new CustomDialog { Owner = Window.GetWindow(this) };
                blockedDialog.Configure("Archive Patient",
                    $"{_viewModel.Patient.FirstName} {_viewModel.Patient.LastName} ({_viewModel.Patient.PatientNumber})\n\n{blockers}\nResolve these care items before archiving. No records will be deleted.",
                    "Close", showCancel: false);
                blockedDialog.ShowDialog();
                return;
            }
            var dialog = new CustomDialog { Owner = Window.GetWindow(this) };
            dialog.Configure("Archive Patient",
                $"Archive {_viewModel.Patient.FirstName} {_viewModel.Patient.LastName} ({_viewModel.Patient.PatientNumber})?\n\nThis hides the patient from Active Patients but does not delete medical records.\n\nProvide an archive reason (required, up to 1,000 characters).",
                "Confirm Archive", "Cancel", true, true, "Enter archive reason...", requireInput: true);
            dialog.SetInputMaxLength(1000);
            dialog.SetSemanticAppearance("!", "StatusErrorAccent", destructive: true);
            if (dialog.ShowDialog() != true) return;
            await _patientService.ArchivePatientAsync(_viewModel.Patient.Id, dialog.InputValue);
            MessageBox.Show("Patient archived. Their medical history has been retained.", "Patient archived", MessageBoxButton.OK, MessageBoxImage.Information);
            if (Window.GetWindow(this) is DashboardWindow dashboardWindow) dashboardWindow.ShowPatients();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Unable to archive patient", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void RestorePatientButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Patient is null || !_viewModel.Patient.IsArchived) return;
        var dialog = new CustomDialog { Owner = Window.GetWindow(this) };
        dialog.Configure("Restore Patient", $"Restore {_viewModel.Patient.FirstName} {_viewModel.Patient.LastName} ({_viewModel.Patient.PatientNumber}) to Active Patients? The original record and history will be retained.", "Restore", "Cancel", true);
        if (dialog.ShowDialog() != true) return;
        try
        {
            await _patientService.RestorePatientAsync(_viewModel.Patient.Id);
            MessageBox.Show("Patient restored to Active Patients.", "Patient restored", MessageBoxButton.OK, MessageBoxImage.Information);
            if (Window.GetWindow(this) is DashboardWindow dashboardWindow) dashboardWindow.ShowPatients();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Unable to restore patient", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AddPregnancyButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient?.IsArchived == true) return;
        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow &&
            _viewModel.Patient is not null)
        {
            dashboardWindow.ShowPregnancyRegistration(
                _viewModel.Patient.Id);
        }
    }

    private void EditPregnancyButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient?.IsArchived == true ||
            sender is not Button button ||
            button.DataContext is not PregnancyCardDisplayViewModel pregnancyCard)
        {
            return;
        }

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowPregnancyEdit(
                pregnancyCard.Pregnancy);
        }
    }

    private void ViewPrenatalVisitsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.DataContext is not PregnancyCardDisplayViewModel pregnancyCard)
        {
            return;
        }

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowPrenatalVisits(
                pregnancyCard.Pregnancy);
        }
    }

    private async void PregnancyHistoryButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.DataContext is not PregnancyCardDisplayViewModel pregnancyCard)
        {
            return;
        }

        var app = (App)Application.Current;

        var historyViewModel = new PregnancyHistoryViewModel(
            _recordVersionService,
            app.RegionalSettings,
            pregnancyCard.Pregnancy.Id);

        await historyViewModel.LoadHistoryAsync();

        var dialog = new RecordHistoryDialog();

        dialog.Configure(
            title: "Pregnancy Record History",
            subtitle: "Review previous changes made to this pregnancy record.",
            history: historyViewModel.History);

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is not null)
        {
            dialog.Owner = parentWindow;
        }

        dialog.ShowDialog();
    }

    private void AddLaboratoryResultButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient is null || _viewModel.Patient.IsArchived)
        {
            return;
        }

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowLaboratoryResultRegistration(
                _viewModel.Patient);
        }
    }

    private void EditLaboratoryResultButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient?.IsArchived == true ||
            sender is not Button button ||
            button.DataContext is not LaboratoryResult laboratoryResult)
        {
            return;
        }

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowLaboratoryResultEdit(
                laboratoryResult.Id,
                laboratoryResult.PatientId);
        }
    }

    private async void LaboratoryResultHistoryButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button ||
            button.DataContext is not LaboratoryResult laboratoryResult)
        {
            return;
        }

        var app = (App)Application.Current;

        var historyViewModel = new LaboratoryResultHistoryViewModel(
            _recordVersionService,
            app.RegionalSettings,
            laboratoryResult.Id);

        await historyViewModel.LoadHistoryAsync();

        var dialog = new RecordHistoryDialog();

        dialog.Configure(
            title: "Laboratory Result History",
            subtitle: $"Review previous changes made to {laboratoryResult.TestName}.",
            history: historyViewModel.History);

        var parentWindow = Window.GetWindow(this);

        if (parentWindow is not null)
        {
            dialog.Owner = parentWindow;
        }

        dialog.ShowDialog();
    }

    private async void LaboratoryResultArchiveButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel.Patient?.IsArchived == true ||
            sender is not Button button ||
            button.DataContext is not LaboratoryResult laboratoryResult)
        {
            return;
        }

        if (_laboratoryResultsViewModel is null)
        {
            return;
        }

        var dialog = new CustomDialog
        {
            Owner = Window.GetWindow(this)
        };

        dialog.Configure(
            title: "Archive Laboratory Result",
            message: "Please provide a reason for archiving this laboratory result. The record will be retained and removed from the active results list.",
            confirmText: "Archive",
            cancelText: "Cancel",
            showCancel: true,
            showInput: true,
            inputPlaceholder: "Enter archive reason...",
            requireInput: true
        );

        dialog.SetSemanticAppearance("!", "StatusErrorAccent", destructive: true);

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        string reason = dialog.InputValue.Trim();

        await _laboratoryResultsViewModel.ArchiveLaboratoryResultAsync(
            laboratoryResult,
            reason);
    }
}
