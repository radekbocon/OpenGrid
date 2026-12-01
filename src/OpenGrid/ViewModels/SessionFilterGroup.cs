using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenGrid.ViewModels;

public partial class SessionFilterGroup : ObservableObject
{
    private readonly string _allLabel;
    private bool _isUpdatingOptions;

    public SessionFilterGroup(string label, string allLabel)
    {
        Label = label;
        _allLabel = allLabel;
    }

    public string Label { get; }
    public ObservableCollection<SessionFilterOption> Options { get; } = [];

    public string Summary => BuildSummary();

    public HashSet<string> SelectedValues =>
        Options
            .Where(option => option.IsSelected)
            .Select(option => option.Value)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? SelectionChanged;

    public void SetOptions(IEnumerable<string?> values, IEnumerable<string> selectedValues)
    {
        var selected = selectedValues.ToHashSet(StringComparer.OrdinalIgnoreCase);

        _isUpdatingOptions = true;

        foreach (var option in Options)
        {
            option.PropertyChanged -= OptionOnPropertyChanged;
        }

        Options.Clear();

        foreach (var value in values
                     .OfType<string>()
                     .Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.CurrentCultureIgnoreCase)
                     .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase))
        {
            var option = new SessionFilterOption(value, value)
            {
                IsSelected = selected.Contains(value)
            };
            option.PropertyChanged += OptionOnPropertyChanged;
            Options.Add(option);
        }

        _isUpdatingOptions = false;
        OnPropertyChanged(nameof(Summary));
    }

    [RelayCommand]
    private void Clear()
    {
        Reset(notify: true);
    }

    public void Reset(bool notify = true)
    {
        if (Options.All(option => !option.IsSelected))
        {
            return;
        }

        _isUpdatingOptions = true;

        foreach (var option in Options)
        {
            option.IsSelected = false;
        }

        _isUpdatingOptions = false;
        OnPropertyChanged(nameof(Summary));
        if (notify)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OptionOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isUpdatingOptions || e.PropertyName != nameof(SessionFilterOption.IsSelected))
        {
            return;
        }

        OnPropertyChanged(nameof(Summary));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private string BuildSummary()
    {
        var selected = Options
            .Where(option => option.IsSelected)
            .Select(option => option.Name)
            .ToList();

        return selected.Count switch
        {
            0 => _allLabel,
            <= 3 => string.Join(", ", selected),
            _ => $"{selected.Count} selected"
        };
    }
}
