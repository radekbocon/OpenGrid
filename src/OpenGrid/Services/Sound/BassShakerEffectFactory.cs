using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Sound.Effects;

namespace OpenGrid.Services.Sound;

public static class BassShakerEffectFactory
{
    public static BassShakerEffect[] CreateEffects(
        IReadOnlyList<BassShakerInputSettings> inputs,
        double sampleRate)
    {
        return inputs
            .SelectMany(input => input.Mappings
                .Select(mapping => CreateEffect(input, mapping, sampleRate)))
            .ToArray();
    }

    public static BassShakerEffect CreateEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
    {
        return settings.Input switch
        {
            TelemetryInput.Abs => new AbsEffect(settings, mapping, sampleRate),
            TelemetryInput.Tc => new TractionControlEffect(settings, mapping, sampleRate),
            TelemetryInput.WheelSpin => new WheelSpinEffect(settings, mapping, sampleRate),
            TelemetryInput.WheelLock => new WheelLockEffect(settings, mapping, sampleRate),
            TelemetryInput.GearShift => new GearShiftEffect(settings, mapping, sampleRate),
            TelemetryInput.RoadVibration => new RoadVibrationEffect(settings, mapping, sampleRate),
            TelemetryInput.EngineVibration => new EngineVibrationEffect(settings, mapping, sampleRate),
            _ => new SilentEffect(settings, mapping, sampleRate),
        };
    }

    private sealed class SilentEffect : BassShakerEffect
    {
        public SilentEffect(
            BassShakerInputSettings settings,
            BassShakerMapping mapping,
            double sampleRate)
            : base(settings, mapping, sampleRate)
        {
        }

        protected override double ResolveGain(TelemetryRecord telemetry) => 0;
    }
}
