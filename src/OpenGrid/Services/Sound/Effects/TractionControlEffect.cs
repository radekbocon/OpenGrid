using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

public sealed class TractionControlEffect : BassShakerEffect
{
    public TractionControlEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveTarget(TelemetryRecord telemetry)
    {
        // AC sends garbage values while still in the menu or garage.
        if (telemetry.Distance < 0.5)
        {
            return 0;
        }

        return Normalize(telemetry.Tc, 1);
    }
}
