using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Fires a momentary pulse after the telemetry gear has been stable for the
/// configured debounce time. The pulse decays on the audio clock so its length
/// does not depend on telemetry rate.
/// </summary>
public sealed class GearShiftEffect : BassShakerEffect
{
    private Gear _lastGear;
    private string? _lastCarName;
    private bool _hasLastTelemetry;
    private bool _hasPendingShift;
    private long _pendingSinceTickCount;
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
        var now = Environment.TickCount64;
        var carChanged = _hasLastTelemetry &&
            !string.Equals(_lastCarName, telemetry.Car.Name, StringComparison.Ordinal);
        var gearChanged = _hasLastTelemetry && !carChanged && _lastGear != telemetry.CurrentGear;

        if (carChanged)
        {
            _hasPendingShift = false;
        }
        else if (gearChanged)
        {
            // Wait for the gear to settle so intermediate neutral readings do
            // not fire a pulse of their own.
            _hasPendingShift = true;
            _pendingSinceTickCount = now;
        }

        if (_hasPendingShift && now - _pendingSinceTickCount >= GetDebounceMs())
        {
            _hasPendingShift = false;
            if (Settings.IsEnabled)
            {
                Volatile.Write(ref _impulseRemaining, Math.Max(0, Settings.DurationMs) / 1000.0);
            }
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
        _hasPendingShift = false;
        Volatile.Write(ref _impulseRemaining, 0);
    }

    private long GetDebounceMs() => (long)Math.Max(0, Settings.DebounceMs);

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
