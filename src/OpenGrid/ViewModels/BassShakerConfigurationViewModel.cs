using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

public partial class BassShakerConfigurationViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Func<BassShakerEffectSettings, Task>? _testEffect;
    private readonly bool _canTest;

    public BassShakerConfiguration Configuration { get; }
    public ObservableCollection<BassShakerPresetChannelViewModel> Channels { get; } = [];
    public ObservableCollection<BassShakerChannelOption> AvailableChannels { get; } = [];
    public ObservableCollection<BassShakerEffectViewModel> BassShakerEffects { get; } = [];

    [ObservableProperty]
    public partial double Volume { get; set; }

    public bool HasBassShakerEffects => BassShakerEffects.Count > 0;
    public bool HasChannels => Channels.Count > 0;

    public BassShakerConfigurationViewModel(
        BassShakerConfiguration configuration,
        Action onChanged,
        Func<BassShakerEffectSettings, Task>? testEffect = null,
        bool canTest = false)
    {
        Configuration = configuration;
        _onChanged = onChanged;
        _testEffect = testEffect;
        _canTest = canTest;

        EnsureChannelDefinitions();
        RebuildChannelViewModels();
        RefreshAvailableChannels();

        foreach (var inputSettings in configuration.Inputs)
        {
            AddBassShakerInputViewModel(inputSettings);
        }

        if (BassShakerEffects.Count > 0)
        {
            BassShakerEffects[0].IsExpanded = true;
        }

        Volume = configuration.Volume * 100;
    }

    partial void OnVolumeChanged(double value)
    {
        Configuration.Volume = value / 100.0;
        _onChanged();
    }

    [RelayCommand]
    private async Task AddEffectAsync()
    {
        var dialog = new AddPresetEffectDialog(
            "Add Bass Shaker Effects",
            Enum.GetValues<BassShakerEffectType>()
                .Select(static input => new AddPresetEffectOption(
                    input.ToString(),
                    input.GetDisplayName(),
                    input.GetDescription())));
        await DialogHost.Show(dialog);

        if (dialog.Result is not { Count: > 0 } selectedInputs)
        {
            return;
        }

        var addedAny = false;
        foreach (var key in selectedInputs)
        {
            if (!Enum.TryParse<BassShakerEffectType>(key, out var input) || !Enum.IsDefined(input))
            {
                continue;
            }

            var settings = new BassShakerEffectSettings { Input = input };
            settings.Mappings.Add(new BassShakerMapping { ChannelIndex = GetDefaultChannelIndex() });
            Configuration.Inputs.Add(settings);
            AddBassShakerInputViewModel(settings);
            addedAny = true;
        }

        if (!addedAny)
        {
            return;
        }

        OnPropertyChanged(nameof(HasBassShakerEffects));
        _onChanged();
    }

    private void AddBassShakerInputViewModel(BassShakerEffectSettings settings)
    {
        BassShakerEffects.Add(new BassShakerEffectViewModel(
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
            .SelectMany(static input => input.Mappings)
            .Where(static mapping => mapping.ChannelIndex is >= 0)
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

        foreach (var mapping in BassShakerEffects.SelectMany(static input => input.Mappings))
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
        foreach (var mapping in BassShakerEffects.SelectMany(static input => input.Mappings))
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
        _onChanged();
    }

    private int? GetDefaultChannelIndex() =>
        Configuration.Channels.Count > 0 ? 0 : null;

    private void OnBassShakerInputRemoved(BassShakerEffectViewModel effectViewModel)
    {
        Configuration.Inputs.Remove(effectViewModel.Settings);
        BassShakerEffects.Remove(effectViewModel);
        OnPropertyChanged(nameof(HasBassShakerEffects));
        _onChanged();
    }

    private void OnBassShakerInputChanged()
    {
        _onChanged();
    }
}
