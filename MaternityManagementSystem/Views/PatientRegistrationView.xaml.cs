using System.Windows.Controls;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;
using System.Windows;

namespace MaternityManagementSystem.Views;

public partial class PatientRegistrationView : UserControl
{
    private readonly SystemSettingService _systemSettingService;

    public event System.EventHandler? BackToPatientListRequested;

    public PatientRegistrationView()
    {
        InitializeComponent();

        var app = (App)Application.Current;

        var patientRepository = new PatientRepository();

        var authorizationService = new AuthorizationService(
            app.SessionService);

        _systemSettingService = new SystemSettingService(
            new SystemSettingRepository(),
            authorizationService,
            app.SessionService);

        var patientService = new PatientService(
            patientRepository,
            authorizationService,
            app.SessionService);

        DataContext = new PatientRegistrationViewModel(patientService);
        Loaded += PatientRegistrationView_Loaded;
    }

    private async void PatientRegistrationView_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            SystemSetting? clinicNameSetting =
                await _systemSettingService.GetByKeyAsync(
                    SystemSettingKeys.Clinic.Name);

            if (!string.IsNullOrWhiteSpace(clinicNameSetting?.Value))
            {
                SmsConsentWordingText.Text =
                    $"The patient agrees to receive SMS notifications from {clinicNameSetting.Value.Trim()} regarding upcoming appointments.";
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.WriteLine(
                $"Unable to load clinic name for SMS consent wording; exceptionType={exception.GetType().FullName}");
        }
    }

    private void BackToPatientListButton_Click(object sender, RoutedEventArgs e)
    {
        BackToPatientListRequested?.Invoke(this, System.EventArgs.Empty);
    }
}
