using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

public sealed class WheelSpinEffect : BassShakerEffect
{
    public WheelSpinEffect(
        BassShakerEffectSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveGain(TelemetryRecord telemetry) =>
        Normalize(WheelSlipHelper.GetWheelSpin(Mapping.Wheels, telemetry), 1);
}
