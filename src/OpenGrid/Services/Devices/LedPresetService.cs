using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using OpenGrid.Models;
using Serilog;

namespace OpenGrid.Services.Devices;

public sealed class LedPresetService : ILedPresetService
{
    private const int MinLeds = 1;

    private static readonly string PresetsDirectory = Path.Combine(
        Program.AppDataDirectory,
        "led-presets");

    private readonly List<LedPreset> _presets = [];

    public event EventHandler<LedPreset>? PresetAdded;
    public event EventHandler<LedPreset>? PresetUpdated;
    public event EventHandler<LedPreset>? PresetRemoved;

    public LedPresetService()
    {
        Directory.CreateDirectory(PresetsDirectory);
        LoadAll();
    }

    public IReadOnlyList<LedPreset> GetAll() => _presets;

    public LedPreset? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _presets.FirstOrDefault(preset => preset.Id == id);
    }

    public LedPreset Create(string name, LedPresetConfiguration? configuration = null)
    {
        var preset = new LedPreset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(name) ? "New Preset" : name.Trim(),
            Configuration = configuration?.Clone() ?? CreateDefaultConfiguration(),
        };

        _presets.Add(preset);
        SaveToFile(preset);
        PresetAdded?.Invoke(this, preset);
        return preset;
    }

    public void Save(LedPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Id))
        {
            preset.Id = Guid.NewGuid().ToString("N");
        }

        if (!_presets.Contains(preset))
        {
            _presets.Add(preset);
        }

        NormalizeConfiguration(preset.Configuration);
        SaveToFile(preset);
        PresetUpdated?.Invoke(this, preset);
    }

    public void Remove(string id)
    {
        var preset = GetById(id);
        if (preset is null)
        {
            return;
        }

        _presets.Remove(preset);
        DeleteFile(preset);
        PresetRemoved?.Invoke(this, preset);
    }

    public static LedPresetConfiguration CreateDefaultConfiguration(int ledCount = 10)
    {
        return new LedPresetConfiguration
        {
            LedCount = Math.Max(MinLeds, ledCount),
        };
    }

    private static void NormalizeConfiguration(LedPresetConfiguration configuration)
    {
        configuration.LedCount = Math.Max(MinLeds, configuration.LedCount);
        configuration.Effects.RemoveAll(static effect =>
            effect is not { } settings || !Enum.IsDefined(settings.Type));

        foreach (var effect in configuration.Effects)
        {
            if (effect.Type == LedEffectType.Rpm)
            {
                if (effect.RpmSegments.Count == 0)
                {
                    effect.RpmSegments = RpmLedSegment.CreateDefault(configuration.LedCount);
                }
            }
            else if (effect.Type == LedEffectType.RpmGradient)
            {
                effect.GradientStops = RpmGradientStop.Normalize(effect.GradientStops);
                effect.GradientFlickerThresholdPercent = Math.Clamp(
                    effect.GradientFlickerThresholdPercent,
                    RpmGradientStop.MinThresholdPercent,
                    RpmGradientStop.MaxThresholdPercent);
                effect.GradientFlickerMs = Math.Clamp(
                    effect.GradientFlickerMs,
                    RpmLedSegment.MinFlickerMs,
                    RpmLedSegment.MaxFlickerMs);
            }
            else if (effect.Type == LedEffectType.PitLimiter)
            {
                effect.StaticLeds = NormalizeStaticLeds(effect.StaticLeds, configuration.LedCount);
                effect.StaticFlickerMs = Math.Clamp(
                    effect.StaticFlickerMs,
                    RpmLedSegment.MinFlickerMs,
                    RpmLedSegment.MaxFlickerMs);
            }
        }
    }

    private void LoadAll()
    {
        foreach (var file in Directory.GetFiles(PresetsDirectory, "*.json"))
        {
            try
            {
                var json = File.ReadAllText(file);
                var dto = JsonSerializer.Deserialize<LedPresetDto>(json);
                if (dto is null)
                {
                    continue;
                }

                var preset = FromDto(dto);

                if (string.IsNullOrWhiteSpace(preset.Id))
                {
                    preset.Id = Path.GetFileNameWithoutExtension(file);
                }

                if (_presets.Any(x => x.Id == preset.Id))
                {
                    Log.Warning("Skipping duplicate LED preset id {PresetId} from {File}", preset.Id, file);
                    continue;
                }

                NormalizeConfiguration(preset.Configuration);
                _presets.Add(preset);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load LED preset from {File}", file);
            }
        }
    }

    private static LedPreset FromDto(LedPresetDto dto)
    {
        var dtoConfiguration = dto.Configuration;
        if (dtoConfiguration is null)
        {
            return new LedPreset
            {
                Id = dto.Id,
                Name = dto.Name,
                Configuration = CreateDefaultConfiguration(),
            };
        }

        var ledCount = dtoConfiguration.LedCount is > 0
            ? dtoConfiguration.LedCount.Value
            : 10;

        var effects = (dtoConfiguration.Effects ?? [])
            .Where(static effect => effect is not null)
            .Select(static effect => new LedEffectSettings
            {
                Type = effect.Type,
                IsEnabled = effect.IsEnabled,
                RpmSegments = ParseSegments(effect.RpmSegments),
                GradientStops = ParseGradientStops(effect.GradientStops),
                GradientFlicker = effect.GradientFlicker,
                GradientFlickerThresholdPercent = effect.GradientFlickerThresholdPercent,
                GradientFlickerMs = effect.GradientFlickerMs,
                StaticLeds = ParseColors(effect.StaticLeds),
                StaticFlicker = effect.StaticFlicker,
                StaticFlickerMs = effect.StaticFlickerMs,
            })
            .ToList();

        // Migrate presets saved before a preset could hold multiple effects.
        if (dtoConfiguration.Effects is null)
        {
            effects.Add(new LedEffectSettings
            {
                Type = dtoConfiguration.EffectType ?? LedEffectType.Rpm,
                IsEnabled = true,
                RpmSegments = ParseSegments(dtoConfiguration.RpmSegments),
            });
        }

        return new LedPreset
        {
            Id = dto.Id,
            Name = dto.Name,
            Configuration = new LedPresetConfiguration
            {
                LedCount = ledCount,
                Effects = effects,
            },
        };
    }

    private static List<RpmLedSegment> ParseSegments(IEnumerable<RpmLedSegmentDto>? segments) =>
        (segments ?? [])
            .Select(static segment => new RpmLedSegment(
                (segment.Leds ?? []).Select(static led => Color.Parse(led)),
                segment.ThresholdPercent,
                segment.Flicker,
                segment.FlickerMs))
            .ToList();

    private static List<RpmGradientStop> ParseGradientStops(IEnumerable<RpmGradientStopDto>? stops) =>
        (stops ?? [])
            .Where(static stop => stop is not null)
            .Select(static stop => new RpmGradientStop(
                stop.ThresholdPercent,
                string.IsNullOrWhiteSpace(stop.Color) ? RpmLedSegment.OffLed : Color.Parse(stop.Color)))
            .ToList();

    private static List<Color> ParseColors(IEnumerable<string>? leds) =>
        (leds ?? [])
            .Select(static led => string.IsNullOrWhiteSpace(led) ? RpmLedSegment.OffLed : Color.Parse(led))
            .ToList();

    private static List<Color> NormalizeStaticLeds(IEnumerable<Color>? leds, int ledCount)
    {
        var target = Math.Max(MinLeds, ledCount);
        var source = leds?.ToList() ?? [];
        if (source.Count == 0)
        {
            return Enumerable.Repeat(LedColorPalette.Red, target).ToList();
        }

        // Preserve exact frame layout; missing LEDs are off (do not auto-fill),
        // otherwise intentional patterns (e.g. only last LED blue) get corrupted.
        return Enumerable.Range(0, target)
            .Select(i => i < source.Count ? source[i] : RpmLedSegment.OffLed)
            .ToList();
    }

    private static LedPresetDto ToDto(LedPreset preset)
    {
        return new LedPresetDto
        {
            Id = preset.Id,
            Name = preset.Name,
            Configuration = new LedPresetConfigurationDto
            {
                LedCount = preset.Configuration.LedCount,
                Effects = preset.Configuration.Effects
                    .Where(static effect => effect is not null)
                    .Select(static effect => new LedEffectSettingsDto
                    {
                        Type = effect.Type,
                        IsEnabled = effect.IsEnabled,
                        RpmSegments = effect.RpmSegments
                            .Select(static segment => new RpmLedSegmentDto
                            {
                                ThresholdPercent = segment.ThresholdPercent,
                                Flicker = segment.Flicker,
                                FlickerMs = segment.FlickerMs,
                                Leds = segment.Leds.Select(static led => led.ToString()).ToList(),
                            })
                            .ToList(),
                        GradientStops = effect.GradientStops
                            .Select(static stop => new RpmGradientStopDto
                            {
                                ThresholdPercent = stop.ThresholdPercent,
                                Color = stop.Color.ToString(),
                            })
                            .ToList(),
                        GradientFlicker = effect.GradientFlicker,
                        GradientFlickerThresholdPercent = effect.GradientFlickerThresholdPercent,
                        GradientFlickerMs = effect.GradientFlickerMs,
                        StaticLeds = effect.StaticLeds.Select(static led => led.ToString()).ToList(),
                        StaticFlicker = effect.StaticFlicker,
                        StaticFlickerMs = effect.StaticFlickerMs,
                    })
                    .ToList(),
            },
        };
    }

    private static void SaveToFile(LedPreset preset)
    {
        try
        {
            File.WriteAllText(GetPresetPath(preset), JsonSerializer.Serialize(ToDto(preset)));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save LED preset {PresetId}", preset.Id);
        }
    }

    private static void DeleteFile(LedPreset preset)
    {
        try
        {
            var path = GetPresetPath(preset);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to delete LED preset {PresetId}", preset.Id);
        }
    }

    private static string GetPresetPath(LedPreset preset) =>
        Path.Combine(PresetsDirectory, $"{preset.Id}.json");

    private class LedPresetDto
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public LedPresetConfigurationDto? Configuration { get; init; }
    }

    private class LedPresetConfigurationDto
    {
        public int? LedCount { get; init; }
        public List<LedEffectSettingsDto>? Effects { get; init; }

        // Legacy fields, read only. Presets written before effects were
        // introduced stored a single effect directly on the configuration.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LedEffectType? EffectType { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<RpmLedSegmentDto>? RpmSegments { get; init; }
    }

    private class LedEffectSettingsDto
    {
        public LedEffectType Type { get; init; }
        public bool IsEnabled { get; init; } = true;
        public List<RpmLedSegmentDto>? RpmSegments { get; init; }
        public List<RpmGradientStopDto>? GradientStops { get; init; }
        public bool GradientFlicker { get; init; }

        public int GradientFlickerThresholdPercent { get; init; } = RpmGradientStop.MaxThresholdPercent;

        // Presets saved before this setting existed keep the original timing.
        public int GradientFlickerMs { get; init; } = RpmLedSegment.DefaultFlickerMs;

        public List<string>? StaticLeds { get; init; }
        public bool StaticFlicker { get; init; }
        public int StaticFlickerMs { get; init; } = RpmLedSegment.DefaultFlickerMs;
    }

    private class RpmLedSegmentDto
    {
        public int ThresholdPercent { get; init; }
        public bool Flicker { get; init; }

        // Presets saved before this setting existed keep the original timing.
        public int FlickerMs { get; init; } = RpmLedSegment.DefaultFlickerMs;

        public List<string>? Leds { get; init; }
    }

    private class RpmGradientStopDto
    {
        public int ThresholdPercent { get; init; }
        public string? Color { get; init; }
    }
}
