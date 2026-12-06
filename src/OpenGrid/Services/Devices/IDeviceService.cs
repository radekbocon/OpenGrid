using OpenGrid.Models;

namespace OpenGrid.Services.Devices;

public interface IDeviceService
{
    event Action<IDevice>? DeviceSettingsChanged;

    IReadOnlyList<IDevice> GetPersistedDevices();
    IReadOnlyList<IDevice> ScanForDevices();
    void AddDevice(IDevice device);
    void SaveDevice(IDevice device);
    void UpdateDeviceSettings(IDevice device);
    void RemoveDevice(IDevice device);
}
