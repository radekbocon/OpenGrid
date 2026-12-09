using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public partial class BassShakerConfigurationViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Func<BassShakerInputSettings, Task>? _testEffect;
    private readonly bool _canTest;
    private bool _isLoading;

    public BassShakerConfiguration Configuration { get; }
    public ObservableCollection<BassShakerPresetChannelViewModel> Channels { get; } = [];
    public ObservableCollection<BassShakerChannelOption> AvailableChannels { get; } = [];
    public ObservableCollection<BassShakerInputViewModel> BassShakerInputs { get; } = [];
    public ObservableCollection<TelemetryInput> AvailableTelemetryInputs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTelemetryInput))]
    [NotifyCanExecuteChangedFor(nameof(AddBassShakerInputCommand))]
    public partial TelemetryInput? SelectedTelemetryInput { get; set; }

    [ObservableProperty]
    public partial double Volume { get; set; }

    public bool HasSelectedTelemetryInput => SelectedTelemetryInput is not null;

    public bool HasBassShakerInputs => BassShakerInputs.Count > 0;
    public bool HasChannels => Channels.Count > 0;

    public BassShakerConfigurationViewModel(
        BassShakerConfiguration configuration,
        Action onChanged,
        Func<BassShakerInputSettings, Task>? testEffect = null,
        bool canTest = false)
    {
        Configuration = configuration;
        _onChanged = onChanged;
        _testEffect = testEffect;
        _canTest = canTest;
        _isLoading = true;

        EnsureChannelDefinitions();
        RebuildChannelViewModels();
        RefreshAvailableChannels();

        foreach (var inputSettings in configuration.Inputs)
        {
            if (inputSettings is not null)
            {
                AddBassShakerInputViewModel(inputSettings);
            }
        }

        if (BassShakerInputs.Count > 0)
        {
            BassShakerInputs[0].IsExpanded = true;
        }

        Volume = configuration.Volume * 100;
        RefreshAvailableTelemetryInputs();
        _isLoading = false;
    }

    partial void OnVolumeChanged(double value)
    {
        Configuration.Volume = value / 100.0;
        if (_isLoading)
        {
            return;
        }

        _onChanged();
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTelemetryInput))]
    private void AddBassShakerInput()
    {
        if (SelectedTelemetryInput is not { } input)
        {
            return;
        }

        var settings = new BassShakerInputSettings { Input = input };
        settings.Mappings.Add(new BassShakerMapping { ChannelIndex = GetDefaultChannelIndex() });
        Configuration.Inputs.Add(settings);
        AddBassShakerInputViewModel(settings);

        SelectedTelemetryInput = null;
        RefreshAvailableTelemetryInputs();
        OnPropertyChanged(nameof(HasBassShakerInputs));
        _onChanged();
    }

    private void AddBassShakerInputViewModel(BassShakerInputSettings settings)
    {
        BassShakerInputs.Add(new BassShakerInputViewModel(
            settings,
            AvailableChannels,
            _testEffect,
            _canTest,
            OnBassShakerInputChanged,
            OnBassShakerInputRemoved));
    }

    private void EnsureChannelDefinitions()
    {
        var highestMappedChannel = Configuration.Inputs
            .Where(static input => input is not null)
            .SelectMany(static input => input.Mappings)
            .Where(static mapping => mapping is not null && mapping.ChannelIndex is >= 0)
            .Select(static mapping => mapping.ChannelIndex!.Value)
            .DefaultIfEmpty(-1)
            .Max();

        while (Configuration.Channels.Count <= highestMappedChannel)
        {
            Configuration.Channels.Add($"Channel {Configuration.Channels.Count + 1}");
        }
    }

    private void RebuildChannelViewModels()
    {
        Channels.Clear();
        for (var index = 0; index < Configuration.Channels.Count; index++)
        {
            Channels.Add(new BassShakerPresetChannelViewModel(
                index,
                Configuration.Channels[index],
                OnChannelNameChanged,
                RemoveChannel));
        }
    }

    private void RefreshAvailableChannels()
    {
        AvailableChannels.Clear();
        AvailableChannels.Add(new BassShakerChannelOption(null, "All channels"));

        for (var index = 0; index < Configuration.Channels.Count; index++)
        {
            var name = Configuration.Channels[index];
            var displayName = string.IsNullOrWhiteSpace(name)
                ? $"Channel {index + 1}"
                : name.Trim();
            AvailableChannels.Add(new BassShakerChannelOption(index, displayName));
        }

        foreach (var mapping in BassShakerInputs.SelectMany(static input => input.Mappings))
        {
            mapping.RefreshSelectedChannelOption();
        }
    }

    private void OnChannelNameChanged(BassShakerPresetChannelViewModel channel, string? value)
    {
        if ((uint)channel.Index >= (uint)Configuration.Channels.Count)
        {
            return;
        }

        Configuration.Channels[channel.Index] = value ?? string.Empty;
        RefreshAvailableChannels();
        NotifyChanged();
    }

    [RelayCommand]
    private void AddChannel()
    {
        Configuration.Channels.Add($"Channel {Configuration.Channels.Count + 1}");
        RebuildChannelViewModels();
        RefreshAvailableChannels();
        OnPropertyChanged(nameof(HasChannels));
        NotifyChanged();
    }

    private void RemoveChannel(BassShakerPresetChannelViewModel channel)
    {
        if ((uint)channel.Index >= (uint)Configuration.Channels.Count)
        {
            return;
        }

        var removedIndex = channel.Index;
        Configuration.Channels.RemoveAt(removedIndex);
        foreach (var mapping in BassShakerInputs.SelectMany(static input => input.Mappings))
        {
            if (mapping.Mapping.ChannelIndex == removedIndex)
            {
                mapping.Mapping.ChannelIndex = null;
            }
            else if (mapping.Mapping.ChannelIndex > removedIndex)
            {
                mapping.Mapping.ChannelIndex--;
            }
        }

        RebuildChannelViewModels();
        RefreshAvailableChannels();
        OnPropertyChanged(nameof(HasChannels));
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        if (!_isLoading)
        {
            _onChanged();
        }
    }

    private int? GetDefaultChannelIndex() =>
        Configuration.Channels.Count > 0 ? 0 : null;

    private void OnBassShakerInputRemoved(BassShakerInputViewModel inputViewModel)
    {
        Configuration.Inputs.Remove(inputViewModel.Settings);
        BassShakerInputs.Remove(inputViewModel);
        RefreshAvailableTelemetryInputs();
        OnPropertyChanged(nameof(HasBassShakerInputs));
        _onChanged();
    }

    private void OnBassShakerInputChanged()
    {
        _onChanged();
    }

    private void RefreshAvailableTelemetryInputs()
    {
        AvailableTelemetryInputs.Clear();
        foreach (var input in Enum.GetValues<TelemetryInput>())
        {
            AvailableTelemetryInputs.Add(input);
        }
    }
}
