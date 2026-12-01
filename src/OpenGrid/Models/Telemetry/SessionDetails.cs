namespace OpenGrid.Models.Telemetry;

public class SessionDetails
{
    private List<Lap>? _laps;
    public SessionInfo Info { get; }
    public List<TelemetryRecord> Records { get; }

    public List<Lap> Laps
    {
        get
        {
            if (_laps is not null)
            {
                return _laps;
            }

            var lapInfoByNumber = Info.LapInfo.ToDictionary(x => x.Number);
            var lapRecords = Records
                .GroupBy(x => x.CurrentLap)
                .OrderBy(x => x.Key)
                .ToList();
            var lastLapNumber = lapRecords.Count > 0 ? lapRecords[^1].Key : (int?)null;

            _laps = lapRecords
                .Select(group =>
                {
                    // A lap without a later lap in the session is still in progress, so it cannot be valid.
                    var isValid = lapInfoByNumber.TryGetValue(group.Key, out var lapInfo)
                        ? lapInfo.IsValid
                        : lastLapNumber != group.Key && group.All(x => x.IsValidLap);
                    return new Lap(group.Key, group.ToList(), isValid);
                })
                .OrderBy(x => x.Number)
                .ToList();

            _laps.OrderBy(x => x.Time).FirstOrDefault(x => x.IsValid)?.IsFastest = true;
            return _laps;
        }
    }

    public SessionDetails(SessionInfo session, List<TelemetryRecord> records)
    {
        Info = session;
        Records = records;
    }

    public SessionDetails(SteamGame game, TelemetryRecord record)
    {
        Info = new SessionInfo(game, record);
        Records = [record];
    }

    public void AddRecord(TelemetryRecord record)
    {
        Records.Add(record);
    }
    
    public void DeleteLap(int lapNumber)
    {
        Records.RemoveAll(r => r.CurrentLap == lapNumber);
        Info.LapInfo.RemoveAll(l => l.Number == lapNumber);
        _laps = null;
    }
}