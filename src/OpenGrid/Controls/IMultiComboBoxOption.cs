namespace OpenGrid.Controls;

public interface IMultiComboBoxOption
{
    string DisplayName { get; }
    bool IsSelected { get; set; }
}
