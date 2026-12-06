using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public partial class FavoriteDeviceViewModel : ObservableObject
{
    private readonly Action<IDevice> _openDetails;
    private readonly Action<IDevice, bool> _setEnabled;
    private bool _isEnabled;

    public IDevice Device { get; }
    public string Name => Device.Name;
    public string Status => Device.Status.ToString();
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                _setEnabled(Device, value);
            }
        }
    }

    public FavoriteDeviceViewModel(
        IDevice device,
        Action<IDevice> openDetails,
        Action<IDevice, bool> setEnabled)
    {
        Device = device;
        _isEnabled = device.IsEnabled;
        _openDetails = openDetails;
        _setEnabled = setEnabled;
    }

    [RelayCommand]
    private void OpenDetails()
    {
        _openDetails(Device);
    }
}
