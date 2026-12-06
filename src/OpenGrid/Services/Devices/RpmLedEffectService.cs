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

            hasEnabledEffect = effect.ApplyInitial(leds, ledCount) || hasEnabledEffect;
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
            var effectFlicker = effects[i].Apply(leds, telemetry, ledCount, thresholdPercent, i.ToString());
            if (effectFlicker is not null)
            {
                flicker ??= new FlickerSettings(effectFlicker.Id, effectFlicker.IntervalMs);
            }
        }

        return (leds, flicker);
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
