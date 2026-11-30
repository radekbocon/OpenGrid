namespace OpenGrid.Services.Database.Entities;

public sealed class LapEntity
{
    public required string SessionId { get; set; }
    public required int Number { get; set; }
    public required double TimeSeconds { get; set; }
    public required int IsValid { get; set; }
}