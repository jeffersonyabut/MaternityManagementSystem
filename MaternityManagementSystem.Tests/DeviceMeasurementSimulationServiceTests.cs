using MaternityManagementSystem.Services;

namespace MaternityManagementSystem.Tests;

public sealed class DeviceMeasurementSimulationServiceTests
{
    [Fact]
    public void Generate_ProducesCoherentBloodPressurePair()
    {
        var service = new DeviceMeasurementSimulationService(new ConstantRandom());

        SimulatedMeasurements result = service.Generate();

        Assert.InRange(result.SystolicBloodPressure,
            DeviceMeasurementSimulationService.MinimumSystolic,
            DeviceMeasurementSimulationService.MaximumSystolic);
        Assert.InRange(result.DiastolicBloodPressure,
            DeviceMeasurementSimulationService.MinimumDiastolic,
            DeviceMeasurementSimulationService.MaximumDiastolic);
        Assert.True(result.SystolicBloodPressure > result.DiastolicBloodPressure);
    }

    [Fact]
    public void Generate_ProducesPositiveDemonstrationTemperature()
    {
        var service = new DeviceMeasurementSimulationService(new ConstantRandom());

        SimulatedMeasurements result = service.Generate();

        Assert.True(result.TemperatureCelsius > 0);
        Assert.InRange(result.TemperatureCelsius,
            DeviceMeasurementSimulationService.MinimumTemperatureCelsius,
            DeviceMeasurementSimulationService.MaximumTemperatureCelsius);
    }

    [Fact]
    public void Generate_UsesInjectedRandomSourceForDeterministicResults()
    {
        var service = new DeviceMeasurementSimulationService(new ConstantRandom());

        SimulatedMeasurements result = service.Generate();

        Assert.Equal(DeviceMeasurementSimulationService.MinimumSystolic,
            result.SystolicBloodPressure);
        Assert.Equal(DeviceMeasurementSimulationService.MinimumDiastolic,
            result.DiastolicBloodPressure);
        Assert.Equal(DeviceMeasurementSimulationService.MinimumTemperatureCelsius,
            result.TemperatureCelsius);
    }

    [Fact]
    public void Generate_DoesNotRequireSerialCommunication()
    {
        var service = new DeviceMeasurementSimulationService(new ConstantRandom());

        SimulatedMeasurements result = service.Generate();

        Assert.True(result.SystolicBloodPressure > result.DiastolicBloodPressure);
        Assert.True(result.TemperatureCelsius > 0);
    }

    [Fact]
    public void Generate_ProducesDifferentSampleOnEachAttemptEvenForRepeatedRandomDraws()
    {
        var service = new DeviceMeasurementSimulationService(new ConstantRandom());

        SimulatedMeasurements first = service.Generate();
        SimulatedMeasurements second = service.Generate();

        Assert.NotEqual(first, second);
        Assert.NotEqual(first.TemperatureCelsius, second.TemperatureCelsius);
    }

    private sealed class ConstantRandom : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }
}
