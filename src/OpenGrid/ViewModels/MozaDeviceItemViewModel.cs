using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;
using OpenGrid.Models;
using OpenGrid.Services;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Devices.Moza;

namespace OpenGrid.ViewModels;

public partial class MozaDeviceItemViewModel : DeviceItemViewModel
{
    private const int MaxLeds = 16;

    private readonly IMozaDeviceService _mozaDeviceService;
    private readonly ILedPresetService _presetService;
    private readonly IRpmLedEffectService _rpmLedEffectService;
    private bool _isInitializing;
    private bool _isInitialized;

    public override MaterialIconKind IconKind => MaterialIconKind.Gauge;

    public IReadOnlyList<int> LedCountOptions { get; } =
        Enumerable.Range(1, MaxLeds).ToArray();

    // MOZA button LED group (0x01) exposes 10 logical LED slots; 6-button wheels
    // map physical buttons across these slots, so fewer than 10 cannot address all.
    public IReadOnlyList<int> ButtonLedCountOptions { get; } =
        Enumerable.Range(10, MaxLeds - 9).ToArray();

    public string PortName => (Device as MozaSerialDevice)?.PortName ?? "-";

    public string SerialNumber => (Device as MozaSerialDevice)?.SerialNumber ?? "-";

    public string Category => (Device as MozaSerialDevice)?.Category.ToString() ?? "-";

    public DevicePresetSettingsViewModel PresetSettings { get; }
    public DevicePresetSettingsViewModel ButtonPresetSettings { get; }

    [ObservableProperty]
    private bool _driveLedsWithTelemetry;

    [ObservableProperty]
    private int _ledCount = 10;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLedCountMismatch))]
    private string? _ledCountWarning;

    public bool HasLedCountMismatch => LedCountWarning is not null;

    [ObservableProperty]
    private bool _driveButtonLedsWithTelemetry;

    [ObservableProperty]
    private int _buttonLedCount = 10;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasButtonLedCountMismatch))]
    private string? _buttonLedCountWarning;

    public bool HasButtonLedCountMismatch => ButtonLedCountWarning is not null;

    public MozaDeviceItemViewModel(
        IDeviceService deviceService,
        IMozaDeviceService mozaDeviceService,
        ILedPresetService presetService,
        IRpmLedEffectService rpmLedEffectService,
        ICarConfigService carConfigService,
        Action<DeviceItemViewModel> onRemove)
        : base(deviceService, onRemove)
    {
        _mozaDeviceService = mozaDeviceService;
        _presetService = presetService;
        _rpmLedEffectService = rpmLedEffectService;

        PresetSettings = new DevicePresetSettingsViewModel(
            carConfigService,
            static id => new LedPresetOverride { PresetId = id },
            OnPresetSettingsChanged,
            AddOverride,
            RemoveOverride);

        ButtonPresetSettings = new DevicePresetSettingsViewModel(
            carConfigService,
            static id => new LedPresetOverride { PresetId = id },
            OnButtonPresetSettingsChanged,
            AddButtonOverride,
            RemoveButtonOverride,
            itemsLocationHint: "Presets are created and edited on the Presets page.",
            emptyOverridesHint: "No game or car overrides configured. The default preset will be used for button LEDs.");
    }

    protected override void InitDevice(IDevice device)
    {
        _isInitializing = true;

        if (device is MozaSerialDevice serialDevice)
        {
            DriveLedsWithTelemetry = serialDevice.DriveLedsWithTelemetry;
            LedCount = Math.Clamp(serialDevice.RpmLedCount, 1, MaxLeds);
            serialDevice.RpmLedCount = LedCount;

            DriveButtonLedsWithTelemetry = serialDevice.DriveButtonLedsWithTelemetry;
            ButtonLedCount = Math.Clamp(serialDevice.ButtonLedCount, 10, MaxLeds);
            serialDevice.ButtonLedCount = ButtonLedCount;

            var presets = _presetService.GetAll().Select(x => new PresetOption(x)).ToList();
            PresetSettings.Initialize(presets, serialDevice.DefaultLedPresetId, serialDevice.LedOverrides);
            ButtonPresetSettings.Initialize(presets, serialDevice.DefaultButtonLedPresetId, serialDevice.ButtonLedOverrides);
            RefreshLedCountWarning();
            RefreshButtonLedCountWarning();

            _mozaDeviceService.ConfigureDeviceAsync(serialDevice).FireAndForgetSafe();
        }
        else
        {
            DriveLedsWithTelemetry = false;
            DriveButtonLedsWithTelemetry = false;
            PresetSettings.Initialize([], null, []);
            ButtonPresetSettings.Initialize([], null, []);
        }

        OnPropertyChanged(nameof(PortName));
        OnPropertyChanged(nameof(SerialNumber));
        OnPropertyChanged(nameof(Category));

        _isInitializing = false;
        _isInitialized = true;
    }

    partial void OnDriveLedsWithTelemetryChanged(bool value)
    {
        SaveAndConfigure();
    }

    partial void OnLedCountChanged(int value)
    {
        if (_isInitializing || !_isInitialized)
        {
            return;
        }

        SaveAndConfigure();
        RefreshLedCountWarning();
    }

    partial void OnDriveButtonLedsWithTelemetryChanged(bool value)
    {
        SaveAndConfigure();
    }

    partial void OnButtonLedCountChanged(int value)
    {
        if (_isInitializing || !_isInitialized)
        {
            return;
        }

        SaveAndConfigure();
        RefreshButtonLedCountWarning();
    }

    protected override void OnDeviceSettingsChanged()
    {
        SaveAndConfigure();
    }

    private void AddOverride(PresetOverride presetOverride)
    {
        if (presetOverride is LedPresetOverride ledOverride &&
            Device is MozaSerialDevice serialDevice)
        {
            serialDevice.LedOverrides.Add(ledOverride);
            RefreshLedCountWarning();
        }
    }

    private void RemoveOverride(PresetOverride presetOverride)
    {
        if (presetOverride is LedPresetOverride ledOverride &&
            Device is MozaSerialDevice serialDevice)
        {
            serialDevice.LedOverrides.Remove(ledOverride);
            RefreshLedCountWarning();
        }
    }

    private void AddButtonOverride(PresetOverride presetOverride)
    {
        if (presetOverride is LedPresetOverride ledOverride &&
            Device is MozaSerialDevice serialDevice)
        {
            serialDevice.ButtonLedOverrides.Add(ledOverride);
            RefreshButtonLedCountWarning();
        }
    }

    private void RemoveButtonOverride(PresetOverride presetOverride)
    {
        if (presetOverride is LedPresetOverride ledOverride &&
            Device is MozaSerialDevice serialDevice)
        {
            serialDevice.ButtonLedOverrides.Remove(ledOverride);
            RefreshButtonLedCountWarning();
        }
    }

    private void OnPresetSettingsChanged()
    {
        if (Device is not MozaSerialDevice serialDevice)
        {
            return;
        }

        serialDevice.DefaultLedPresetId = PresetSettings.SelectedPresetId;
        _rpmLedEffectService.Reset(serialDevice.Id);
        SaveAndConfigure();
        RefreshLedCountWarning();
    }

    private void OnButtonPresetSettingsChanged()
    {
        if (Device is not MozaSerialDevice serialDevice)
        {
            return;
        }

        serialDevice.DefaultButtonLedPresetId = ButtonPresetSettings.SelectedPresetId;
        _rpmLedEffectService.Reset($"{serialDevice.Id}:buttons");
        SaveAndConfigure();
        RefreshButtonLedCountWarning();
    }

    private void RefreshLedCountWarning()
    {
        if (Device is not IRpmLedTelemetryDevice ledDevice)
        {
            LedCountWarning = null;
            return;
        }

        LedCountWarning = BuildLedCountWarning(ledDevice.DefaultLedPresetId, ledDevice.LedOverrides, LedCount);
    }

    private void RefreshButtonLedCountWarning()
    {
        if (Device is not MozaSerialDevice serialDevice)
        {
            ButtonLedCountWarning = null;
            return;
        }

        ButtonLedCountWarning = BuildLedCountWarning(serialDevice.DefaultButtonLedPresetId, serialDevice.ButtonLedOverrides, ButtonLedCount);
    }

    private string? BuildLedCountWarning(string? defaultPresetId, IEnumerable<LedPresetOverride> overrides, int ledCount)
    {
        var presetIds = new[] { defaultPresetId }
            .Concat(overrides.Select(static x => x.PresetId))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var mismatches = presetIds
            .Select(_presetService.GetById)
            .OfType<LedPreset>()
            .Where(preset => preset.Configuration.LedCount != ledCount)
            .Select(preset => $"'{preset.Name}' ({preset.Configuration.LedCount} LEDs)")
            .ToList();

        return mismatches.Count == 0
            ? null
            : $"Assigned presets use a different LED count: {string.Join(", ", mismatches)}. " +
              $"Frames will be resized to {ledCount} LEDs.";
    }

    private void SaveAndConfigure()
    {
        // DeviceItemViewModel.Init sets IsEnabled before InitDevice runs, which
        // raises OnDeviceSettingsChanged. Ignore that callback until the VM has
        // loaded the persisted values, otherwise the defaults overwrite them.
        if (!_isInitialized || _isInitializing || Device is not MozaSerialDevice serialDevice)
        {
            return;
        }

        serialDevice.DriveLedsWithTelemetry = DriveLedsWithTelemetry;
        serialDevice.RpmLedCount = Math.Clamp(LedCount, 1, MaxLeds);
        serialDevice.DriveButtonLedsWithTelemetry = DriveButtonLedsWithTelemetry;
        serialDevice.ButtonLedCount = Math.Clamp(ButtonLedCount, 10, MaxLeds);
        DeviceService.SaveDevice(serialDevice);
        _mozaDeviceService.ConfigureDeviceAsync(serialDevice).FireAndForgetSafe();
    }
}
