
using System;
using System.Windows;
using System.Windows.Controls;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Repositories;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class VitalSignRegistrationView : UserControl
{
    private readonly VitalSignRegistrationViewModel _viewModel;
    private readonly Pregnancy? _pregnancy;
    private readonly DateOnly _visitDate;

    public event Action? VitalSignSaved;
    public event Action? CancelRequested;

    public VitalSignRegistrationView(PrenatalVisit prenatalVisit, Pregnancy? pregnancy = null)
    {
        ArgumentNullException.ThrowIfNull(prenatalVisit);

        InitializeComponent();

        var app = (App)Application.Current;
        var authorizationService = new AuthorizationService(app.SessionService);

        var vitalSignService = new VitalSignService(
            new VitalSignRepository(),
            new PrenatalVisitRepository(),
            authorizationService,
            app.SessionService);

        _viewModel = new VitalSignRegistrationViewModel(
            vitalSignService,
            prenatalVisit);
        _pregnancy = pregnancy;
        _visitDate = prenatalVisit.VisitDate;

        DataContext = _viewModel;

        _viewModel.VitalSignSaved += () =>
        {
            VitalSignSaved?.Invoke();
        };
    }

    private async void SaveButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        await _viewModel.SaveAsync();
    }

    private async void MeasureUsingDevice_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        var dialog = new DeviceMeasurementDialog(
            app.Esp32SerialService,
            _viewModel.HasHeartRate,
            _viewModel.HasOxygenSaturation,
            GetPatientContext(),
            $"Prenatal visit · {_visitDate:d}")
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true)
        {
            _viewModel.TransferDeviceReadings(
                dialog.ApprovedHeartRate,
                dialog.ApprovedSpo2,
                replaceHeartRate: true,
                replaceOxygenSaturation: true,
                temperatureCelsius: dialog.ApprovedTemperatureCelsius,
                systolicBloodPressure: dialog.ApprovedSystolicBloodPressure,
                diastolicBloodPressure: dialog.ApprovedDiastolicBloodPressure,
                bloodPressureIsSimulated: dialog.ApprovedBloodPressureIsSimulated);
        }
    }

    private string GetPatientContext()
    {
        if (_pregnancy is null)
            return "Patient context unavailable";

        var patient = _pregnancy.Patient;
        if (patient is null)
            return $"Patient ID: {_pregnancy.PatientId}";

        string fullName = string.Join(" ",
            new[] { patient.FirstName, patient.MiddleName, patient.LastName }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
        return string.IsNullOrWhiteSpace(fullName)
            ? $"Patient ID: {_pregnancy.PatientId}"
            : fullName;
    }

    private void CancelButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        CancelRequested?.Invoke();
    }
}
