namespace OpenGrid.Services.SessionPersist.Entities;

public sealed class SessionEntity
{
    public required string Id { get; set; }
    public required int GameAppId { get; set; }
    public required string CarName { get; set; }
    public required string TrackName { get; set; }
    public required int SessionType { get; set; }
    public required double StartTimeUtc { get; set; }
    public int IsFinalized { get; set; }
    public double CreatedAtUtc { get; set; }

    public List<LapEntity> Laps { get; set; } = [];
}