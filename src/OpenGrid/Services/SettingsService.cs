using System.Collections.Specialized;
using System.Text.Json;

namespace OpenGrid.Services;

internal record UserSettings
{
    public bool MinimizeToTray { get; set; } = true;
    public string? SelectedTheme { get; set; }
    public int RecordingRateHz { get; set; } = 30;
    public bool DriveMozaWheelLedsFromTelemetry { get; set; } = true;
    public ObservableSet<int> AutoConnectGameAppIds { get; set; } = [];
    public ObservableSet<int> AutoRecordingGameAppIds { get; set; } = [];
    public List<int> RecentlyUsedGameAppIds { get; set; } = [];
}

public sealed class SettingsService : ISettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Program.AppDataDirectory,
        "settings.json");
    
    private UserSettings _userSettings = new()
    {
        MinimizeToTray = true
    };

    public event EventHandler? SettingsChanged;

    public bool MinimizeToTray
    {
        get => _userSettings.MinimizeToTray;
        set
        {
            _userSettings.MinimizeToTray = value;
            Save();
        }
    }

    public string? SelectedTheme
    {
        get => _userSettings.SelectedTheme;
        set
        {
            _userSettings.SelectedTheme = value;
            Save();
        }
    }

    public int RecordingRateHz
    {
        get => _userSettings.RecordingRateHz;
        set
        {
            _userSettings.RecordingRateHz = value;
            Save();
        }
    }

    public ObservableSet<int> AutoConnectGameAppIds
    {
        get => _userSettings.AutoConnectGameAppIds;
        set
        {
            _userSettings.AutoConnectGameAppIds = value;
            Save();
        }
    }

    public ObservableSet<int> AutoRecordingGameAppIds
    {
        get => _userSettings.AutoRecordingGameAppIds;
        set
        {
            _userSettings.AutoRecordingGameAppIds = value;
            Save();
        }
    }

    public IReadOnlyList<int> RecentlyUsedGameAppIds => _userSettings.RecentlyUsedGameAppIds;

    public void RecordRecentlyUsedGame(int appId)
    {
        if (appId <= 0)
        {
            return;
        }

        _userSettings.RecentlyUsedGameAppIds.Remove(appId);
        _userSettings.RecentlyUsedGameAppIds.Insert(0, appId);
        Save();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (dir is not null)
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_userSettings));
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to save settings");
        }
    }

    public void Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return;
            }
            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<UserSettings>(json);
            
            _userSettings.AutoConnectGameAppIds.CollectionChanged -= OnSettingsCollectionChanged;
            _userSettings.AutoRecordingGameAppIds.CollectionChanged -= OnSettingsCollectionChanged;
            
            _userSettings = settings ?? _userSettings;
            _userSettings.RecentlyUsedGameAppIds ??= [];
            
            _userSettings.AutoConnectGameAppIds.CollectionChanged += OnSettingsCollectionChanged;
            _userSettings.AutoRecordingGameAppIds.CollectionChanged += OnSettingsCollectionChanged;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to load settings");
        }
    }

    private void OnSettingsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Save();
    }
}
