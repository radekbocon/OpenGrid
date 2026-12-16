using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenGrid.ViewModels;

public partial class SoundDeviceOutputChannelViewModel : ViewModelBase
{
    private readonly Func<int, Task> _testChannel;

    public int Index { get; }
    public string Label => $"Channel {Index + 1}";

    [ObservableProperty]
    public partial bool IsTesting { get; set; }

    public SoundDeviceOutputChannelViewModel(int index, Func<int, Task> testChannel)
    {
        Index = index;
        _testChannel = testChannel;
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        if (IsTesting)
        {
            return;
        }

        IsTesting = true;
        try
        {
            await _testChannel(Index);
        }
        finally
        {
            IsTesting = false;
        }
    }
}
