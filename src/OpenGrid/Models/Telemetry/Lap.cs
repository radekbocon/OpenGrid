using OpenGrid.Converters;

// ReSharper disable UnusedMember.Global
// ReSharper disable NotAccessedPositionalProperty.Global

namespace OpenGrid.Models.Telemetry;

public class Lap
{
    private readonly bool? _recordIsValid;

    public Lap(int number, List<TelemetryRecord> records, bool? isValid = null)
    {
        Number = number;
        Records = records;
        _recordIsValid = isValid;
        ComputeSectors(records);
    }

    public int Number { get; }
    public TimeSpan Time => Records?.MaxBy(x => x.LapTime)?.LapTime ?? TimeSpan.Zero;
    public bool IsValid => _recordIsValid ?? Records?.All(x => x.IsValidLap) ?? false;
    public string DisplayName => $"Lap {Number} ({LapTimeConverter.Format(Time)})";
    public List<TelemetryRecord>? Records { get; }
    public bool IsFastest { get; set; }
    public TimeSpan Sector1Time { get; private set; }
    public TimeSpan Sector2Time { get; private set; }
    public TimeSpan Sector3Time { get; private set; }

    public double AvgSpeedKmh => Records is { Count: > 0 } ? Math.Round(Records.Average(r => r.SpeedKmh), 1) : 0;
    public double MaxSpeedKmh => Records is { Count: > 0 } ? Math.Round(Records.Max(r => r.SpeedKmh), 1) : 0;
    public double MinSpeedKmh => Records is { Count: > 0 } ? Math.Round(Records.Min(r => r.SpeedKmh), 1) : 0;
    public double FlatOutPercent => Records is { Count: > 0 } ? Math.Round((double)Records.Count(r => r.Gas > 0.95f) / Records.Count * 100, 1) : 0;
    public double AvgGas => Records is { Count: > 0 } ? Math.Round(Records.Average(r => r.Gas), 3) : 0;
    public double AvgBrake => Records is { Count: > 0 } ? Math.Round(Records.Average(r => r.Brake), 3) : 0;
    public double MaxGForceLat => Records is { Count: > 0 } ? Math.Round(Records.Max(r => r.GForceLat), 2) : 0;
    public double MaxGForceLon => Records is { Count: > 0 } ? Math.Round(Records.Max(r => r.GForceLon), 2) : 0;
    public double MinGForceLon => Records is { Count: > 0 } ? Math.Round(Records.Min(r => r.GForceLon), 2) : 0;
    public double DistanceKm => Records is { Count: > 0 } ? Math.Round((Records.Max(r => r.Distance) - Records.Min(r => r.Distance)) / 1000.0, 2) : 0;

    private void ComputeSectors(List<TelemetryRecord> records)
    {
        Sector1Time = Sector2Time = Sector3Time = TimeSpan.Zero;

        var lapTime = records.MaxBy(x => x.LapTime)?.LapTime;
        if (lapTime is null || lapTime.Value <= TimeSpan.Zero)
            return;

        var splits = records
            .Select(r => r.LastSectorTime)
            .Where(t => t > TimeSpan.Zero && t < lapTime.Value)
            .Distinct()
            .OrderBy(t => t)
            .Take(2)
            .ToList();

        if (splits.Count >= 1)
        {
            Sector1Time = splits[0];
        }

        if (splits.Count >= 2)
        {
            Sector2Time = splits[1] - splits[0];
        }

        Sector3Time = lapTime.Value - Sector1Time - Sector2Time;
    }
}
