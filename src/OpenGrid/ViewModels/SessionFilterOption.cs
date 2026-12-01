using CommunityToolkit.Mvvm.ComponentModel;

namespace OpenGrid.ViewModels;

public partial class SessionFilterOption(string name, string? value) : ObservableObject
{
    public string Name { get; } = name;
    public string? Value { get; } = value;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public override string ToString()
    {
        return Name;
    }
}
