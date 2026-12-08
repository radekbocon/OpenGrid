using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Converts per-wheel suspension motion into a continuous road texture. Games
/// that expose suspension velocity use it directly; otherwise velocity is
/// estimated from successive suspension travel samples.
/// </summary>
public sealed class RoadVibrationEffect : BassShakerEffect
{
    private const double ReferenceSuspensionVelocity = 1.5;

    public RoadVibrationEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveTarget(TelemetryRecord telemetry)
    {
        var velocity = telemetry.SuspensionVelocity;
        var intensity = GetMaximumSelectedVelocity(velocity);
        
        return Normalize(intensity, ReferenceSuspensionVelocity);
    }

    private double GetMaximumSelectedVelocity(TireStats? suspensionVelocity)
    {
        if (suspensionVelocity is not { } velocity)
        {
            return 0.0;
        }
        
        var maximum = 0.0;
        if (Mapping.Wheels.Includes(WheelSelection.FrontLeft))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.FrontLeft));
        if (Mapping.Wheels.Includes(WheelSelection.FrontRight))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.FrontRight));
        if (Mapping.Wheels.Includes(WheelSelection.RearLeft))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.RearLeft));
        if (Mapping.Wheels.Includes(WheelSelection.RearRight))
            maximum = Math.Max(maximum, GetFiniteMagnitude(velocity.RearRight));
        return maximum;
    }

    private static double GetFiniteMagnitude(float value) =>
        float.IsFinite(value) ? Math.Abs(value) : 0;
}
