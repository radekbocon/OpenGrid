using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public partial class BassShakerMappingViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Action<BassShakerMappingViewModel> _onRemove;
    private bool _isLoading;

    public ObservableCollection<BassShakerChannelOption> AvailableChannels { get; }

    public BassShakerMapping Mapping { get; }
    public bool UsesWheelSelection { get; }

    [ObservableProperty]
    public partial BassShakerChannelOption? SelectedChannelOption { get; set; }

    [ObservableProperty]
    public partial bool IsFrontLeftSelected { get; set; }

    [ObservableProperty]
    public partial bool IsFrontRightSelected { get; set; }

    [ObservableProperty]
    public partial bool IsRearLeftSelected { get; set; }

    [ObservableProperty]
    public partial bool IsRearRightSelected { get; set; }

    public BassShakerMappingViewModel(
        BassShakerMapping mapping,
        bool usesWheelSelection,
        ObservableCollection<BassShakerChannelOption> availableChannels,
        Action onChanged,
        Action<BassShakerMappingViewModel> onRemove)
    {
        Mapping = mapping;
        UsesWheelSelection = usesWheelSelection;
        AvailableChannels = availableChannels;
        _onChanged = onChanged;
        _onRemove = onRemove;

        _isLoading = true;
        SelectedChannelOption = availableChannels.FirstOrDefault(option => option.ChannelIndex == mapping.ChannelIndex);
        IsFrontLeftSelected = mapping.Wheels.Includes(WheelSelection.FrontLeft);
        IsFrontRightSelected = mapping.Wheels.Includes(WheelSelection.FrontRight);
        IsRearLeftSelected = mapping.Wheels.Includes(WheelSelection.RearLeft);
        IsRearRightSelected = mapping.Wheels.Includes(WheelSelection.RearRight);
        _isLoading = false;
    }

    public void RefreshSelectedChannelOption()
    {
        _isLoading = true;
        try
        {
            SelectedChannelOption = null;
            SelectedChannelOption = AvailableChannels.FirstOrDefault(
                option => option.ChannelIndex == Mapping.ChannelIndex);
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnSelectedChannelOptionChanged(BassShakerChannelOption? value)
    {
        if (value is null)
        {
            return;
        }

        Mapping.ChannelIndex = value.ChannelIndex;
        NotifyChanged();
    }

    partial void OnIsFrontLeftSelectedChanged(bool value) => SetWheel(WheelSelection.FrontLeft, value);

    partial void OnIsFrontRightSelectedChanged(bool value) => SetWheel(WheelSelection.FrontRight, value);

    partial void OnIsRearLeftSelectedChanged(bool value) => SetWheel(WheelSelection.RearLeft, value);

    partial void OnIsRearRightSelectedChanged(bool value) => SetWheel(WheelSelection.RearRight, value);

    private void SetWheel(WheelSelection wheel, bool selected)
    {
        Mapping.Wheels = selected ? Mapping.Wheels | wheel : Mapping.Wheels & ~wheel;
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        if (!_isLoading)
        {
            _onChanged();
        }
    }

    [RelayCommand]
    private void Remove()
    {
        _onRemove(this);
    }
}
