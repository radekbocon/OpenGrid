using Serilog;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Telemetry;

namespace OpenGrid.Services.SessionPersist;

public class SessionRepository
{
    private const float MinLapDistance = 100f;
    private static readonly TimeSpan MinLapTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(15);
    private static readonly string TelemetryFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OpenGrid", "Telemetry");

    private readonly ITelemetryService _telemetryService;
    private readonly ISettingsService _settingsService;
    private readonly SessionDatabase _db;
    private readonly object _sessionGate = new();

    private DateTime _lastRecordTimestamp;
    private DateTime _lastFlushTime;
    private int _persistedSampleCount;
    private TelemetryRecord? _lastReceived;

    private TimeSpan RecordInterval => TimeSpan.FromMilliseconds(1000.0 / _settingsService.RecordingRateHz);

    public SessionDetails? CurrentSession { get; private set; }

    public bool IsRecording
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            IsRecordingChanged?.Invoke(this, value);
        }
    }

    public event EventHandler<bool>? IsRecordingChanged;

    public SessionRepository(ITelemetryService telemetryService, ISettingsService settingsService)
    {
        _db = new SessionDatabase(Program.AppDataDirectory);
        _telemetryService = telemetryService;
        _settingsService = settingsService;
        _telemetryService.TelemetryStatusChanged += TelemetryServiceOnTelemetryStatusChanged;
    }

    public async Task<List<SessionInfo>> LoadSessionsAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                return _db.LoadSessions();
            }
            catch (Exception e)
            {
                Log.Error(e, "Failed to load sessions from database");
                return [];
            }
        });
    }

    public async Task<SessionDetails> LoadSessionDetailsAsync(SessionInfo session)
    {
        return await Task.Run(() => _db.LoadSessionDetails(session));
    }

    public SessionDetails LoadSessionDetails(SessionInfo session)
    {
        return _db.LoadSessionDetails(session);
    }

    private void TelemetryServiceOnTelemetryStatusChanged(object? sender, TelemetryConnectionStatus e)
    {
        if (IsRecording && e == TelemetryConnectionStatus.Disconnected)
        {
            StopRecording();
        }
    }

    public void StartRecording()
    {
        if (IsRecording)
        {
            return;
        }

        IsRecording = true;
        _telemetryService.TelemetryReceived += TelemetryServiceOnTelemetryReceived;
    }

    public void StopRecording()
    {
        try
        {
            _telemetryService.TelemetryReceived -= TelemetryServiceOnTelemetryReceived;

            lock (_sessionGate)
            {
                if (CurrentSession is not null)
                {
                    FinalizeCurrentSession();
                    CurrentSession = null;
                }
            }
        }
        finally
        {
            IsRecording = false;
        }
    }

    private void TelemetryServiceOnTelemetryReceived(object? sender, TelemetryEventArgs e)
    {
        try
        {
            ProcessTelemetry(e);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Error processing telemetry");
        }
    }

    private void ProcessTelemetry(TelemetryEventArgs e)
    {
        lock (_sessionGate)
        {
            if (CurrentSession is null)
            {
                StartNewSession(e);
                return;
            }

            if (IsNewSession(e.Telemetry))
            {
                FinalizeCurrentSession();
                StartNewSession(e);
                return;
            }

            var now = e.Telemetry.Timestamp;

            // Make sure last record of the lap is not skipped 
            if (_lastReceived != null && e.Telemetry.CurrentLap != _lastReceived.CurrentLap)
            {
                CurrentSession.AddRecord(_lastReceived);
                CurrentSession.AddRecord(e.Telemetry);
                _lastRecordTimestamp = now;
                _lastReceived = null;
                FlushPendingSamplesIfDue(now);
                return;
            }

            if (now - _lastRecordTimestamp >= RecordInterval)
            {
                CurrentSession.AddRecord(e.Telemetry);
                _lastRecordTimestamp = now;
                _lastReceived = null;
                FlushPendingSamplesIfDue(now);
                return;
            }

            _lastReceived = e.Telemetry;
        }
    }

    private void FlushPendingSamplesIfDue(DateTime now)
    {
        if (CurrentSession is null)
        {
            return;
        }

        if (DateTime.UtcNow - _lastFlushTime < FlushInterval)
        {
            return;
        }

        FlushPendingSamples();
    }

    private void FlushPendingSamples()
    {
        if (CurrentSession is null)
        {
            return;
        }

        var records = CurrentSession.Records;
        if (_persistedSampleCount >= records.Count)
        {
            _lastFlushTime = DateTime.UtcNow;
            return;
        }

        var pending = records.Skip(_persistedSampleCount).ToList();
        _db.SaveSamples(CurrentSession.Info.Id, pending);
        _persistedSampleCount = records.Count;
        _lastFlushTime = DateTime.UtcNow;
    }

    private void StartNewSession(TelemetryEventArgs e)
    {
        if (e.Telemetry.SessionType == SessionType.Unknown)
        {
            return;
        }

        CurrentSession = new SessionDetails(e.Game, e.Telemetry);
        _db.InsertSession(CurrentSession.Info);
        _persistedSampleCount = 0;
        _lastFlushTime = DateTime.UtcNow;
        _lastRecordTimestamp = e.Telemetry.Timestamp;
        _lastReceived = null;
        Log.Information("Started recording {Game} on {Track}", e.Game, e.Telemetry.Track);
    }

    private void FinalizeCurrentSession()
    {
        var session = CurrentSession!;
        FlushPendingSamples();

        var lapRecords = session.Records
            .GroupBy(r => r.CurrentLap)
            .Select(g =>
            {
                var records = g.ToList();
                var resetIndex = -1;
                for (var index = 1; index < records.Count; index++)
                {
                    if (records[index].Distance < records[index - 1].Distance)
                    {
                        resetIndex = index;
                        break;
                    }
                }
                return resetIndex < 0 ? records : records.Take(resetIndex).ToList();
            })
            .Where(records =>
            {
                var distance = records.Max(r => r.Distance) - records.Min(r => r.Distance);
                var time = records.Max(r => r.LapTime);
                return distance >= MinLapDistance && time >= MinLapTime;
            })
            .ToList();

        var recordsToKeep = lapRecords
            .SelectMany(x => x)
            .ToHashSet();

        session.Records.RemoveAll(r => !recordsToKeep.Contains(r));

        if (session.Records.Count == 0)
        {
            _db.DiscardSession(session.Info.Id);
            Log.Information("Discarded empty session from {Game} on {Track} with no valid laps", session.Info.Game.Name, session.Info.Track?.Name);
            CurrentSession = null;
            return;
        }

        var laps = session.Laps
            .Select(l => new LapInfo(l.Number, l.Time, l.IsValid))
            .ToList();

        _db.FinalizeSession(session.Info.Id, session.Records, laps);
        Log.Information("Saved {Game} on {Track} with {Count} lap(s)", session.Info.Game.Name, session.Info.Track?.Name, lapRecords.Count);
        CurrentSession = null;
    }

    public void DeleteLap(SessionDetails details, int lapNumber)
    {
        details.DeleteLap(lapNumber);
        _db.DeleteLap(details.Info.Id, lapNumber);
    }

    public void DeleteSession(Guid sessionId)
    {
        _db.DeleteSession(sessionId);
    }

    private bool IsNewSession(TelemetryRecord record)
    {
        return record.SessionType != CurrentSession?.Info.Type
               || record.Track != CurrentSession?.Info.Track
               || record.Car != CurrentSession?.Info.Car
               || (CurrentSession != null && record.SessionType == SessionType.Unknown);
    }
}
