
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class PatientListView : UserControl
{
    private readonly PatientListViewModel _viewModel;

    private bool _hasLoaded;
    private bool _isLoading;
    private bool _hasObservedInitialVisibilityChange;

    public event EventHandler? RegisterPatientRequested;
    public event EventHandler? ArchivedPatientsRequested;

    public PatientListView()
    {
        InitializeComponent();

        var app = (App)Application.Current;

        var authorizationService =
            new AuthorizationService(app.SessionService);

        var patientService = new PatientService(
            new PatientRepository(),
            authorizationService,
            app.SessionService);

        _viewModel = new PatientListViewModel(patientService);

        DataContext = _viewModel;

        _viewModel.OpenProfileRequested += OnOpenProfileRequested;

        Loaded += PatientListView_Loaded;
        IsVisibleChanged += PatientListView_IsVisibleChanged;
    }

    private void RegisterPatientButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        RegisterPatientRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ArchivedPatientsButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        ArchivedPatientsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void HomeButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowDashboard();
        }
    }

    private void OpenPatientProfileRowButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is FrameworkElement
            {
                DataContext: MaternityManagementSystem.Models.Patient patient
            })
        {
            _viewModel.OpenPatientProfile(patient);
        }
    }

    private async void PatientListView_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        if (_hasLoaded)
        {
            return;
        }

        _hasLoaded = true;

        await LoadPatientsAsync();
    }

    private async void PatientListView_IsVisibleChanged(
        object sender,
        DependencyPropertyChangedEventArgs e)
    {
        if (!_hasObservedInitialVisibilityChange)
        {
            _hasObservedInitialVisibilityChange = true;
            return;
        }

        if (!IsVisible || !_hasLoaded)
        {
            return;
        }

        await LoadPatientsAsync();
    }

    private async Task LoadPatientsAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;

        try
        {
            await _viewModel.LoadPatientsCommand.ExecuteAsync(null);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void OnOpenProfileRequested(int patientId)
    {
        var parentWindow = Window.GetWindow(this);

        if (parentWindow is DashboardWindow dashboardWindow)
        {
            dashboardWindow.ShowPatientProfile(patientId);
        }
    }
}
