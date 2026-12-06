using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>Shared telemetry handling for effects driven by wheel slip ratios.</summary>
public static class WheelSlipHelper
{
    public static double GetWheelSpin(WheelSelection wheels, TelemetryRecord telemetry) =>
        GetSlip(wheels, telemetry, suppressWhenReversing: false, WheelSlipCalculator.GetWheelSpin);

    public static double GetWheelLock(WheelSelection wheels, TelemetryRecord telemetry) =>
        GetSlip(wheels, telemetry, suppressWhenReversing: true, WheelSlipCalculator.GetWheelLock);

    private static double GetSlip(
        WheelSelection wheels,
        TelemetryRecord telemetry,
        bool suppressWhenReversing,
        Func<TireStats, WheelSelection, float> getSlip)
    {
        // AC sends some garbage speeds while still in menu/garage.
        // This may trigger wheel effects while stationary.
        if (telemetry.Distance < 0.5)
        {
            return 0;
        }

        // Prevent impacts triggering the effects.
        if (telemetry.SpeedKmh < 10)
        {
            return 0;
        }

        // Reversing makes the wheel speeds oppose the vehicle speed, which
        // looks like a lock.
        if (suppressWhenReversing && IsGoingBackwards(telemetry))
        {
            return 0;
        }

        var vehicleSpeed = telemetry.SpeedKmh / 3.6f;
        var slipRatios = WheelSlipCalculator.CalculateSlipRatios(telemetry.WheelSpeeds, vehicleSpeed);
        return getSlip(slipRatios, wheels);
    }

    private static bool IsGoingBackwards(TelemetryRecord telemetry)
    {
        if (telemetry.CurrentGear == Gear.R || telemetry.SpeedKmh < 0)
        {
            return true;
        }

        var speedMps = Math.Abs(telemetry.SpeedKmh) / 3.6f;
        if (speedMps < 0.5f)
        {
            return false;
        }

        var wheels = telemetry.WheelSpeeds;
        var averageWheelSpeed = (wheels.FrontLeft + wheels.FrontRight + wheels.RearLeft + wheels.RearRight) / 4f;
        return averageWheelSpeed < -0.2f;
    }
}
