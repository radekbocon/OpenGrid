using Avalonia.Controls;
using OpenGrid.ViewModels;

namespace OpenGrid.Controls;

public partial class MigrationProgressDialog : UserControl
{
    public MigrationProgressViewModel ViewModel { get; } = new();

    public MigrationProgressDialog()
    {
        DataContext = ViewModel;
        InitializeComponent();
    }
}
