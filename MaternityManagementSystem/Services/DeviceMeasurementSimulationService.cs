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
    private readonly Random _random;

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

        return new SimulatedMeasurements(systolic, diastolic);
    }
}

public sealed record SimulatedMeasurements(
    int SystolicBloodPressure,
    int DiastolicBloodPressure);
