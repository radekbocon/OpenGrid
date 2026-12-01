namespace OpenGrid.Services.Database.Dbos;

public sealed class LapDbo
{
    public required string SessionId { get; set; }
    public required int Number { get; set; }
    public required double TimeSeconds { get; set; }
    public required int IsValid { get; set; }
}