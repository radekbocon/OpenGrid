using OpenGrid.Converters;
using OpenGrid.Models.Telemetry;

namespace OpenGrid.ViewModels;

public sealed class LapRecordItem(SessionInfo session, LapInfo lap)
{
    public SessionInfo Session { get; } = session;
    public string Game { get; } = session.Game.Name;
    public string Track { get; } = session.Track?.Name ?? "Unknown track";
    public string Car { get; } = session.Car?.Name ?? "Unknown car";
    public string BestLapTime { get; } = LapTimeConverter.Format(lap.Time);
    public string RecordedAt { get; } = session.StartTime.ToString("g");
}
