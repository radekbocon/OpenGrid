using Avalonia.Media;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.Services.Devices;

public sealed record RpmLedEffectSnapshot(
    IReadOnlyList<Color> Leds,
    bool LightsOn);

public interface IRpmLedEffectService : IDisposable
{
    RpmLedEffectSnapshot? Evaluate(
        IRpmLedTelemetryDevice device,
        TelemetryRecord? telemetry,
        SteamGame? game = null);

    RpmLedEffectSnapshot? Evaluate(
        string deviceId,
        int ledCount,
        string? defaultPresetId,
        IEnumerable<PresetOverride> overrides,
        TelemetryRecord? telemetry,
        SteamGame? game = null);

    /// <summary>First frame of the default preset, used when opening a connection.</summary>
    IReadOnlyList<Color>? GetInitialLeds(IRpmLedTelemetryDevice device);

    IReadOnlyList<Color>? GetInitialLeds(
        int ledCount,
        string? defaultPresetId,
        IEnumerable<PresetOverride> overrides);

    void Reset(string deviceId);
}

/// <summary>
/// Computes generic LED effect state from telemetry. The active preset is
/// resolved per device from its default preset and game/car overrides, using
/// the same rules as bass shakers. Enabled effects are applied in list order:
/// later effects override LEDs set by earlier ones, and black LEDs are left
/// untouched so lower-priority effects can show through. Device-specific
/// services only transport the resolved state to hardware.
/// </summary>
public sealed class RpmLedEffectService : IRpmLedEffectService
{
    private readonly ICarConfigService _carConfigService;
    private readonly IDeviceService _deviceService;
    private readonly ILedPresetService _presetService;
    private readonly Dictionary<string, FlickerState> _flickerStates = [];
    private readonly Lock _sync = new();
    private bool _disposed;

    public RpmLedEffectService(
        ICarConfigService carConfigService,
        IDeviceService deviceService,
        ILedPresetService presetService)
    {
        _carConfigService = carConfigService;
        _deviceService = deviceService;
        _presetService = presetService;
        _presetService.PresetRemoved += OnPresetRemoved;
    }

    public RpmLedEffectSnapshot? Evaluate(
        IRpmLedTelemetryDevice device,
        TelemetryRecord? telemetry,
        SteamGame? game = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        return Evaluate(device.Id, device.RpmLedCount, device.DefaultLedPresetId, device.LedOverrides, telemetry, game);
    }

    public RpmLedEffectSnapshot? Evaluate(
        string deviceId,
        int ledCount,
        string? defaultPresetId,
        IEnumerable<PresetOverride> overrides,
        TelemetryRecord? telemetry,
        SteamGame? game = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(overrides);

        if (telemetry is null)
        {
            return null;
        }

        var preset = overrides.ResolvePreset(
            defaultPresetId,
            game?.AppId,
            telemetry.Car.Name,
            _presetService.GetById);

        var (leds, flickerFrame) = ResolveLeds(preset, telemetry, ledCount);
        var lightsOn = ResolveLightsOn(deviceId, flickerFrame);

        return new RpmLedEffectSnapshot(leds, lightsOn);
    }

    public IReadOnlyList<Color>? GetInitialLeds(IRpmLedTelemetryDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return GetInitialLeds(device.RpmLedCount, device.DefaultLedPresetId, device.LedOverrides);
    }

    public IReadOnlyList<Color>? GetInitialLeds(
        int ledCount,
        string? defaultPresetId,
        IEnumerable<PresetOverride> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);

        var preset = overrides.ResolvePreset(
            defaultPresetId,
            null,
            null,
            _presetService.GetById);

        var leds = Enumerable.Repeat(RpmLedSegment.OffLed, ledCount).ToList();
        var hasEnabledEffect = false;

        foreach (var effect in preset?.Configuration.Effects ?? [])
        {
            if (effect is not { IsEnabled: true })
            {
                continue;
            }

            if (effect.Type == LedEffectType.Rpm)
            {
                hasEnabledEffect = true;
                var firstFrame = RpmLedSegment.Normalize(effect.RpmSegments, ledCount)
                    .FirstOrDefault();
                if (firstFrame is not null)
                {
                    OverlayFrame(leds, firstFrame.Leds);
                }
            }
            else if (effect.Type == LedEffectType.RpmGradient)
            {
                // A gradient has no LEDs lit before the lowest configured
                // stop, which is also its state before telemetry arrives.
                hasEnabledEffect = true;
            }
            else if (effect.Type == LedEffectType.PitLimiter)
            {
                // Trigger-based static effect: inactive when there is no telemetry.
                hasEnabledEffect = true;
            }
        }

        return hasEnabledEffect ? leds : null;
    }

    public void Reset(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        lock (_sync)
        {
            _flickerStates.Remove(deviceId);
        }
    }

    private void OnPresetRemoved(object? sender, LedPreset preset)
    {
        foreach (var device in _deviceService.GetPersistedDevices().OfType<IRpmLedTelemetryDevice>())
        {
            var deviceChanged = false;

            if (device.DefaultLedPresetId == preset.Id)
            {
                device.DefaultLedPresetId = null;
                deviceChanged = true;
            }

            if (device.LedOverrides.RemoveAll(x => x.PresetId == preset.Id) > 0)
            {
                deviceChanged = true;
            }

            if (!deviceChanged)
            {
                continue;
            }

            _deviceService.SaveDevice(device);
            Reset(device.Id);
        }
    }

    private (List<Color> Leds, FlickerSettings? Flicker) ResolveLeds(
        LedPreset? preset,
        TelemetryRecord telemetry,
        int ledCount)
    {
        var leds = Enumerable.Repeat(RpmLedSegment.OffLed, ledCount).ToList();
        FlickerSettings? flicker = null;
        var thresholdPercent = GetRedlinePercent(telemetry);
        var effects = (preset?.Configuration.Effects ?? [])
            .Where(static effect => effect is { IsEnabled: true })
            .ToList();

        for (var i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            switch (effect.Type)
            {
                case LedEffectType.Rpm:
                {
                    var frame = SelectActiveFrame(
                        thresholdPercent,
                        RpmLedSegment.Normalize(effect.RpmSegments, ledCount));
                    if (frame is null)
                    {
                        continue;
                    }

                    OverlayFrame(leds, frame.Leds);
                    if (frame.Flicker)
                    {
                        flicker ??= new FlickerSettings($"{i}:{frame.ThresholdPercent}", frame.FlickerMs);
                    }

                    break;
                }
                case LedEffectType.RpmGradient:
                {
                    var color = RpmGradientStop.GetColor(
                        RpmGradientStop.Normalize(effect.GradientStops),
                        thresholdPercent);
                    var litCount = Math.Min(ledCount, (int)Math.Floor(thresholdPercent / 100f * ledCount));
                    for (var led = 0; led < litCount; led++)
                    {
                        leds[led] = color;
                    }

                    var flashAt = Math.Clamp(
                        effect.GradientFlickerThresholdPercent,
                        RpmGradientStop.MinThresholdPercent,
                        RpmGradientStop.MaxThresholdPercent);
                    if (effect.GradientFlicker && thresholdPercent >= flashAt)
                    {
                        flicker ??= new FlickerSettings(
                            $"gradient:{i}:{flashAt}",
                            Math.Clamp(effect.GradientFlickerMs,
                                RpmLedSegment.MinFlickerMs,
                                RpmLedSegment.MaxFlickerMs));
                    }

                    break;
                }
                case LedEffectType.PitLimiter:
                {
                    if (!telemetry.IsPitLimiterOn)
                    {
                        continue;
                    }

                    var frame = NormalizeStaticFrame(effect.StaticLeds, ledCount);
                    OverlayFrame(leds, frame);
                    if (effect.StaticFlicker)
                    {
                        flicker ??= new FlickerSettings(
                            $"pit:{i}",
                            Math.Clamp(effect.StaticFlickerMs, RpmLedSegment.MinFlickerMs, RpmLedSegment.MaxFlickerMs));
                    }

                    break;
                }
            }
        }

        return (leds, flicker);
    }

    private static List<Color> NormalizeStaticFrame(IReadOnlyList<Color>? leds, int ledCount)
    {
        var count = Math.Max(1, ledCount);
        if (leds is null || leds.Count == 0)
        {
            return Enumerable.Repeat(RpmLedSegment.OffLed, count).ToList();
        }

        var source = leds.ToList();
        if (source.Count == count)
        {
            return source;
        }

        if (source.Count < count)
        {
            var nonOff = source.Where(c => c != RpmLedSegment.OffLed).Distinct().ToList();
            // Uniform frame (all same color, e.g. all red): expand to fill all slots.
            // This keeps solid/static effects working when MOZA button LEDs require
            // 10 logical slots but the preset was authored with fewer.
            if (nonOff.Count == 1 && source.All(c => c != RpmLedSegment.OffLed))
            {
                var fill = nonOff[0];
                return Enumerable.Range(0, count).Select(i => i < source.Count ? source[i] : fill).ToList();
            }

            // Patterned frame: preserve exact layout; missing slots are off.
            return Enumerable.Range(0, count)
                .Select(i => i < source.Count ? source[i] : RpmLedSegment.OffLed)
                .ToList();
        }

        return source.Take(count).ToList();
    }

    private static void OverlayFrame(IList<Color> leds, IReadOnlyList<Color> frame)
    {
        for (var i = 0; i < leds.Count && i < frame.Count; i++)
        {
            // Black is treated as transparent when effects are layered, so an
            // LED not set by a later effect keeps the earlier effect's colour.
            if (frame[i] != RpmLedSegment.OffLed)
            {
                leds[i] = frame[i];
            }
        }
    }

    private bool ResolveLightsOn(string deviceId, FlickerSettings? flicker)
    {
        lock (_sync)
        {
            if (!_flickerStates.TryGetValue(deviceId, out var state))
            {
                state = new FlickerState();
                _flickerStates[deviceId] = state;
            }

            var frameId = flicker?.Id ?? "off";
            if (frameId != state.FrameId)
            {
                state.FrameId = frameId;
                state.LightsOn = true;
                state.LastToggleTicks = DateTime.Now.Ticks;
            }

            if (flicker is null)
            {
                state.LightsOn = true;
                return true;
            }

            var intervalTicks = TimeSpan.FromMilliseconds(Math.Max(1, flicker.IntervalMs)).Ticks;
            var now = DateTime.Now.Ticks;
            if (now - state.LastToggleTicks >= intervalTicks)
            {
                state.LightsOn = !state.LightsOn;
                state.LastToggleTicks = now;
            }

            return state.LightsOn;
        }
    }

    private static RpmLedSegment? SelectActiveFrame(
        float thresholdPercent,
        IReadOnlyList<RpmLedSegment> segments)
    {
        RpmLedSegment? active = null;
        foreach (var segment in segments)
        {
            if (thresholdPercent < segment.ThresholdPercent)
            {
                break;
            }

            active = segment;
        }

        return active;
    }

    private float GetRedlinePercent(TelemetryRecord telemetry)
    {
        var referenceRpm = GetReferenceRpm(telemetry);
        return Math.Clamp(telemetry.EngineRpm / Math.Max(referenceRpm, 1f), 0f, 1f) * 100f;
    }

    private float GetReferenceRpm(TelemetryRecord telemetry)
    {
        var profile = string.IsNullOrWhiteSpace(telemetry.Car.Name)
            ? null
            : _carConfigService.GetByCarName(telemetry.Car.Name);

        var maxRpm = telemetry.MaxRpm > 0
            ? telemetry.MaxRpm
            : profile?.MaxRpm ?? 8000;

        var redline = profile?.RedlineRpm ?? 0;
        return redline > 0 ? Math.Min(redline, maxRpm) : maxRpm;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _presetService.PresetRemoved -= OnPresetRemoved;

        lock (_sync)
        {
            _flickerStates.Clear();
        }
    }

    /// <summary>Identifies the active flashing part of an effect and its timing.</summary>
    private sealed record FlickerSettings(string Id, int IntervalMs);

    private sealed class FlickerState
    {
        public string? FrameId { get; set; }
        public bool LightsOn { get; set; } = true;
        public long LastToggleTicks { get; set; }
    }
}
