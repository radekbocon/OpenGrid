using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

/// <summary>
/// Base class for a single bass shaker effect bound to one output mapping.
/// The effect owns its telemetry-derived state, smoothing and oscillator, and
/// exposes one mono sample at a time for the output to mix.
/// </summary>
public abstract class BassShakerEffect
{
    private const double SmoothingTimeConstantSeconds = 0.004;
    private const double TwoPi = Math.PI * 2;

    private readonly double _smoothingAlpha;
    private double _targetGain;
    private double _smoothedGain;
    private double _phase;

    protected BassShakerEffect(
        BassShakerInputSettings settings,
        BassShakerMapping mapping,
        double sampleRate)
    {
        Settings = settings;
        Mapping = mapping;
        SampleRate = sampleRate;
        _smoothingAlpha = 1 - Math.Exp(-1 / (SmoothingTimeConstantSeconds * sampleRate));
    }

    public BassShakerInputSettings Settings { get; }
    public BassShakerMapping Mapping { get; }

    protected double SampleRate { get; }

    public void HandleTelemetry(TelemetryRecord telemetry)
    {
        Volatile.Write(ref _targetGain, ResolveTarget(telemetry));
    }

    public virtual void Reset()
    {
        Volatile.Write(ref _targetGain, 0);
    }

    public double RenderSample()
    {
        var targetGain = Settings.IsEnabled
            ? Settings.Volume * GetCurrentGain()
            : 0;

        _smoothedGain += (targetGain - _smoothedGain) * _smoothingAlpha;
        _phase += TwoPi * Settings.Frequency / SampleRate;
        if (_phase > TwoPi)
        {
            _phase -= TwoPi;
        }

        return _smoothedGain * Math.Sin(_phase);
    }

    /// <summary>Maps the latest telemetry frame to a target gain in the 0..1 range.</summary>
    protected abstract double ResolveTarget(TelemetryRecord telemetry);

    /// <summary>
    /// Current gain before device volume is applied. Continuous effects return
    /// their resolved target; momentary effects can override this to advance an
    /// envelope on the audio clock.
    /// </summary>
    protected virtual double GetCurrentGain() => Volatile.Read(ref _targetGain);

    protected double Normalize(double value, double referenceMax)
    {
        var min = referenceMax * Settings.MinPercent / 100.0;
        var max = referenceMax * Settings.MaxPercent / 100.0;
        var range = max - min;
        return range > 0
            ? Math.Clamp((value - min) / range, 0, 1)
            : 0;
    }
}
