using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenGrid.ViewModels;

public partial class BassShakerPresetChannelViewModel : ViewModelBase
{
    private readonly Action<BassShakerPresetChannelViewModel, string?> _onNameChanged;
    private readonly Action<BassShakerPresetChannelViewModel> _onRemove;

    public int Index { get; }
    public string ChannelNumber => $"Channel {Index + 1}";

    [ObservableProperty]
    public partial string? Name { get; set; }

    public BassShakerPresetChannelViewModel(
        int index,
        string? name,
        Action<BassShakerPresetChannelViewModel, string?> onNameChanged,
        Action<BassShakerPresetChannelViewModel> onRemove)
    {
        Index = index;
        _onNameChanged = onNameChanged;
        _onRemove = onRemove;

        Name = name;
    }

    partial void OnNameChanged(string? value)
    {
        _onNameChanged(this, value);
    }

    [RelayCommand]
    private void Remove() => _onRemove(this);
}
