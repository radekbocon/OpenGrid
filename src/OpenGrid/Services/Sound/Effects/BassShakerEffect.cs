using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Sound.Effects;

public enum BassShakerEffectCapability
{
    WheelSelection,
    FixedFrequency,
    LowPassFilter,
    Duration,
    Debounce,
    ActivationThresholds,
}

/// <summary>
/// Base class for a single bass shaker effect bound to one output mapping.
/// The effect owns its telemetry-derived state, smoothing and oscillator, and
/// exposes one mono sample at a time for the output to mix.
/// </summary>
public abstract class BassShakerEffect
{
    private const double SmoothingTimeConstantSeconds = 0.004;
    private const double TwoPi = Math.PI * 2;

    private static readonly IReadOnlyDictionary<BassShakerEffectType, IReadOnlyList<BassShakerEffectCapability>>
        ConfigurationCapabilities = new Dictionary<BassShakerEffectType, IReadOnlyList<BassShakerEffectCapability>>
        {
            [BassShakerEffectType.Abs] = CreateCapabilities(
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.ActivationThresholds),
            [BassShakerEffectType.Tc] = CreateCapabilities(
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.ActivationThresholds),
            [BassShakerEffectType.WheelSpin] = CreateCapabilities(
                BassShakerEffectCapability.WheelSelection,
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.ActivationThresholds),
            [BassShakerEffectType.WheelLock] = CreateCapabilities(
                BassShakerEffectCapability.WheelSelection,
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.ActivationThresholds),
            [BassShakerEffectType.GearShift] = CreateCapabilities(
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.Duration,
                BassShakerEffectCapability.Debounce),
            [BassShakerEffectType.RoadVibration] = CreateCapabilities(
                BassShakerEffectCapability.WheelSelection,
                BassShakerEffectCapability.FixedFrequency,
                BassShakerEffectCapability.ActivationThresholds),
            [BassShakerEffectType.EngineVibration] = CreateCapabilities(
                BassShakerEffectCapability.LowPassFilter),
        };

    private static readonly IReadOnlyList<BassShakerEffectCapability> NoConfigurationCapabilities =
        Array.Empty<BassShakerEffectCapability>();

    private readonly double _smoothingAlpha;
    private readonly double _lowPassAlpha;
    private double _targetGain;
    private double _smoothedGain;
    private double _targetFrequency;
    private double _smoothedFrequency;
    private double _filteredSample;
    private double _phase;

    protected BassShakerEffect(
        BassShakerEffectSettings settings,
        BassShakerMapping mapping,
        double sampleRate,
        bool useLowPassFilter = false)
    {
        Settings = settings;
        Mapping = mapping;
        SampleRate = sampleRate;
        _smoothingAlpha = 1 - Math.Exp(-1 / (SmoothingTimeConstantSeconds * sampleRate));
        var lowPassFrequency = double.IsFinite(settings.LowPassFrequency)
            ? Math.Clamp(settings.LowPassFrequency, 1, sampleRate * 0.49)
            : 150;
        _lowPassAlpha = useLowPassFilter
            ? 1 - Math.Exp(-TwoPi * lowPassFrequency / sampleRate)
            : 1;
        _targetFrequency = settings.Frequency;
        _smoothedFrequency = settings.Frequency;
    }

    public BassShakerEffectSettings Settings { get; }
    public BassShakerMapping Mapping { get; }

    protected double SampleRate { get; }

    public static IReadOnlyList<BassShakerEffectCapability> GetConfigurationCapabilities(BassShakerEffectType input) =>
        ConfigurationCapabilities.GetValueOrDefault(input, NoConfigurationCapabilities);

    public void HandleTelemetry(TelemetryRecord telemetry)
    {
        Volatile.Write(ref _targetGain, ResolveGain(telemetry));
        Volatile.Write(ref _targetFrequency, ResolveFrequency(telemetry));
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
        var targetFrequency = Volatile.Read(ref _targetFrequency);
        _smoothedFrequency += (targetFrequency - _smoothedFrequency) * _smoothingAlpha;
        var frequency = Math.Clamp(_smoothedFrequency, 0, SampleRate / 2);
        _phase += TwoPi * frequency / SampleRate;
        if (_phase > TwoPi)
        {
            _phase -= TwoPi;
        }

        var sample = _smoothedGain * Math.Sin(_phase);
        _filteredSample += _lowPassAlpha * (sample - _filteredSample);
        return _filteredSample;
    }

    /// <summary>Maps the latest telemetry frame to a target gain in the 0..1 range.</summary>
    protected abstract double ResolveGain(TelemetryRecord telemetry);

    /// <summary>Maps telemetry to oscillator frequency. Most effects use their configured frequency.</summary>
    protected virtual double ResolveFrequency(TelemetryRecord telemetry) => Settings.Frequency;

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

    private static IReadOnlyList<BassShakerEffectCapability> CreateCapabilities(
        params BassShakerEffectCapability[] capabilities) =>
        Array.AsReadOnly(capabilities);
}
