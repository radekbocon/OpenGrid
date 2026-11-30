using Microsoft.Extensions.DependencyInjection;
using OpenGrid.Services;
using OpenGrid.Services.Dashboard;
using OpenGrid.Services.Database;
using OpenGrid.Services.Database.Migrations;
using OpenGrid.Services.DbMigration;
using OpenGrid.Services.Devices;
using OpenGrid.Services.Devices.Moza;
using OpenGrid.Services.SessionPersist;
using OpenGrid.Services.Sound;
using OpenGrid.Services.Telemetry;
using OpenGrid.ViewModels;

namespace OpenGrid;

public static class ServiceRegistrator
{
    public static IServiceCollection AddOpenGridServices(this IServiceCollection services)
    {
        // Register services
        services.AddSingleton<ITelemetryClient, AcTelemetryClient>();
        services.AddSingleton<ITelemetryClient, AcEvoTelemetryClient>();
        services.AddSingleton<ITelemetryClient, DebugTelemetryClient>();
        services.AddSingleton<ITelemetryClient, DirtRallyTelemetryClient>();
        services.AddSingleton<ITelemetryService, TelemetryService>();
        services.AddSingleton<SharedMemoryBridgeLauncher>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<SessionRepository>();
        services.AddSingleton<IDbMigration>(_ => new CreateSessionSchemaMigration());
        services.AddSingleton<IDbMigration>(_ => new ImportCsvSessionsMigration());
        services.AddSingleton(sp => new DbMigrationService(
            () => new DbContext(Database.CreateConnectionString(Program.AppDataDirectory)),
            sp.GetServices<IDbMigration>()));
        services.AddSingleton<SteamWatcher>();
        services.AddSingleton<SteamGameManager>();
        services.AddSingleton<IDashboardService, DashboardService>();
        services.AddSingleton<IDeviceService, DeviceService>();
        services.AddSingleton<ILedPresetService, LedPresetService>();
        services.AddSingleton<IRpmLedEffectService, RpmLedEffectService>();
        services.AddSingleton<IMozaDeviceService, MozaDeviceService>();
        services.AddSingleton<IBassShakerPresetService, BassShakerPresetService>();
        services.AddSingleton<IBassShakerService, BassShakerService>();
        services.AddSingleton<ICarConfigService, CarConfigConfigService>();
        services.AddSingleton<TelemetryWebSocketBroadcaster>();
        services.AddSingleton<DashboardHttpServer>();
        services.AddSingleton<DashboardLauncher>();

        // Register ViewModels
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<SessionsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<SessionDetailsViewModel>();
        services.AddTransient<DevicesViewModel>();
        services.AddTransient<DashboardsViewModel>();
        services.AddTransient<LapSelectionViewModel>();
        services.AddTransient<CarsViewModel>();
        services.AddTransient<BassShakerPresetsViewModel>();
        services.AddTransient<LedPresetsViewModel>();
        services.AddTransient<PresetsViewModel>();

        return services;
    }
}
