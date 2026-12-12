using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using OpenGrid.Models;
using OpenGrid.Services.SessionPersist;
using OpenGrid.Services.Telemetry;

namespace OpenGrid.Services;

public sealed class TrayService(
    ISettingsService settingsService,
    SessionRepository sessionRepository,
    SteamGameManager steamGameManager,
    ITelemetryService telemetryService) : IDisposable
{
    private TrayIcon? _trayIcon;

    public void Initialize(IClassicDesktopStyleApplicationLifetime desktop, Action showMainWindow)
    {
        if (_trayIcon is not null)
        {
            return;
        }

        using var iconStream = AssetLoader.Open(new Uri("avares://OpenGrid/Assets/icon.png"));
        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(iconStream),
            ToolTipText = "OpenGrid",
            Menu = [],
        };

        var gameItems = new Dictionary<int, TrayGameMenuItem>();
        var gameMenuItems = new List<NativeMenuItem>();
        NativeMenuItemSeparator? gameMenuSeparator = null;

        void RefreshGameMenuItems()
        {
            var currentGameAppId = telemetryService.CurrentGame?.AppId;
            var isConnecting = telemetryService.ConnectionStatus == TelemetryConnectionStatus.Connecting;
            var isGameActionRunning = gameItems.Values.Any(x => x.IsBusy);
            foreach (var (appId, entry) in gameItems)
            {
                var isConnectedToGame = currentGameAppId == appId
                                        && telemetryService.ConnectionStatus == TelemetryConnectionStatus.Connected;
                entry.MenuItem.Header = entry.Game.SteamGame.Name;
                entry.MenuItem.IsEnabled = !isGameActionRunning
                                            && !isConnecting
                                            && !isConnectedToGame;
            }
        }

        void RebuildGameMenuItems()
        {
            if (_trayIcon is null)
            {
                return;
            }

            foreach (var menuItem in gameMenuItems)
            {
                _trayIcon.Menu.Items.Remove(menuItem);
            }
            if (gameMenuSeparator is not null)
            {
                _trayIcon.Menu.Items.Remove(gameMenuSeparator);
            }

            gameItems.Clear();
            gameMenuItems.Clear();
            gameMenuSeparator = null;

            var recentGameRanks = settingsService.RecentlyUsedGameAppIds
                .Distinct()
                .Select((appId, index) => (appId, index))
                .ToDictionary(x => x.appId, x => x.index);
            var gamesToShow = steamGameManager.GetInstalledGames()
                .Where(game => recentGameRanks.ContainsKey(game.SteamGame.AppId))
                .OrderBy(game => recentGameRanks[game.SteamGame.AppId])
                .Take(5)
                .OrderBy(game => game.SteamGame.Name, StringComparer.CurrentCultureIgnoreCase);

            foreach (var game in gamesToShow)
            {
                var menuItem = new NativeMenuItem();
                var entry = new TrayGameMenuItem(game, menuItem)
                {
                    IsRunning = steamGameManager.IsRunning(game)
                };
                gameItems[game.SteamGame.AppId] = entry;
                menuItem.Click += (_, _) =>
                    RunGameMenuActionAsync(entry).FireAndForgetSafe();
                gameMenuItems.Add(menuItem);
            }

            var insertIndex = Math.Min(2, _trayIcon.Menu.Items.Count);
            foreach (var menuItem in gameMenuItems)
            {
                _trayIcon.Menu.Items.Insert(insertIndex++, menuItem);
            }
            if (gameMenuItems.Count > 0)
            {
                gameMenuSeparator = new NativeMenuItemSeparator();
                _trayIcon.Menu.Items.Insert(insertIndex, gameMenuSeparator);
            }

            RefreshGameMenuItems();
        }

        steamGameManager.GameStarted += (_, game) => Dispatcher.UIThread.Post(() =>
        {
            settingsService.RecordRecentlyUsedGame(game.SteamGame.AppId);
            RebuildGameMenuItems();
        });
        steamGameManager.GameStopped += (_, game) => Dispatcher.UIThread.Post(() =>
        {
            if (gameItems.TryGetValue(game.SteamGame.AppId, out var entry))
            {
                entry.IsRunning = false;
                RefreshGameMenuItems();
            }
        });
        telemetryService.TelemetryStatusChanged += (_, _) => Dispatcher.UIThread.Post(RefreshGameMenuItems);

        var showItem = new NativeMenuItem("Show OpenGrid");
        showItem.Click += (_, _) => showMainWindow();

        var exitItem = new NativeMenuItem("Exit OpenGrid");
        exitItem.Click += (_, _) =>
        {
            Dispose();
            desktop.Shutdown();
        };

        var startRecordingItem = new NativeMenuItem("Start Recording");
        startRecordingItem.Click += (_, _) => sessionRepository.StartRecording();
        startRecordingItem.IsEnabled = !sessionRepository.IsRecording;

        var stopRecordingItem = new NativeMenuItem("Stop Recording");
        stopRecordingItem.Click += (_, _) => sessionRepository.StopRecording();
        stopRecordingItem.IsEnabled = sessionRepository.IsRecording;

        sessionRepository.IsRecordingChanged += (_, isRecording) =>
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                startRecordingItem.IsEnabled = !isRecording;
                stopRecordingItem.IsEnabled = isRecording;
            });
        };

        _trayIcon.Menu.Items.Add(showItem);
        _trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
        RebuildGameMenuItems();
        _trayIcon.Menu.Items.Add(startRecordingItem);
        _trayIcon.Menu.Items.Add(stopRecordingItem);
        _trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
        _trayIcon.Menu.Items.Add(exitItem);

        _trayIcon.Clicked += (_, _) => showMainWindow();
        TrayIcon.SetIcons(Application.Current!, [_trayIcon]);

        async Task RunGameMenuActionAsync(TrayGameMenuItem entry)
        {
            entry.IsBusy = true;
            RefreshGameMenuItems();
            try
            {
                if (entry.IsRunning)
                {
                    await steamGameManager.ConnectAsync(entry.Game);
                }
                else
                {
                    await steamGameManager.LaunchAndConnectAsync(entry.Game);
                }
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    entry.IsBusy = false;
                    entry.IsRunning = steamGameManager.IsRunning(entry.Game);
                    RefreshGameMenuItems();
                });
            }
        }
    }

    public void Dispose()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    private sealed class TrayGameMenuItem(SteamGameProcess game, NativeMenuItem menuItem)
    {
        public SteamGameProcess Game { get; } = game;
        public NativeMenuItem MenuItem { get; } = menuItem;
        public bool IsRunning { get; set; }
        public bool IsBusy { get; set; }
    }
}
