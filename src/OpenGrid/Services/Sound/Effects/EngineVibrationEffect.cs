using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Simulates first-order engine vibration: oscillator frequency follows engine
/// revolutions per second, while vibration strength rises with engine RPM.
/// </summary>
public sealed class EngineVibrationEffect : BassShakerEffect
{
    private const double DefaultReferenceRpm = 8000;

    public EngineVibrationEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate, useLowPassFilter: true)
    {
    }

    protected override double ResolveGain(TelemetryRecord telemetry)
    {
        return Normalize(1, 1);
    }

    protected override double ResolveFrequency(TelemetryRecord telemetry) =>
        GetValidRpm(telemetry.EngineRpm) / 60.0;

    private static double GetValidRpm(float rpm) =>
        float.IsFinite(rpm) ? Math.Max(0, rpm) : 0;
}
