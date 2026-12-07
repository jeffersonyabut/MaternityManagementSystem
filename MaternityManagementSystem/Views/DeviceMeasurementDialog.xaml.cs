using System.IO.Ports;
using System.Windows;
using MaternityManagementSystem.Services;
using MaternityManagementSystem.ViewModels;

namespace MaternityManagementSystem.Views;

public partial class DeviceMeasurementDialog : Window
{
    private readonly DeviceMeasurementViewModel _viewModel;
    private bool _disposed;

    public DeviceMeasurementDialog(IEsp32SerialService service,
        bool hasHeartRate, bool hasSpo2,
        string? patientContext = null, string? visitContext = null)
    {
        InitializeComponent();
        _viewModel = new DeviceMeasurementViewModel(service,
            Esp32SerialService.GetAvailablePorts,
            action => Dispatcher.Invoke(action));
        _viewModel.HasExistingHeartRate = hasHeartRate;
        _viewModel.HasExistingSpo2 = hasSpo2;
        _viewModel.PatientContext = string.IsNullOrWhiteSpace(patientContext)
            ? "Patient context unavailable"
            : patientContext;
        _viewModel.VisitContext = string.IsNullOrWhiteSpace(visitContext)
            ? "Prenatal visit context unavailable"
            : visitContext;
        DataContext = _viewModel;
        Loaded += (_, _) => _viewModel.BeginMeasurement();
        Closed += OnClosed;
    }

    public int? ApprovedHeartRate => _viewModel.TransferHeartRate;
    public decimal? ApprovedSpo2 => _viewModel.TransferSpo2;
    public decimal? ApprovedTemperatureCelsius => _viewModel.TransferTemperatureCelsius;
    public int? ApprovedSystolicBloodPressure => _viewModel.TransferSystolicBloodPressure;
    public int? ApprovedDiastolicBloodPressure => _viewModel.TransferDiastolicBloodPressure;
    public bool ApprovedBloodPressureIsSimulated =>
        ApprovedSystolicBloodPressure.HasValue && ApprovedDiastolicBloodPressure.HasValue;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Confirm();
        if (_viewModel.State == DeviceMeasurementState.Confirmed) DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Cancel();
        DialogResult = false;
    }

    private void Retry_Click(object sender, RoutedEventArgs e) => _viewModel.Retry();

    private async void OnClosed(object? sender, EventArgs e)
    {
        if (_disposed) return;
        _disposed = true;
        if (_viewModel.State != DeviceMeasurementState.Confirmed)
            _viewModel.Cancel();
        await _viewModel.ReturnDisplayToIdleAsync();
        await _viewModel.DisposeAsync();
    }
}
