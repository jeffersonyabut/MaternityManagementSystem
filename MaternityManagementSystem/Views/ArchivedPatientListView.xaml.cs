using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Dialogs;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Views;

public partial class ArchivedPatientListView : UserControl
{
    private const int PageSize = 25;
    private readonly PatientService _patientService;
    private int _page = 1;
    private int _pages = 1;

    public event EventHandler? ActivePatientsRequested;

    public ArchivedPatientListView()
    {
        InitializeComponent();
        var app = (App)Application.Current;
        _patientService = new PatientService(
            new PatientRepository(), new AuthorizationService(app.SessionService),
            app.SessionService, app.RegionalSettings);
        Loaded += async (_, _) => await LoadPageAsync();
    }

    private async Task LoadPageAsync()
    {
        StatusText.Text = "Loading archived patients...";
        try
        {
            string search = SearchBox.Text ?? string.Empty;
            int total = await _patientService.CountArchivedPatientSearchResultsAsync(search);
            _pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            _page = Math.Min(_page, _pages);
            PatientsGrid.ItemsSource = await _patientService.SearchArchivedPatientsPageAsync(search, _page, PageSize);
            StatusText.Text = total == 0 ? "No archived patients found." : $"Showing page {_page} of {_pages} ({total} patient(s)).";
            PageText.Text = $"{_page} / {_pages}";
            PreviousPageButton.IsEnabled = _page > 1;
            NextPageButton.IsEnabled = _page < _pages;
        }
        catch (UnauthorizedAccessException)
        {
            StatusText.Text = "You are not authorized to view patient records.";
        }
        catch
        {
            StatusText.Text = "Unable to load archived patients. Please try again.";
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) { _page = 1; await LoadPageAsync(); }
    private void ActivePatientsButton_Click(object sender, RoutedEventArgs e) =>
        ActivePatientsRequested?.Invoke(this, EventArgs.Empty);
    private async void Previous_Click(object sender, RoutedEventArgs e) { if (_page > 1) { _page--; await LoadPageAsync(); } }
    private async void Next_Click(object sender, RoutedEventArgs e) { if (_page < _pages) { _page++; await LoadPageAsync(); } }

    private void View_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Patient patient && Window.GetWindow(this) is DashboardWindow window)
            window.ShowPatientProfile(patient.Id);
    }

    private void RestoreButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            button.Visibility = ((App)Application.Current).SessionService.CurrentUser?.IsAdministrator == true
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Patient patient) return;
        var dialog = new CustomDialog { Owner = Window.GetWindow(this) };
        dialog.Configure("Restore Patient", $"Restore {patient.FirstName} {patient.LastName} ({patient.PatientNumber}) to Active Patients? The original patient record and history will be retained.", "Restore", "Cancel", true);
        if (dialog.ShowDialog() != true) return;
        try
        {
            await _patientService.RestorePatientAsync(patient.Id);
            StatusText.Text = "Patient restored to Active Patients.";
            await LoadPageAsync();
        }
        catch (Exception ex) { StatusText.Text = ex is UnauthorizedAccessException ? "Administrator access is required to restore patients." : ex.Message; }
    }
}
