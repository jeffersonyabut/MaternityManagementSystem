
using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.ViewModels;

public partial class VitalSignRegistrationViewModel : ObservableObject
{
    private readonly VitalSignService _vitalSignService;
    private readonly int _prenatalVisitId;
    private string? _simulatedSystolicInput;
    private string? _simulatedDiastolicInput;
    private bool _systolicBloodPressureIsSimulated;
    private bool _diastolicBloodPressureIsSimulated;
    private bool HasIncompleteBloodPressure =>
    string.IsNullOrWhiteSpace(SystolicBloodPressureInput) !=
    string.IsNullOrWhiteSpace(DiastolicBloodPressureInput);

    public VitalSignRegistrationViewModel(
        VitalSignService vitalSignService,
        PrenatalVisit prenatalVisit)
    {
        ArgumentNullException.ThrowIfNull(vitalSignService);
        ArgumentNullException.ThrowIfNull(prenatalVisit);

        if (prenatalVisit.Id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(prenatalVisit));
        }

        _vitalSignService = vitalSignService;
        _prenatalVisitId = prenatalVisit.Id;

        RecordedAtUtc = DateTime.UtcNow;
    }

    // Text input properties
    [ObservableProperty]
    private string systolicBloodPressureInput = string.Empty;

    [ObservableProperty]
    private string diastolicBloodPressureInput = string.Empty;

    [ObservableProperty]
    private string heartRateInput = string.Empty;

    [ObservableProperty]
    private string respiratoryRateInput = string.Empty;

    [ObservableProperty]
    private string temperatureCelsiusInput = string.Empty;

    [ObservableProperty]
    private string oxygenSaturationInput = string.Empty;

    [ObservableProperty]
    private string weightKgInput = string.Empty;

    [ObservableProperty]
    private string fetalHeartRateInput = string.Empty;

    [ObservableProperty]
    private DateTime recordedAtUtc;

    [ObservableProperty]
    private string notes = string.Empty;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isHeartRateReadOnly;

    [ObservableProperty]
    private bool isOxygenSaturationReadOnly;

    [ObservableProperty]
    private bool isTemperatureReadOnly;

    [ObservableProperty]
    private bool areBloodPressureFieldsReadOnly;

    // Determine whether any input contains invalid numeric data.
    private bool HasInvalidInput =>
        !IsValidIntegerInput(SystolicBloodPressureInput) ||
        !IsValidIntegerInput(DiastolicBloodPressureInput) ||
        !IsValidIntegerInput(HeartRateInput) ||
        !IsValidIntegerInput(RespiratoryRateInput) ||
        !IsValidDecimalInput(TemperatureCelsiusInput) ||
        !IsValidDecimalInput(OxygenSaturationInput) ||
        !IsValidDecimalInput(WeightKgInput) ||
        !IsValidIntegerInput(FetalHeartRateInput);

    public bool CanSave =>
        !IsBusy &&
        !HasInvalidInput &&
        !HasIncompleteBloodPressure &&
        (
            !string.IsNullOrWhiteSpace(SystolicBloodPressureInput) ||
            !string.IsNullOrWhiteSpace(DiastolicBloodPressureInput) ||
            !string.IsNullOrWhiteSpace(HeartRateInput) ||
            !string.IsNullOrWhiteSpace(RespiratoryRateInput) ||
            !string.IsNullOrWhiteSpace(TemperatureCelsiusInput) ||
            !string.IsNullOrWhiteSpace(OxygenSaturationInput) ||
            !string.IsNullOrWhiteSpace(WeightKgInput) ||
            !string.IsNullOrWhiteSpace(FetalHeartRateInput)
        );

    public event Action? VitalSignSaved;

    public bool HasHeartRate => !string.IsNullOrWhiteSpace(HeartRateInput);
    public bool HasOxygenSaturation => !string.IsNullOrWhiteSpace(OxygenSaturationInput);
    public bool BloodPressureIsSimulated =>
        _systolicBloodPressureIsSimulated || _diastolicBloodPressureIsSimulated;

    partial void OnSystolicBloodPressureInputChanged(string value)
    {
        if (_systolicBloodPressureIsSimulated &&
            !MatchesSimulatedInput(value, _simulatedSystolicInput))
            _systolicBloodPressureIsSimulated = false;
        OnPropertyChanged(nameof(BloodPressureIsSimulated));
        RefreshCanSave();
    }

    partial void OnDiastolicBloodPressureInputChanged(string value)
    {
        if (_diastolicBloodPressureIsSimulated &&
            !MatchesSimulatedInput(value, _simulatedDiastolicInput))
            _diastolicBloodPressureIsSimulated = false;
        OnPropertyChanged(nameof(BloodPressureIsSimulated));
        RefreshCanSave();
    }

    partial void OnHeartRateInputChanged(string value)
    {
        RefreshCanSave();
    }

    partial void OnOxygenSaturationInputChanged(string value)
    {
        RefreshCanSave();
    }

    partial void OnTemperatureCelsiusInputChanged(string value)
    {
        RefreshCanSave();
    }

    public void TransferDeviceReadings(int? heartRate, decimal? oxygenSaturation,
        bool replaceHeartRate, bool replaceOxygenSaturation,
        decimal? temperatureCelsius = null,
        int? systolicBloodPressure = null,
        int? diastolicBloodPressure = null,
        bool bloodPressureIsSimulated = false)
    {
        if (heartRate.HasValue && (replaceHeartRate || !HasHeartRate))
            IsHeartRateReadOnly = true;
        if (oxygenSaturation.HasValue && (replaceOxygenSaturation || !HasOxygenSaturation))
            IsOxygenSaturationReadOnly = true;
        if (heartRate.HasValue && (replaceHeartRate || !HasHeartRate))
            HeartRateInput = heartRate.Value.ToString(CultureInfo.CurrentCulture);
        if (oxygenSaturation.HasValue && (replaceOxygenSaturation || !HasOxygenSaturation))
            OxygenSaturationInput = oxygenSaturation.Value.ToString(CultureInfo.CurrentCulture);
        if (temperatureCelsius.HasValue)
        {
            TemperatureCelsiusInput = temperatureCelsius.Value.ToString(CultureInfo.CurrentCulture);
            IsTemperatureReadOnly = true;
        }

        if (systolicBloodPressure.HasValue && diastolicBloodPressure.HasValue)
        {
            AreBloodPressureFieldsReadOnly = true;
            _simulatedSystolicInput = bloodPressureIsSimulated
                ? systolicBloodPressure.Value.ToString(CultureInfo.CurrentCulture)
                : null;
            _simulatedDiastolicInput = bloodPressureIsSimulated
                ? diastolicBloodPressure.Value.ToString(CultureInfo.CurrentCulture)
                : null;
            _systolicBloodPressureIsSimulated = bloodPressureIsSimulated;
            _diastolicBloodPressureIsSimulated = bloodPressureIsSimulated;
            SystolicBloodPressureInput = systolicBloodPressure.Value.ToString(CultureInfo.CurrentCulture);
            DiastolicBloodPressureInput = diastolicBloodPressure.Value.ToString(CultureInfo.CurrentCulture);
            OnPropertyChanged(nameof(BloodPressureIsSimulated));
        }
    }

    // Refresh CanSave whenever an input changes.
    partial void OnRespiratoryRateInputChanged(string value)
    {
        RefreshCanSave();
    }

    partial void OnWeightKgInputChanged(string value)
    {
        RefreshCanSave();
    }

    partial void OnFetalHeartRateInputChanged(string value)
    {
        RefreshCanSave();
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSave));
    }

    private void RefreshCanSave()
    {
        OnPropertyChanged(nameof(CanSave));
    }

    private static bool IsValidIntegerInput(string input)
    {
        return string.IsNullOrWhiteSpace(input) ||
               int.TryParse(
                   input,
                   NumberStyles.Integer,
                   CultureInfo.CurrentCulture,
                   out _);
    }

    private static bool IsValidDecimalInput(string input)
    {
        return string.IsNullOrWhiteSpace(input) ||
               decimal.TryParse(
                   input,
                   NumberStyles.Number,
                   CultureInfo.CurrentCulture,
                   out _);
    }

    private static int? ParseIntegerInput(string input)
    {
        return int.TryParse(
            input,
            NumberStyles.Integer,
            CultureInfo.CurrentCulture,
            out int value)
                ? value
                : null;
    }

    private static decimal? ParseDecimalInput(string input)
    {
        return decimal.TryParse(
            input,
            NumberStyles.Number,
            CultureInfo.CurrentCulture,
            out decimal value)
                ? value
                : null;
    }

    private static bool MatchesSimulatedInput(string value, string? simulatedValue) =>
        simulatedValue is not null &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out int parsedValue) &&
        int.TryParse(simulatedValue, NumberStyles.Integer, CultureInfo.CurrentCulture, out int expectedValue) &&
        parsedValue == expectedValue;

    public async Task SaveAsync()
    {
        if (IsBusy || !CanSave)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var vitalSign = new VitalSign
            {
                PrenatalVisitId = _prenatalVisitId,

                SystolicBloodPressure =
                    ParseIntegerInput(SystolicBloodPressureInput),

                DiastolicBloodPressure =
                    ParseIntegerInput(DiastolicBloodPressureInput),

                HeartRate =
                    ParseIntegerInput(HeartRateInput),

                RespiratoryRate =
                    ParseIntegerInput(RespiratoryRateInput),

                TemperatureCelsius =
                    ParseDecimalInput(TemperatureCelsiusInput),

                OxygenSaturation =
                    ParseDecimalInput(OxygenSaturationInput),

                WeightKg =
                    ParseDecimalInput(WeightKgInput),

                FetalHeartRate =
                    ParseIntegerInput(FetalHeartRateInput),

                RecordedAtUtc = RecordedAtUtc,

                Notes = string.IsNullOrWhiteSpace(Notes)
                    ? null
                    : Notes.Trim(),
                IsSimulatedBloodPressure = BloodPressureIsSimulated
            };

            await _vitalSignService.CreateVitalSignAsync(vitalSign);

            VitalSignSaved?.Invoke();
        }
        catch (ArgumentException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception)
        {
            StatusMessage =
                "Unable to save the vital signs record. Please try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
