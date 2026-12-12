using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OpenGrid.Models;
using OpenGrid.ViewModels;
using OpenGrid.Views;
using Microsoft.Extensions.DependencyInjection;
using OpenGrid.Services;
using OpenGrid.Services.Dashboard;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Devices.Moza;
using OpenGrid.Services.Sound;
using OpenGrid.Services.Telemetry;

namespace OpenGrid;

public class App : Application
{
    private TrayService? _trayService;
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

            _trayService = Program.ServiceProvider.GetRequiredService<TrayService>();
            _trayService.Initialize(desktop, () => ShowMainWindow(desktop));
        }

        base.OnFrameworkInitializationCompleted();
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
            _trayService?.Dispose();
        }
    }

    private void DesktopOnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        try
        {
            _trayService?.Dispose();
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
