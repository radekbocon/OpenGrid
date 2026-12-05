using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

public sealed class WheelLockEffect : BassShakerEffect
{
    public WheelLockEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveTarget(TelemetryRecord telemetry) =>
        Normalize(WheelSlipHelper.GetWheelLock(Mapping.Wheels, telemetry), 1);
}
