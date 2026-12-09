using System.Collections.ObjectModel;
using Material.Icons;
using OpenGrid.Models;
using OpenGrid.Services;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Sound;

namespace OpenGrid.ViewModels;

public partial class SoundDeviceItemViewModel : DeviceItemViewModel
{
    private readonly IBassShakerService _bassShakerService;
    private readonly IBassShakerPresetService _presetService;
    private string? _channelCountWarning;

    public override MaterialIconKind IconKind => MaterialIconKind.VolumeHigh;

    public DevicePresetSettingsViewModel PresetSettings { get; }
    public ObservableCollection<SoundDeviceOutputChannelViewModel> OutputChannels { get; } = [];
    public string? ChannelCountWarning
    {
        get => _channelCountWarning;
        private set
        {
            if (SetProperty(ref _channelCountWarning, value))
            {
                OnPropertyChanged(nameof(HasChannelCountMismatch));
            }
        }
    }

    public bool HasChannelCountMismatch => !string.IsNullOrEmpty(ChannelCountWarning);

    public SoundDeviceItemViewModel(
        IDeviceService deviceService,
        IBassShakerService bassShakerService,
        IBassShakerPresetService presetService,
        ICarConfigService carConfigService,
        Action<DeviceItemViewModel> onRemove)
        : base(deviceService, onRemove)
    {
        _bassShakerService = bassShakerService;
        _presetService = presetService;

        PresetSettings = new DevicePresetSettingsViewModel(
            carConfigService,
            static id => new BassShakerPresetOverride { PresetId = id },
            OnPresetSettingsChanged,
            AddOverride,
            RemoveOverride);
    }

    protected override void InitDevice(IDevice device)
    {
        if (device is not SoundDevice soundDevice)
        {
            OutputChannels.Clear();
            PresetSettings.Initialize([], null, []);
            ChannelCountWarning = null;
            return;
        }

        OutputChannels.Clear();
        for (var channelIndex = 0; channelIndex < soundDevice.ChannelCount; channelIndex++)
        {
            OutputChannels.Add(new SoundDeviceOutputChannelViewModel(
                channelIndex,
                index => _bassShakerService.TestChannelAsync(soundDevice, index)));
        }

        PresetSettings.Initialize(
            _presetService.GetAll().Select(x => new PresetOption(x)),
            soundDevice.DefaultBassShakerPresetId,
            soundDevice.BassShakerOverrides);

        UpdateChannelCountWarning();
        ConfigureBassShaker();
    }

    private void UpdateChannelCountWarning()
    {
        if (Device is not SoundDevice soundDevice)
        {
            ChannelCountWarning = null;
            return;
        }

        var assignedPresetIds = PresetSettings.Overrides
            .Select(static item => item.Model.PresetId)
            .Append(PresetSettings.SelectedPresetId)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var mismatchedPresets = assignedPresetIds
            .Select(_presetService.GetById)
            .Where(preset => preset is not null &&
                             preset.Configuration.Channels.Count != soundDevice.ChannelCount)
            .Select(static preset => $"{preset!.Name} ({preset.Configuration.Channels.Count})")
            .ToList();

        ChannelCountWarning = mismatchedPresets.Count == 0
            ? null
            : $"Assigned preset channel count does not match this device's {soundDevice.ChannelCount} output channels. " +
              $"Mismatched presets: {string.Join(", ", mismatchedPresets)}. Channels map by index.";
    }

    private void AddOverride(PresetOverride presetOverride)
    {
        if (presetOverride is BassShakerPresetOverride bassShakerOverride &&
            Device is SoundDevice soundDevice)
        {
            soundDevice.BassShakerOverrides.Add(bassShakerOverride);
        }
    }

    private void RemoveOverride(PresetOverride presetOverride)
    {
        if (presetOverride is BassShakerPresetOverride bassShakerOverride &&
            Device is SoundDevice soundDevice)
        {
            soundDevice.BassShakerOverrides.Remove(bassShakerOverride);
        }
    }

    private void OnPresetSettingsChanged()
    {
        if (Device is not SoundDevice soundDevice)
        {
            return;
        }

        soundDevice.DefaultBassShakerPresetId = PresetSettings.SelectedPresetId;
        DeviceService.SaveDevice(soundDevice);
        UpdateChannelCountWarning();
        ConfigureBassShaker();
    }

    private void ConfigureBassShaker()
    {
        if (Device is SoundDevice soundDevice)
        {
            _bassShakerService.ConfigureDevice(soundDevice);
        }
    }
}
