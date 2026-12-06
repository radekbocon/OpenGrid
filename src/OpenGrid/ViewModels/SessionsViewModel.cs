using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogHostAvalonia;
using OpenGrid.Controls;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services;
using OpenGrid.Services.SessionPersist;

namespace OpenGrid.ViewModels;

public partial class SessionsViewModel : ViewModelBase
{
    private const string UnknownTrackName = "Unknown track";
    private const string UnknownCarName = "Unknown car";

    private readonly SessionRepository _sessionRepository;
    private readonly INavigationService _navigationService;
    private List<SessionInfo> _allSessions = [];

    public bool CanStartRecording => !IsRecording;
    public bool CanStopRecording => IsRecording;

    public ObservableCollection<SessionInfo> Sessions { get; private set; } = [];
    public ObservableCollection<LapRecordItem> LapRecords { get; private set; } = [];
    public bool HasNoLapRecords => LapRecords.Count == 0;

    public SessionFilterGroup GameFilter { get; } = new("Game", "All games");
    public SessionFilterGroup TrackFilter { get; } = new("Track", "All tracks");
    public SessionFilterGroup CarFilter { get; } = new("Car", "All cars");
    public ObservableCollection<SessionFilterGroup> FilterGroups { get; } = [];

    public bool HasMultipleLapSessions => _allSessions.Any(s => s.LapInfo.Count > 0);
    public bool CanCompareLaps => HasMultipleLapSessions;

    public bool HasActiveFilters =>
        GameFilter.SelectedValues.Count > 0 ||
        TrackFilter.SelectedValues.Count > 0 ||
        CarFilter.SelectedValues.Count > 0;

    public bool IsRecording => _sessionRepository.IsRecording;

    public SessionsViewModel(SessionRepository sessionRepository, INavigationService navigationService)
    {
        _sessionRepository = sessionRepository;
        _navigationService = navigationService;
        IsMenuItem = true;

        FilterGroups.Add(GameFilter);
        FilterGroups.Add(TrackFilter);
        FilterGroups.Add(CarFilter);

        GameFilter.SelectionChanged += FilterOnSelectionChanged;
        TrackFilter.SelectionChanged += FilterOnSelectionChanged;
        CarFilter.SelectionChanged += FilterOnSelectionChanged;
    }

    private void SessionRepositoryOnIsRecordingChanged(object? sender, bool e)
    {
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(CanStartRecording));
        OnPropertyChanged(nameof(CanStopRecording));
        
        // Reload sessions when recording stops
        if (!IsRecording)
        {
            GetSessionsAsync().FireAndForgetSafe();
        }
    }

    protected override async Task OnLoadedAsync()
    {
        _sessionRepository.IsRecordingChanged += SessionRepositoryOnIsRecordingChanged;
        await GetSessionsAsync();
        
        await base.OnLoadedAsync();
    }
    
    protected override Task OnUnloadedAsync()
    {
        _sessionRepository.IsRecordingChanged -= SessionRepositoryOnIsRecordingChanged;
        
        return base.OnUnloadedAsync();
    }
    
    private async Task GetSessionsAsync()
    {
        _allSessions = await _sessionRepository.LoadSessionsAsync();
        RefreshFilterOptions();
        ApplyFilters();
        OnPropertyChanged(nameof(HasMultipleLapSessions));
        OnPropertyChanged(nameof(CanCompareLaps));
    }

    private void RefreshFilterOptions()
    {
        var selectedGames = GameFilter.SelectedValues;
        var selectedTracks = TrackFilter.SelectedValues;
        var selectedCars = CarFilter.SelectedValues;

        GameFilter.SetOptions(_allSessions.Select(s => s.Game.Name), selectedGames);
        TrackFilter.SetOptions(
            _allSessions.Select(s => s.Track?.Name ?? UnknownTrackName),
            selectedTracks);
        CarFilter.SetOptions(
            _allSessions.Select(s => s.Car?.Name ?? UnknownCarName),
            selectedCars);
    }

    private void FilterOnSelectionChanged(object? sender, EventArgs e)
    {
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var selectedGames = GameFilter.SelectedValues;
        var selectedTracks = TrackFilter.SelectedValues;
        var selectedCars = CarFilter.SelectedValues;

        var filteredSessions = _allSessions.Where(session =>
            MatchesFilter(selectedGames, session.Game.Name) &&
            MatchesFilter(selectedTracks, session.Track?.Name ?? UnknownTrackName) &&
            MatchesFilter(selectedCars, session.Car?.Name ?? UnknownCarName));

        var sessionInfos = filteredSessions.ToList();
        Sessions = new ObservableCollection<SessionInfo>(sessionInfos);
        OnPropertyChanged(nameof(Sessions));

        LapRecords = new ObservableCollection<LapRecordItem>(sessionInfos
            .SelectMany(session => session.LapInfo
                .Where(lap => lap.IsValid && lap.Time > TimeSpan.Zero)
                .Select(lap => new { Session = session, Lap = lap }))
            .GroupBy(item => new
            {
                GameId = item.Session.Game.AppId,
                Car = item.Session.Car?.Name ?? UnknownCarName,
                Track = item.Session.Track?.Name ?? UnknownTrackName
            })
            .Select(group => group
                .OrderBy(item => item.Lap.Time)
                .ThenByDescending(item => item.Session.StartTime)
                .First())
            .OrderBy(item => item.Session.Game.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Session.Track?.Name ?? UnknownTrackName, StringComparer.Ordinal)
            .ThenBy(item => item.Session.Car?.Name ?? UnknownCarName, StringComparer.Ordinal)
            .Select(item => new LapRecordItem(
                item.Session,
                item.Lap)));
        OnPropertyChanged(nameof(LapRecords));
        OnPropertyChanged(nameof(HasNoLapRecords));
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    [RelayCommand]
    private void ClearAllFilters()
    {
        GameFilter.Reset(notify: false);
        TrackFilter.Reset(notify: false);
        CarFilter.Reset(notify: false);
        ApplyFilters();
    }

    private static bool MatchesFilter(HashSet<string> selectedValues, string value)
    {
        return selectedValues.Count == 0 || selectedValues.Contains(value);
    }

    [RelayCommand]
    private void StartSession()
    {
        _sessionRepository.StartRecording();
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(CanStartRecording));
        OnPropertyChanged(nameof(CanStopRecording));
    }

    [RelayCommand]
    private void StopSession()
    {
        _sessionRepository.StopRecording();
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(CanStartRecording));
        OnPropertyChanged(nameof(CanStopRecording));
    }

    [RelayCommand]
    private void SessionSelected(SessionInfo session)
    {
        _navigationService.NavigateTo<SessionDetailsViewModel>(session);
    }

    [RelayCommand]
    private void OpenLapRecord(SelectionChangedEventArgs selectionChanged)
    {
        if (selectionChanged.AddedItems.OfType<LapRecordItem>().FirstOrDefault() is { } lapRecord)
        {
            _navigationService.NavigateTo<SessionDetailsViewModel>(lapRecord.Session);
        }
    }

    [RelayCommand]
    private void OpenLapComparison()
    {
        var viewModel = new LapSelectionViewModel(_sessionRepository, _navigationService);
        var dialog = new LapSelectionDialog { DataContext = viewModel };
        DialogHost.Show(dialog);
    }

    [RelayCommand]
    private async Task DeleteSessionAsync(SessionInfo session)
    {
        var confirmDialog = new ConfirmDialog("Are you sure you want to delete this session?");
        await DialogHost.Show(confirmDialog);

        if (confirmDialog.Result)
        {
            await Task.Run(() => _sessionRepository.DeleteSession(session.Id));
            _allSessions.Remove(session);
            RefreshFilterOptions();
            ApplyFilters();
            OnPropertyChanged(nameof(HasMultipleLapSessions));
            OnPropertyChanged(nameof(CanCompareLaps));
        }
    }
}
