namespace OpenGrid.Services.Database.Migrations.LegacyCsv;

/// <summary>
/// Row shapes written by the legacy CSV session writer. Property names match the CSV headers.
/// </summary>
internal sealed class SessionMetaRow
{
    public string Id { get; set; } = string.Empty;
    public int GameAppId { get; set; }
    public string CarKey { get; set; } = string.Empty;
    public string TrackKey { get; set; } = string.Empty;
    public int SessionType { get; set; }
    public double StartTime { get; set; }
}

internal sealed class LapInfoRow
{
    public int Number { get; set; }
    public double Time { get; set; }
    public bool IsValid { get; set; }
}

internal sealed class TelemetryCsvRow
{
    public double Timestamp { get; set; }
    public int CurrentLap { get; set; }
    public double SpeedKmh { get; set; }
    public double Gas { get; set; }
    public double Brake { get; set; }
    public double Clutch { get; set; }
    public double SteerAngle { get; set; }
    public double Fuel { get; set; }
    public int CurrentGear { get; set; }
    public double EngineRpm { get; set; }
    public double TireTemperatureFL { get; set; }
    public double TireTemperatureFR { get; set; }
    public double TireTemperatureRL { get; set; }
    public double TireTemperatureRR { get; set; }
    public double LapTime { get; set; }
    public double Distance { get; set; }
    public double MaxRpm { get; set; }
    public double TirePressureFL { get; set; }
    public double TirePressureFR { get; set; }
    public double TirePressureRL { get; set; }
    public double TirePressureRR { get; set; }
    public double LastLapTime { get; set; }
    public double BestLapTime { get; set; }
    public int AbsSetting { get; set; }
    public int Tc1Setting { get; set; }
    public int Tc2Setting { get; set; }
    public double DeltaLapTime { get; set; }
    public int Position { get; set; }
    public int EngineMap { get; set; }
    public double BrakeBias { get; set; }
    public bool IsDeltaPositive { get; set; }
    public bool IsValidLap { get; set; }
    public int SectorIndex { get; set; }
    public double LastSectorTimeSec { get; set; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double PosZ { get; set; }
    public double GForceLat { get; set; }
    public double GForceLon { get; set; }
}
