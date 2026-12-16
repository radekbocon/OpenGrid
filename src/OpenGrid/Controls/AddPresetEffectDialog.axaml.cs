using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DialogHostAvalonia;

namespace OpenGrid.Controls;

public partial class AddPresetEffectDialog : UserControl
{
    public string Title { get; }
    public IReadOnlyList<AddPresetEffectOption> Options { get; }
    public IReadOnlyList<string>? Result { get; private set; }

    public AddPresetEffectDialog(string title, IEnumerable<AddPresetEffectOption> options)
    {
        InitializeComponent();

        Title = title;
        Options = options.ToList();
        foreach (var option in Options)
        {
            option.PropertyChanged += OnOptionPropertyChanged;
        }

        DataContext = this;
    }

    private void OnOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddPresetEffectOption.IsSelected))
        {
            ConfirmButton.IsEnabled = Options.Any(static option => option.IsSelected);
        }
    }

    private void ConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (!Options.Any(static option => option.IsSelected))
        {
            return;
        }

        Result = Options
            .Where(static option => option.IsSelected)
            .Select(static option => option.Key)
            .ToList();
        DialogHost.Close(null);
    }

    private void CancelClick(object? sender, RoutedEventArgs e)
    {
        Result = null;
        DialogHost.Close(null);
    }
}

public sealed class AddPresetEffectOption(string key, string name, string description) : INotifyPropertyChanged
{
    private bool _isSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Description { get; } = description;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
}
