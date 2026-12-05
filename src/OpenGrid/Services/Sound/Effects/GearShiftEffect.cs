using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Fires a momentary pulse whenever the telemetry gear changes. The pulse
/// decays on the audio clock so its length does not depend on telemetry rate.
/// </summary>
public sealed class GearShiftEffect : BassShakerEffect
{
    private Gear _lastGear;
    private string? _lastCarName;
    private bool _hasLastTelemetry;
    private double _impulseRemaining;

    public GearShiftEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
        : base(settings, mapping, sampleRate)
    {
    }

    protected override double ResolveTarget(TelemetryRecord telemetry)
    {
        var carChanged = _hasLastTelemetry &&
            !string.Equals(_lastCarName, telemetry.Car.Name, StringComparison.Ordinal);
        var gearChanged = _hasLastTelemetry && !carChanged && _lastGear != telemetry.CurrentGear;

        if (gearChanged && Settings.IsEnabled)
        {
            Volatile.Write(ref _impulseRemaining, Math.Max(0, Settings.DurationMs) / 1000.0);
        }

        _lastGear = telemetry.CurrentGear;
        _lastCarName = telemetry.Car.Name;
        _hasLastTelemetry = true;

        return 0;
    }

    protected override double GetCurrentGain()
    {
        var remaining = ConsumeImpulse();
        if (remaining <= 0)
        {
            return 0;
        }

        var duration = Settings.DurationMs / 1000.0;
        return duration > 0
            ? Math.Clamp(remaining / duration, 0, 1)
            : 0;
    }

    public override void Reset()
    {
        base.Reset();
        _hasLastTelemetry = false;
        Volatile.Write(ref _impulseRemaining, 0);
    }

    /// <summary>
    /// Advances the impulse envelope by one sample. Uses compare-exchange so a
    /// gear shift that arrives while the audio thread is advancing the envelope
    /// is not lost.
    /// </summary>
    private double ConsumeImpulse()
    {
        var step = 1.0 / SampleRate;

        while (true)
        {
            var remaining = Volatile.Read(ref _impulseRemaining);
            if (remaining <= 0)
            {
                return 0;
            }

            var next = Math.Max(0, remaining - step);
            if (Interlocked.CompareExchange(ref _impulseRemaining, next, remaining) == remaining)
            {
                return next;
            }
        }
    }
}
