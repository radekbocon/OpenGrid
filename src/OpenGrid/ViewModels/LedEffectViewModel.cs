using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

/// <summary>
/// Shared shell for an LED effect: name, enable toggle and remove action.
/// </summary>
public abstract partial class LedEffectViewModel : ViewModelBase
{
    private readonly Action _onChanged;
    private readonly Action<LedEffectViewModel> _onRemove;
    private bool _isLoading = true;

    public LedEffect Effect { get; }
    public LedEffectType EffectType => Effect.Type;
    public string EffectName => Effect.Type.GetDisplayName();

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    protected LedEffectViewModel(
        LedEffect effect,
        Action onChanged,
        Action<LedEffectViewModel> onRemove)
    {
        Effect = effect;
        _onChanged = onChanged;
        _onRemove = onRemove;
        IsEnabled = effect.IsEnabled;
    }

    protected void CompleteInitialization() => _isLoading = false;

    protected void NotifyChanged()
    {
        if (!_isLoading)
        {
            _onChanged();
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        Effect.IsEnabled = value;
        NotifyChanged();
    }

    public virtual void Resize(int ledCount)
    {
    }

    [RelayCommand]
    private async Task RemoveAsync()
    {
        var confirmDialog = new ConfirmDialog("Remove this effect?");
        await DialogHost.Show(confirmDialog);

        if (!confirmDialog.Result)
        {
            return;
        }

        _onRemove(this);
    }
}
