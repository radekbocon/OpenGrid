using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Sound.Effects;

namespace OpenGrid.Services.Sound;

public static class BassShakerEffectFactory
{
    public static BassShakerEffect[] CreateEffects(
        IReadOnlyList<BassShakerEffectSettings> inputs,
        double sampleRate)
    {
        return inputs
            .SelectMany(input => input.Mappings
                .Select(mapping => CreateEffect(input, mapping, sampleRate)))
            .ToArray();
    }

    public static BassShakerEffect CreateEffect(
        BassShakerEffectSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
    {
        return settings.Input switch
        {
            BassShakerEffectType.Abs => new AbsEffect(settings, mapping, sampleRate),
            BassShakerEffectType.Tc => new TractionControlEffect(settings, mapping, sampleRate),
            BassShakerEffectType.WheelSpin => new WheelSpinEffect(settings, mapping, sampleRate),
            BassShakerEffectType.WheelLock => new WheelLockEffect(settings, mapping, sampleRate),
            BassShakerEffectType.GearShift => new GearShiftEffect(settings, mapping, sampleRate),
            BassShakerEffectType.RoadVibration => new RoadVibrationEffect(settings, mapping, sampleRate),
            BassShakerEffectType.EngineVibration => new EngineVibrationEffect(settings, mapping, sampleRate),
            _ => new SilentEffect(settings, mapping, sampleRate),
        };
    }

    private sealed class SilentEffect : BassShakerEffect
    {
        public SilentEffect(
            BassShakerEffectSettings settings,
            BassShakerMapping mapping,
            double sampleRate)
            : base(settings, mapping, sampleRate)
        {
        }

        protected override double ResolveGain(TelemetryRecord telemetry) => 0;
    }
}
