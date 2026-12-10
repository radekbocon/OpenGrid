using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services;
using OpenGrid.Services.Database;
using OpenGrid.Services.Devices;
using OpenGrid.Services.SessionPersist;
using OpenGrid.Services.Telemetry;
using Serilog;

namespace OpenGrid.ViewModels;

public partial class HomeViewModel : ViewModelBase
{
    private readonly ITelemetryService _telemetryService;
    private readonly SteamGameManager _steamGameManager;
    private readonly ISettingsService _settingsService;
    private readonly DbMigrationService _dbMigrationService;
    private readonly SessionRepository _sessionRepository;
    private readonly INavigationService _navigationService;
    private readonly IDeviceService _deviceService;

    public ObservableCollection<GameItemViewModel> Games { get; } = [];
    public ObservableCollection<FavoriteDeviceViewModel> FavoriteDevices { get; } = [];

    public SessionInfo? LastSession
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasLastSession));
            }
        }
    }

    public bool HasLastSession => LastSession is not null;
    public bool HasFavoriteDevices => FavoriteDevices.Count > 0;

    public HomeViewModel(
        ITelemetryService telemetryService,
        SteamGameManager steamGameManager,
        ISettingsService settingsService,
        DbMigrationService dbMigrationService,
        SessionRepository sessionRepository,
        INavigationService navigationService,
        IDeviceService deviceService)
    {
        _telemetryService = telemetryService;
        _steamGameManager = steamGameManager;
        _settingsService = settingsService;
        _dbMigrationService = dbMigrationService;
        _sessionRepository = sessionRepository;
        _navigationService = navigationService;
        _deviceService = deviceService;
        IsMenuItem = true;
    }

    protected override async Task OnLoadedAsync()
    {
        _steamGameManager.GameStarted += OnSteamGameStarted;
        _steamGameManager.GameStopped += OnSteamGameStopped;
        _sessionRepository.IsRecordingChanged += SessionRepositoryOnIsRecordingChanged;
        SetInstalledGames();

        await RunDatabaseMigrationsAsync();
        await LoadLastSessionAsync();
        LoadFavoriteDevices();
        await base.OnLoadedAsync();
    }

    private void SessionRepositoryOnIsRecordingChanged(object? sender, bool isRecording)
    {
        if (!isRecording)
        {
            LoadLastSessionAsync().FireAndForgetSafe();
        }
    }

    private void LoadFavoriteDevices()
    {
        FavoriteDevices.Clear();
        foreach (var device in _deviceService.GetPersistedDevices()
                     .OrderByDescending(device => device.LastModified)
                     .Take(3)
                     .OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            FavoriteDevices.Add(new FavoriteDeviceViewModel(
                device,
                OpenDeviceDetails,
                SetFavoriteDeviceEnabled));
        }

        OnPropertyChanged(nameof(HasFavoriteDevices));
    }

    private void OpenDeviceDetails(IDevice device)
    {
        _navigationService.NavigateTo<DevicesViewModel>(device.Id);
    }

    private void SetFavoriteDeviceEnabled(IDevice device, bool isEnabled)
    {
        device.IsEnabled = isEnabled;
        _deviceService.UpdateDeviceSettings(device);
    }

    private async Task LoadLastSessionAsync()
    {
        var sessions = await _sessionRepository.LoadSessionsAsync();
        LastSession = sessions
            .Where(session => session.LapInfo.Count > 0)
            .MaxBy(session => session.StartTime);
    }

    [RelayCommand]
    private void OpenLastSession()
    {
        if (LastSession is not null)
        {
            _navigationService.NavigateTo<SessionDetailsViewModel>(LastSession);
        }
    }

    protected override Task OnUnloadedAsync()
    {
        _steamGameManager.GameStarted -= OnSteamGameStarted;
        _steamGameManager.GameStopped -= OnSteamGameStopped;
        _sessionRepository.IsRecordingChanged -= SessionRepositoryOnIsRecordingChanged;
        
        return base.OnUnloadedAsync();
    }

    private async Task RunDatabaseMigrationsAsync()
    {
        if (!_dbMigrationService.HasPendingMigrations)
        {
            await _dbMigrationService.EnsureMigratedAsync();
            return;
        }

        var dialog = new MigrationProgressDialog();
        var progress = new Progress<DbMigrationProgress>(update =>
            Dispatcher.UIThread.Post(() => dialog.ViewModel.Update(update)));

        var migrationTask = _dbMigrationService.EnsureMigratedAsync(progress);
        var migrationFinished = false;

        var dialogTask = DialogHost.Show(dialog,
            (_, args) => CloseDialogWhenFinishedAsync(
                args.Session,
                dialog,
                migrationTask,
                () => migrationFinished = true).FireAndForgetSafe(),
            (_, args) =>
            {
                // Keep the dialog modal until the migration completes, including Escape and click-away.
                if (!migrationFinished)
                {
                    args.Cancel();
                }
            });

        await dialogTask;

        try
        {
            await migrationTask;
        }
        catch (Exception e)
        {
            Log.Error(e, "Database migration failed");
        }
    }

    private static async Task CloseDialogWhenFinishedAsync(
        DialogSession session,
        MigrationProgressDialog dialog,
        Task migration,
        Action onFinished)
    {
        try
        {
            await migration;
        }
        catch (Exception e)
        {
            Log.Error(e, "Database migration failed");
            Dispatcher.UIThread.Post(() => dialog.ViewModel.Status = "Migration failed. Some data may be unavailable.");
        }
        finally
        {
            onFinished();
            Dispatcher.UIThread.Post(() => session.Close());
        }
    }

    [RelayCommand]
    private async Task ShowAllSupportedGamesAsync()
    {
        var dialog = new AllSupportedGamesDialog();
        await DialogHost.Show(dialog);
    }

    private void OnSteamGameStarted(object? sender, SteamGameProcess game)
    {
        var vm = FindGameViewModel(game);
        vm?.IsRunning = true;
    }

    private void OnSteamGameStopped(object? sender,SteamGameProcess game)
    {
        var vm = FindGameViewModel(game);
        vm?.IsRunning = false;
    }

    private GameItemViewModel? FindGameViewModel(SteamGameProcess game)
    {
        return Games.FirstOrDefault(vm => vm.Matches(game));
    }

    private void SetInstalledGames()
    {
        var games = _steamGameManager.GetInstalledGames();
        Games.Clear();
        foreach (var steamGameProcess in games)
        {
            var vm = new GameItemViewModel(_steamGameManager, _telemetryService, _settingsService);
            vm.SetGame(steamGameProcess);
            Games.Add(vm);
        }
#if DEBUG
        var debugVm = new GameItemViewModel(_steamGameManager, _telemetryService, _settingsService);
        debugVm.SetGame(new SteamGameProcess
        {
            SteamGame = SteamGame.Debug
        });
        Games.Add(debugVm);
#endif
    }

}
