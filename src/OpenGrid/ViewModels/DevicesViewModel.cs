using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;
using OpenGrid.Models;
using OpenGrid.Services;
using OpenGrid.Services.Dashboard;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Devices.Moza;
using OpenGrid.Services.Sound;

namespace OpenGrid.ViewModels;

public partial class DevicesViewModel : ViewModelBase
{
    private readonly IDeviceService _deviceService;
    private readonly IMozaDeviceService _mozaDeviceService;
    private readonly IDashboardService _dashboardService;
    private readonly DashboardLauncher _dashboardLauncher;
    private readonly IBassShakerService _bassShakerService;
    private readonly IBassShakerPresetService _bassShakerPresetService;
    private readonly ILedPresetService _ledPresetService;
    private readonly IRpmLedEffectService _rpmLedEffectService;
    private readonly ICarConfigService _carConfigService;
    private bool _isStatusSubscribed;
    private string? _requestedDeviceId;

    public ObservableCollection<DeviceItemViewModel> Devices { get; }

    public bool HasDevices => Devices.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceSelected))]
    [NotifyPropertyChangedFor(nameof(HasDevices))]
    public partial DeviceItemViewModel? SelectedDevice { get; set; }

    public bool IsDeviceSelected => SelectedDevice is not null;

    public DevicesViewModel(
        IDeviceService deviceService,
        IMozaDeviceService mozaDeviceService,
        IDashboardService dashboardService,
        DashboardLauncher dashboardLauncher,
        IBassShakerService bassShakerService,
        IBassShakerPresetService bassShakerPresetService,
        ILedPresetService ledPresetService,
        IRpmLedEffectService rpmLedEffectService,
        ICarConfigService carConfigService)
    {
        _deviceService = deviceService;
        _mozaDeviceService = mozaDeviceService;
        _dashboardService = dashboardService;
        _dashboardLauncher = dashboardLauncher;
        _bassShakerService = bassShakerService;
        _bassShakerPresetService = bassShakerPresetService;
        _ledPresetService = ledPresetService;
        _rpmLedEffectService = rpmLedEffectService;
        _carConfigService = carConfigService;
        IsMenuItem = true;
        Devices = [];
    }

    public override void SetParameters(params object[] parameters)
    {
        _requestedDeviceId = parameters.FirstOrDefault() as string;
    }

    protected override Task OnLoadedAsync()
    {
        if (!_isStatusSubscribed)
        {
            _mozaDeviceService.StatusChanged += OnMozaStatusChanged;
            _isStatusSubscribed = true;
        }

        Devices.Clear();
        var devices = _deviceService.GetPersistedDevices();
        foreach (var device in devices)
        {
            Devices.Add(CreateDeviceItem(device));
        }
        OnPropertyChanged(nameof(HasDevices));
        SelectedDevice = Devices.FirstOrDefault(device => device.Device?.Id == _requestedDeviceId)
                         ?? Devices.FirstOrDefault();
        _requestedDeviceId = null;
        return base.OnLoadedAsync();
    }

    protected override Task OnUnloadedAsync()
    {
        if (_isStatusSubscribed)
        {
            _mozaDeviceService.StatusChanged -= OnMozaStatusChanged;
            _isStatusSubscribed = false;
        }

        return base.OnUnloadedAsync();
    }

    [RelayCommand]
    private async Task AddDeviceAsync()
    {
        var available = _deviceService.ScanForDevices();

        var dialog = new AddDeviceDialog(available.ToList());
        await DialogHost.Show(dialog);

        if (dialog.SelectedDevice is { } device)
        {
            _deviceService.AddDevice(device);
            var deviceItem = CreateDeviceItem(device);
            Devices.Add(deviceItem);
            SelectedDevice = deviceItem;
            OnPropertyChanged(nameof(IsDeviceSelected));
            OnPropertyChanged(nameof(HasDevices));
        }
    }

    [RelayCommand]
    private void DeviceSelected(DeviceItemViewModel? device)
    {
        SelectedDevice = device;
    }

    private DeviceItemViewModel CreateDeviceItem(IDevice device)
    {
        DeviceItemViewModel deviceItem = device.DeviceType switch
        {
            DeviceType.Display => new DisplayDeviceItemViewModel(
                _deviceService,
                _dashboardService,
                _dashboardLauncher,
                _carConfigService,
                OnRemove),
            DeviceType.MozaSerial => new MozaDeviceItemViewModel(
                _deviceService,
                _mozaDeviceService,
                _ledPresetService,
                _rpmLedEffectService,
                _carConfigService,
                OnRemove),
            DeviceType.Sound => new SoundDeviceItemViewModel(_deviceService, _bassShakerService, _bassShakerPresetService, _carConfigService, OnRemove),
            _ => throw new ArgumentOutOfRangeException(nameof(device.DeviceType), device.DeviceType, "Unsupported device type"),
        };
        deviceItem.Init(device);
        return deviceItem;
    }

    private void OnRemove(DeviceItemViewModel item)
    {
        if (item.Device is SoundDevice soundDevice)
        {
            _bassShakerService.RemoveDevice(soundDevice.Id);
        }
        else if (item.Device is MozaSerialDevice mozaDevice)
        {
            _mozaDeviceService.RemoveDevice(mozaDevice.Id);
        }

        Devices.Remove(item);
        SelectedDevice = Devices.FirstOrDefault();
        OnPropertyChanged(nameof(IsDeviceSelected));
        OnPropertyChanged(nameof(HasDevices));
    }

    private void OnMozaStatusChanged(object? sender, string deviceId)
    {
        // Serial I/O runs on worker threads, so the status callback does too.
        // ObservableCollection and bound properties must only change on the UI
        // thread.
        Dispatcher.UIThread.Post(() =>
        {
            var item = Devices.FirstOrDefault(x => x.Device?.Id == deviceId);
            if (item?.Device is null)
            {
                return;
            }

            item.Status = item.Device.Status;
        });
    }
}
