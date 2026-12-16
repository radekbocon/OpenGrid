using System.Text.Json.Serialization;

namespace OpenGrid.Models;

public enum BassShakerEffectType
{
    Abs,
    Tc,
    WheelSpin,
    WheelLock,
    GearShift,
    RoadVibration,
    EngineVibration,
}

[Flags]
public enum WheelSelection
{
    None = 0,
    FrontLeft = 1,
    FrontRight = 2,
    RearLeft = 4,
    RearRight = 8,
    All = FrontLeft | FrontRight | RearLeft | RearRight,
}

public class BassShakerConfiguration
{
    private List<string> _channels = ["Channel 1", "Channel 2"];
    private List<BassShakerInputSettings> _inputs = [];

    public double Volume { get; set; } = 1.0;

    /// <summary>
    /// Preset channel names. Their order maps to the target device's output channels.
    /// </summary>
    public List<string> Channels
    {
        get => _channels;
        set => _channels = value ?? [];
    }

    public List<BassShakerInputSettings> Inputs
    {
        get => _inputs;
        set => _inputs = value ?? [];
    }

    public BassShakerConfiguration Clone()
    {
        return new BassShakerConfiguration
        {
            Volume = Volume,
            Channels = Channels.ToList(),
            Inputs = Inputs
                .Where(static input => input is not null)
                .Select(static input => new BassShakerInputSettings
                {
                    Input = input.Input,
                    IsEnabled = input.IsEnabled,
                    Volume = input.Volume,
                    Frequency = input.Frequency,
                    LowPassFrequency = input.LowPassFrequency,
                    MinPercent = input.MinPercent,
                    MaxPercent = input.MaxPercent,
                    DurationMs = input.DurationMs,
                    DebounceMs = input.DebounceMs,
                    Mappings = input.Mappings
                        .Where(static mapping => mapping is not null)
                        .Select(static mapping => new BassShakerMapping
                        {
                            ChannelIndex = mapping.ChannelIndex,
                            Wheels = mapping.Wheels,
                        })
                        .ToList(),
                })
                .ToList(),
        };
    }
}

public class BassShakerPreset
{
    private BassShakerConfiguration _configuration = new();

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public BassShakerConfiguration Configuration
    {
        get => _configuration;
        set => _configuration = value ?? new BassShakerConfiguration();
    }
}

public class BassShakerPresetOverride : PresetOverride
{
}

public class BassShakerInputSettings
{
    private List<BassShakerMapping> _mappings = [];

    public BassShakerEffectType Input { get; set; }

    public List<BassShakerMapping> Mappings
    {
        get => _mappings;
        set => _mappings = value ?? [];
    }

    public bool IsEnabled { get; set; } = true;
    public double Volume { get; set; } = 1.0;
    public double Frequency { get; set; } = 45.0;
    public double LowPassFrequency { get; set; } = 100.0;
    public double MinPercent { get; set; } = 0;
    public double MaxPercent { get; set; } = 100;
    public double DurationMs { get; set; } = 100;
    public double DebounceMs { get; set; } = 100;
}

public class BassShakerMapping
{
    /// <summary>
    /// Zero-based index into the owning preset's channels. Null routes the effect
    /// to every output channel on the assigned device.
    /// </summary>
    public int? ChannelIndex { get; set; }

    // Older presets stored All, Left, and Right as enum values 0, 1, and 2.
    // Translate these to the new all-channels/null and zero-based channel model.
    [JsonPropertyName("Channel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    // ReSharper disable once UnusedMember.Global
    public int? LegacyChannel
    {
        get => null;
        set => ChannelIndex = value switch
        {
            1 => 0,
            2 => 1,
            _ => null,
        };
    }

    public WheelSelection Wheels { get; set; } = WheelSelection.All;
}

public static class BassShakerEffectTypeExtensions
{
    public static string GetDisplayName(this BassShakerEffectType input) =>
        input switch
        {
            BassShakerEffectType.Abs => "ABS",
            BassShakerEffectType.Tc => "Traction Control",
            BassShakerEffectType.WheelSpin => "Wheel Spin",
            BassShakerEffectType.WheelLock => "Wheel Lock",
            BassShakerEffectType.GearShift => "Gear Shift",
            BassShakerEffectType.RoadVibration => "Road Vibration",
            BassShakerEffectType.EngineVibration => "Engine Vibration",
            _ => input.ToString(),
        };

    public static string GetDescription(this BassShakerEffectType input) =>
        input switch
        {
            BassShakerEffectType.Abs => "Vibrates in response to ABS intervention.",
            BassShakerEffectType.Tc => "Vibrates in response to traction-control intervention.",
            BassShakerEffectType.WheelSpin => "Signals wheel spin on the selected wheels.",
            BassShakerEffectType.WheelLock => "Signals wheel lock on the selected wheels.",
            BassShakerEffectType.GearShift => "Plays a short pulse after a gear change.",
            BassShakerEffectType.RoadVibration => "Uses suspension movement to simulate road texture.",
            BassShakerEffectType.EngineVibration => "Produces continuous vibration based on engine RPM.",
            _ => string.Empty,
        };
}

public static class WheelSelectionExtensions
{
    public static bool Includes(this WheelSelection wheels, WheelSelection wheel) => (wheels & wheel) == wheel;
}
