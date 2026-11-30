using System.ComponentModel.DataAnnotations;

namespace OpenGrid.Services.Database.Entities;

public sealed class TelemetrySampleEntity
{
    public long Id { get; set; }
    public required string SessionId { get; set; }
    public required double TimestampUtc { get; set; }
    public required int CurrentLap { get; set; }

    public required double SpeedKmh { get; set; }
    public required double Gas { get; set; }
    public required double Brake { get; set; }
    public required double Clutch { get; set; }
    public required double SteerAngle { get; set; }
    public required double Fuel { get; set; }
    public required int CurrentGear { get; set; }
    public required double EngineRpm { get; set; }
    public required double MaxRpm { get; set; }

    public required double TireTempFl { get; set; }
    public required double TireTempFr { get; set; }
    public required double TireTempRl { get; set; }
    public required double TireTempRr { get; set; }

    public required double TirePressureFl { get; set; }
    public required double TirePressureFr { get; set; }
    public required double TirePressureRl { get; set; }
    public required double TirePressureRr { get; set; }

    public required double LapTimeSeconds { get; set; }
    public required double Distance { get; set; }

    public required double LastLapTimeSeconds { get; set; }
    public required double BestLapTimeSeconds { get; set; }
    public required double DeltaLapTimeSeconds { get; set; }
    public required int IsDeltaPositive { get; set; }

    public required int AbsSetting { get; set; }
    public required int Tc1Setting { get; set; }
    public required int Tc2Setting { get; set; }

    public required int Position { get; set; }
    public required int EngineMap { get; set; }
    public required double BrakeBias { get; set; }
    public required int IsValidLap { get; set; }

    public required int SectorIndex { get; set; }
    public required double LastSectorTimeSeconds { get; set; }

    public required double PosX { get; set; }
    public required double PosY { get; set; }
    public required double PosZ { get; set; }
    public required double GForceLat { get; set; }
    public required double GForceLon { get; set; }
}