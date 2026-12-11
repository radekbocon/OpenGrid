using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;

namespace OpenGrid.ViewModels;

/// <summary>
/// Shared preset list/editor flow. Type-specific pages only provide the
/// persistence hooks and the editor view model.
/// </summary>
public abstract partial class PresetListViewModel<TPreset> : ViewModelBase where TPreset : class
{
    private bool _isInitialized;
    private Task? _initializationTask;

    public ObservableCollection<PresetItemViewModel<TPreset>> Presets { get; private set; } = [];

    public bool HasPresets => Presets.Count > 0;
    public bool IsEmpty => !IsLoading && !HasPresets;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPresetSelected))]
    public partial PresetItemViewModel<TPreset>? SelectedPreset { get; set; }
    [ObservableProperty]
    public partial object? Editor { get; set; }

    public bool IsPresetSelected => SelectedPreset is not null;

    protected abstract IReadOnlyList<TPreset> GetPresets();
    protected abstract TPreset CreatePreset(string name, TPreset? copyFrom);
    protected abstract void SavePreset(TPreset preset);
    protected abstract void RemovePreset(TPreset preset);
    protected abstract string GetPresetName(TPreset preset);
    protected abstract void SetPresetName(TPreset preset, string name);
    protected abstract string GetPresetSummary(TPreset preset);
    protected abstract object? CreateEditor(TPreset preset);

    protected abstract PresetItemViewModel<TPreset> CreateItem(
        TPreset preset,
        Action<PresetItemViewModel<TPreset>> duplicate,
        Func<PresetItemViewModel<TPreset>, Task> remove);

    protected override async Task OnLoadedAsync()
    {
        await base.OnLoadedAsync();
        await (_initializationTask ??= InitializePresetsAsync());
    }

    private async Task InitializePresetsAsync()
    {
        if (_isInitialized)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var presets = GetPresets().ToArray();
            var items = await Task.Run(() =>
                presets
                    .OrderBy(GetPresetName, StringComparer.OrdinalIgnoreCase)
                    .Select(preset => CreateItem(preset, DuplicatePreset, RemovePresetAsync))
                    .ToList());

            Presets = new ObservableCollection<PresetItemViewModel<TPreset>>(items);
            OnPropertyChanged(nameof(Presets));
            OnPropertyChanged(nameof(HasPresets));
            OnPropertyChanged(nameof(IsEmpty));
            SelectedPreset = Presets.FirstOrDefault();
            _isInitialized = true;
        }
        catch
        {
            _initializationTask = null;
            throw;
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedPresetChanged(PresetItemViewModel<TPreset>? value)
    {
        if (value is null)
        {
            Editor = null;
            return;
        }

        Editor = null;
        CreateEditorAsync(value).FireAndForgetSafe();
    }

    private async Task CreateEditorAsync(PresetItemViewModel<TPreset> selected)
    {
        var editor = await Task.Run(() => CreateEditor(selected.Preset));
        if (SelectedPreset == selected)
        {
            Editor = editor;
        }
    }

    [RelayCommand]
    private void AddPreset()
    {
        AddAndSelect(CreatePreset(GetUniqueName("New Preset"), null));
    }

    private void DuplicatePreset(PresetItemViewModel<TPreset> selected)
    {
        AddAndSelect(CreatePreset(
            GetUniqueName($"{GetPresetName(selected.Preset)} Copy"),
            selected.Preset));
    }

    private async Task RemovePresetAsync(PresetItemViewModel<TPreset> item)
    {
        var confirmDialog = new ConfirmDialog($"Delete preset '{GetPresetName(item.Preset)}'?");
        await DialogHost.Show(confirmDialog);

        if (!confirmDialog.Result)
        {
            return;
        }

        var index = Presets.IndexOf(item);
        RemovePreset(item.Preset);
        Presets.Remove(item);

        OnPropertyChanged(nameof(HasPresets));
        SelectedPreset = Presets.Count == 0
            ? null
            : Presets[Math.Clamp(index, 0, Presets.Count - 1)];
    }

    protected void OnEditorChanged()
    {
        if (SelectedPreset is not { } selected)
        {
            return;
        }

        SavePreset(selected.Preset);
        selected.RefreshSummary();
    }

    private void AddAndSelect(TPreset preset)
    {
        var item = CreateItem(preset, DuplicatePreset, RemovePresetAsync);
        Presets.Add(item);
        OnPropertyChanged(nameof(HasPresets));
        SelectedPreset = item;
    }

    private string GetUniqueName(string baseName)
    {
        if (!GetPresets().Any(x =>
                string.Equals(GetPresetName(x), baseName, StringComparison.OrdinalIgnoreCase)))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName} {suffix}";
            if (!GetPresets().Any(x =>
                    string.Equals(GetPresetName(x), candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }
    }
}
