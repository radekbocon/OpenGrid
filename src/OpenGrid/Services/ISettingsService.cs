namespace OpenGrid.Services;

public interface ISettingsService
{
    bool MinimizeToTray { get; set; }
    string? SelectedTheme { get; set; }
    int RecordingRateHz { get; set; }
    ObservableSet<int> AutoConnectGameAppIds { get; }
    ObservableSet<int> AutoRecordingGameAppIds { get; }
    IReadOnlyList<int> RecentlyUsedGameAppIds { get; }
    event EventHandler? SettingsChanged;
    void RecordRecentlyUsedGame(int appId);
    void Save();
    void Load();
}
