using OpenGrid.Models;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Sound;

namespace OpenGrid.ViewModels;

public class BassShakerPresetsViewModel : PresetListViewModel<BassShakerPreset>
{
    private readonly IBassShakerPresetService _presetService;
    private readonly IDeviceService _deviceService;
    private readonly IBassShakerService _bassShakerService;
    private IReadOnlyList<SoundDevice> _connectedSoundDevices = [];
    private bool _connectedSoundDevicesLoaded;

    public BassShakerPresetsViewModel(
        IBassShakerPresetService presetService,
        IDeviceService deviceService,
        IBassShakerService bassShakerService)
    {
        _presetService = presetService;
        _deviceService = deviceService;
        _bassShakerService = bassShakerService;
    }

    protected override async Task OnLoadedAsync()
    {
        if (!_connectedSoundDevicesLoaded)
        {
            _connectedSoundDevices = await Task.Run(() =>_deviceService.GetPersistedDevices()
                .OfType<SoundDevice>()
                .Where(static device => device.Status == DeviceConnectionStatus.Connected)
                .ToList());
            _connectedSoundDevicesLoaded = true;
        }

        await base.OnLoadedAsync();
    }

    protected override IReadOnlyList<BassShakerPreset> GetPresets() => _presetService.GetAll();

    protected override BassShakerPreset CreatePreset(string name, BassShakerPreset? copyFrom)
    {
        return _presetService.Create(name, copyFrom?.Configuration);
    }

    protected override void SavePreset(BassShakerPreset preset) => _presetService.Save(preset);

    protected override void RemovePreset(BassShakerPreset preset) => _presetService.Remove(preset.Id);

    protected override string GetPresetName(BassShakerPreset preset) => preset.Name;

    protected override void SetPresetName(BassShakerPreset preset, string name) => preset.Name = name;

    protected override string GetPresetSummary(BassShakerPreset preset)
    {
        var effects = preset.Configuration.Inputs.Count;
        var effectSummary = $"{effects} {(effects == 1 ? "effect" : "effects")}";
        var channels = preset.Configuration.Channels.Count;
        return $"{effectSummary} · {channels} {(channels == 1 ? "channel" : "channels")}";
    }

    protected override object? CreateEditor(BassShakerPreset preset)
    {
        var targetDevices = _connectedSoundDevices
            .Where(device => device.DefaultBassShakerPresetId == preset.Id ||
                             device.BassShakerOverrides.Any(item => item.PresetId == preset.Id))
            .ToList();
        return new BassShakerConfigurationViewModel(
            preset.Configuration,
            OnEditorChanged,
            settings => TestEffectAsync(targetDevices, settings, preset.Configuration.Volume),
            targetDevices.Count > 0);
    }

    private async Task TestEffectAsync(
        IReadOnlyList<SoundDevice> targetDevices,
        BassShakerEffectSettings settings,
        double masterVolume)
    {
        var channelIndexes = settings.Mappings
            .Select(static mapping => mapping.ChannelIndex)
            .Distinct()
            .ToList();
        double? frequency = settings.Frequency > 0 ? settings.Frequency : null;
        double? durationMs = settings.Input == BassShakerEffectType.GearShift && settings.DurationMs > 0
            ? settings.DurationMs
            : null;
        var volume = GetNormalizedVolume(masterVolume) * GetNormalizedVolume(settings.Volume);

        foreach (var device in targetDevices)
        {
            await _bassShakerService.TestChannelsAsync(
                device,
                channelIndexes,
                frequency,
                durationMs,
                volume);
        }
    }

    private static double GetNormalizedVolume(double volume) =>
        double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : 1;

    protected override PresetItemViewModel<BassShakerPreset> CreateItem(
        BassShakerPreset preset,
        Action<PresetItemViewModel<BassShakerPreset>> duplicate,
        Func<PresetItemViewModel<BassShakerPreset>, Task> remove)
    {
        return new BassShakerPresetItemViewModel(preset, _presetService, duplicate, remove);
    }
}
