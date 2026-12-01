using CommunityToolkit.Mvvm.ComponentModel;
using OpenGrid.Controls;

namespace OpenGrid.ViewModels;

public partial class SessionFilterOption(string name, string? value) : ObservableObject, IMultiComboBoxOption
{
    public string Name { get; } = name;
    public string DisplayName => Name;
    public string? Value { get; } = value;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public override string ToString()
    {
        return Name;
    }
}
