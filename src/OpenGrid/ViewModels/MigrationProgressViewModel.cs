using CommunityToolkit.Mvvm.ComponentModel;
using OpenGrid.Services.Database;

namespace OpenGrid.ViewModels;

public partial class MigrationProgressViewModel : ObservableObject
{
    [ObservableProperty]
    private double progress;

    [ObservableProperty]
    private string description = "Preparing database";

    [ObservableProperty]
    private string status = "Preparing...";

    public void Update(DbMigrationProgress value)
    {
        Progress = Math.Clamp(value.Fraction * 100, 0, 100);
        Status = value.Message;
        if (!string.IsNullOrEmpty(value.Description))
        {
            Description = value.Description;
        }
    }
}
