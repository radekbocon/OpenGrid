namespace OpenGrid.Services.Database.Dbos;

public sealed class SessionDbo
{
    public required string Id { get; set; }
    public required int GameAppId { get; set; }
    public required string CarName { get; set; }
    public required string TrackName { get; set; }
    public required int SessionType { get; set; }
    public required double StartTimeUtc { get; set; }

    public List<LapDbo> Laps { get; set; } = [];
}