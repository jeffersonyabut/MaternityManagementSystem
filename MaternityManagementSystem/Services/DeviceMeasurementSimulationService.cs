namespace MaternityManagementSystem.Services;

/// <summary>
/// Generates synthetic demonstration values only. These ranges are presentation
/// data, not clinical targets or interpretation ranges.
/// </summary>
public sealed class DeviceMeasurementSimulationService
{
    public const int MinimumSystolic = 110;
    public const int MaximumSystolic = 140;
    public const int MinimumDiastolic = 70;
    public const int MaximumDiastolic = 90;
    public const decimal MinimumTemperatureCelsius = 36.00m;
    public const decimal MaximumTemperatureCelsius = 38.00m;

    private readonly Random _random;
    private SimulatedMeasurements? _previous;

    public DeviceMeasurementSimulationService(Random? random = null)
    {
        _random = random ?? Random.Shared;
    }

    /// <summary>Returns a new synthetic sample for one explicit attempt.</summary>
    public SimulatedMeasurements Generate()
    {
        int systolic = _random.Next(MinimumSystolic, MaximumSystolic + 1);
        int diastolic = _random.Next(MinimumDiastolic, MaximumDiastolic + 1);

        // Preserve a coherent pair and the basic technical systolic > diastolic rule.
        if (systolic <= diastolic)
        {
            systolic = Math.Min(MaximumSystolic, diastolic + 1);
            if (systolic <= diastolic)
                diastolic = systolic - 1;
        }

        decimal temperature = _random.Next(3600, 3801) / 100m;
        var sample = new SimulatedMeasurements(systolic, diastolic, temperature);

        // Even a repeated random draw advances the displayed temperature by one
        // hundredth so successive explicit attempts visibly produce new samples.
        if (_previous == sample)
        {
            temperature = temperature >= MaximumTemperatureCelsius
                ? MinimumTemperatureCelsius
                : temperature + 0.01m;
            sample = sample with { TemperatureCelsius = temperature };
        }

        _previous = sample;
        return sample;
    }
}

public sealed record SimulatedMeasurements(
    int SystolicBloodPressure,
    int DiastolicBloodPressure,
    decimal TemperatureCelsius);
