using OpenGrid.Models;
using OpenGrid.Services.Sound;

namespace OpenGrid.ViewModels;

public sealed class BassShakerPresetItemViewModel : PresetItemViewModel<BassShakerPreset>
{
    public BassShakerPresetItemViewModel(
        BassShakerPreset preset,
        IBassShakerPresetService presetService,
        Action<PresetItemViewModel<BassShakerPreset>> duplicate,
        Func<PresetItemViewModel<BassShakerPreset>, Task> remove)
        : base(
            preset,
            presetService.Save,
            static x => x.Name,
            static (x, name) => x.Name = name,
            static x =>
            {
                var effects = x.Configuration.Inputs.Count;
                var channels = x.Configuration.Channels.Count;
                return $"{effects} {(effects == 1 ? "effect" : "effects")} · " +
                       $"{channels} {(channels == 1 ? "channel" : "channels")}";
            },
            duplicate,
            remove)
    {
    }
}
