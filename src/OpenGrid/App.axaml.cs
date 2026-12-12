using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using OpenGrid.Models;
using OpenGrid.ViewModels;
using OpenGrid.Views;
using Microsoft.Extensions.DependencyInjection;
using OpenGrid.Services;
using OpenGrid.Services.Dashboard;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Devices.Moza;
using OpenGrid.Services.SessionPersist;
using OpenGrid.Services.Sound;
using OpenGrid.Services.Telemetry;

namespace OpenGrid;

public class App : Application
{
    private TrayIcon? _trayIcon;
    private ISettingsService? _settingsService;
    private IThemeService? _themeService;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainVewModel = Program.ServiceProvider.GetRequiredService<MainWindowViewModel>();
            var navigationService = Program.ServiceProvider.GetRequiredService<INavigationService>();
            _settingsService = Program.ServiceProvider.GetRequiredService<ISettingsService>();
            _settingsService.Load();
            _themeService = Program.ServiceProvider.GetRequiredService<IThemeService>();
            ApplySavedTheme();
            navigationService.Initialize(mainVewModel);
            navigationService.NavigateTo<HomeViewModel>();
            var mainWindow = new MainWindow
            {
                DataContext = mainVewModel
            };
            desktop.MainWindow = mainWindow;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Program.ActivateWindowRequested = () => ShowMainWindow(desktop);
            Launcher.Initialize(TopLevel.GetTopLevel(mainWindow)!.Launcher);

            mainWindow.Closing += MainWindowOnClosing;
            desktop.Exit += DesktopOnExit;
            
            var steamGameManager = Program.ServiceProvider.GetRequiredService<SteamGameManager>();
            steamGameManager.HandleRunningGamesAsync().FireAndForgetSafe();

            var dashboardServer = Program.ServiceProvider.GetRequiredService<DashboardHttpServer>();
            dashboardServer.Start();

            var dashboardLaunchService = Program.ServiceProvider.GetRequiredService<DashboardLauncher>();
            dashboardLaunchService.HandleTrigger(DashboardLaunchTrigger.OnAppStart);

            var bassShakerService = Program.ServiceProvider.GetRequiredService<IBassShakerService>();
            bassShakerService.InitializeAsync().FireAndForgetSafe();
            
            var mozaDeviceService = Program.ServiceProvider.GetRequiredService<IMozaDeviceService>();
            mozaDeviceService.InitializeDevicesAsync().FireAndForgetSafe();

            SetupTrayIcon(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var sessionRepository = Program.ServiceProvider.GetRequiredService<SessionRepository>();
        var steamGameManager = Program.ServiceProvider.GetRequiredService<SteamGameManager>();
        var telemetryService = Program.ServiceProvider.GetRequiredService<ITelemetryService>();
        
        using var iconStream = AssetLoader.Open(new Uri("avares://OpenGrid/Assets/icon.png"));
        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(iconStream),
            ToolTipText = "OpenGrid",
            Menu = [],
        };

        var gameItems = new Dictionary<int, TrayGameMenuItem>();
        var gameMenuItems = new List<NativeMenuItem>();

        foreach (var game in steamGameManager.GetInstalledGames().OrderBy(x => x.SteamGame.Name))
        {
            var menuItem = new NativeMenuItem();
            var entry = new TrayGameMenuItem(game, menuItem)
            {
                IsRunning = steamGameManager.IsRunning(game)
            };
            gameItems[game.SteamGame.AppId] = entry;
            menuItem.Click += (_, _) =>
                RunGameMenuActionAsync(entry, steamGameManager, RefreshGameMenuItems).FireAndForgetSafe();
            gameMenuItems.Add(menuItem);
        }

        void RefreshGameMenuItems()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(RefreshGameMenuItems);
                return;
            }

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

        steamGameManager.GameStarted += (_, game) => Dispatcher.UIThread.Post(() =>
        {
            if (gameItems.TryGetValue(game.SteamGame.AppId, out var entry))
            {
                entry.IsRunning = true;
                RefreshGameMenuItems();
            }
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
        RefreshGameMenuItems();

        var showItem = new NativeMenuItem("Show OpenGrid");
        showItem.Click += (_, _) => ShowMainWindow(desktop);

        var exitItem = new NativeMenuItem("Exit OpenGrid");
        exitItem.Click += (_, _) =>
        {
            _trayIcon?.Dispose();
            _trayIcon = null;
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
            Dispatcher.Invoke(() =>
            {
                startRecordingItem.IsEnabled = !isRecording;
                stopRecordingItem.IsEnabled = isRecording;
            });
        };

        _trayIcon.Menu.Items.Add(showItem);
        _trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
        foreach (var menuItem in gameMenuItems)
        {
            _trayIcon.Menu.Items.Add(menuItem);
        }
        if (gameMenuItems.Count > 0)
        {
            _trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
        }
        _trayIcon.Menu.Items.Add(startRecordingItem);
        _trayIcon.Menu.Items.Add(stopRecordingItem);
        _trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
        _trayIcon.Menu.Items.Add(exitItem);

        _trayIcon.Clicked += (_, _) => ShowMainWindow(desktop);
            
        if (_trayIcon != null)
        {
            TrayIcon.SetIcons(this, [_trayIcon]);
        }

        async Task RunGameMenuActionAsync(
            TrayGameMenuItem entry,
            SteamGameManager gameManager,
            Action refreshMenu)
        {
            entry.IsBusy = true;
            refreshMenu();
            try
            {
                if (entry.IsRunning)
                {
                    await gameManager.ConnectAsync(entry.Game);
                }
                else
                {
                    await gameManager.LaunchAndConnectAsync(entry.Game);
                }
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    entry.IsBusy = false;
                    entry.IsRunning = gameManager.IsRunning(entry.Game);
                    refreshMenu();
                });
            }
        }
    }

    private sealed class TrayGameMenuItem(SteamGameProcess game, NativeMenuItem menuItem)
    {
        public SteamGameProcess Game { get; } = game;
        public NativeMenuItem MenuItem { get; } = menuItem;
        public bool IsRunning { get; set; }
        public bool IsBusy { get; set; }
    }

    private void MainWindowOnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_settingsService?.MinimizeToTray == true && sender is MainWindow mainWindow)
        {
            e.Cancel = true;
            mainWindow.Hide();
        }
        else
        {
            _trayIcon?.Dispose();
        }
    }

    private void DesktopOnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        try
        {
            var dashboardServer = Program.ServiceProvider.GetService<DashboardHttpServer>();
            dashboardServer?.StopAsync().FireAndForgetSafe();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error stopping dashboard server");
        }

        try
        {
            var telemetryService = Program.ServiceProvider.GetService<ITelemetryService>();
            telemetryService?.Dispose();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error during application exit cleanup");
        }

        try
        {
            var bassShakerService = Program.ServiceProvider.GetService<IBassShakerService>();
            bassShakerService?.Dispose();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error disposing bass shaker service");
        }

        try
        {
            var rpmLedEffectService = Program.ServiceProvider.GetService<IRpmLedEffectService>();
            rpmLedEffectService?.Dispose();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error disposing LED effect service");
        }

        try
        {
            var mozaDeviceService = Program.ServiceProvider.GetService<IMozaDeviceService>();
            mozaDeviceService?.Dispose();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error disposing MOZA device service");
        }
    }

    private void ApplySavedTheme()
    {
        var themeName = _settingsService?.SelectedTheme;
        var theme = !string.IsNullOrEmpty(themeName)
            ? _themeService?.GetThemeByName(themeName)
            : null;
        theme ??= _themeService?.Themes.FirstOrDefault(t =>
            string.Equals(t.Name, "Dracula", StringComparison.OrdinalIgnoreCase));
        theme ??= _themeService?.Themes.FirstOrDefault();
        if (theme is not null)
        {
            _themeService?.ApplyTheme(theme);
        }
    }

    private static void ShowMainWindow(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (desktop.MainWindow is null)
        {
            return;
        }

        desktop.MainWindow.Show();
        desktop.MainWindow.WindowState = WindowState.Normal;
        desktop.MainWindow.Activate();
    }
}
