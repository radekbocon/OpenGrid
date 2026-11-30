using System.Numerics;
using Microsoft.EntityFrameworkCore;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Database.Entities;

namespace OpenGrid.Services.Database;

public sealed class Database : IDisposable
{
    private readonly string _connectionString;

    public Database(string folder)
    {
        _connectionString = CreateConnectionString(folder);
        Initialize();
    }

    internal static string CreateConnectionString(string folder)
    {
        Directory.CreateDirectory(folder);
        return $"Data Source={Path.Combine(folder, "opengrid.db")};Cache=Shared";
    }

    private void Initialize()
    {
        using var context = CreateContext();
        context.Database.OpenConnection();
        try
        {
            context.Database.ExecuteSqlRaw("""
                PRAGMA journal_mode = WAL;
                PRAGMA foreign_keys = ON;
                PRAGMA busy_timeout = 5000;
                """);

            // Bootstrap the baseline schema so the database is usable before migrations run.
            SessionSchema.EnsureCreated(context);

            // Warmup before first query run
            _ = context.Sessions
                .AsNoTracking()
                .Include(x => x.Laps)
                .FirstOrDefault();
        }
        finally
        {
            context.Database.CloseConnection();
        }
    }

    public void InsertSession(SessionInfo info)
    {
        using var context = CreateContext();
        context.Sessions.Add(new SessionEntity
        {
            Id = info.Id.ToString(),
            GameAppId = info.Game.AppId,
            CarName = info.Car?.Name ?? string.Empty,
            TrackName = info.Track?.Name ?? string.Empty,
            SessionType = (int)info.Type,
            StartTimeUtc = ToUnixSeconds(info.StartTime),
            IsFinalized = 0
        });
        context.SaveChanges();
    }

    public void SaveSamples(Guid sessionId, IReadOnlyList<TelemetryRecord> records)
    {
        if (records.Count == 0)
        {
            return;
        }

        using var context = CreateContext();
        context.ChangeTracker.AutoDetectChangesEnabled = false;

        var sessionIdText = sessionId.ToString();
        const int chunkSize = 500;
        for (var i = 0; i < records.Count; i += chunkSize)
        {
            var chunk = records.Skip(i).Take(chunkSize);
            foreach (var record in chunk)
            {
                context.TelemetrySamples.Add(ToSampleEntity(sessionIdText, record));
            }

            context.SaveChanges();
            context.ChangeTracker.Clear();
        }
    }

    public void FinalizeSession(Guid sessionId, IReadOnlyList<TelemetryRecord> keptRecords, IReadOnlyList<LapInfo> laps)
    {
        using var context = CreateContext();
        using var transaction = context.Database.BeginTransaction();

        var id = sessionId.ToString();
        context.TelemetrySamples.Where(x => x.SessionId == id).ExecuteDelete();
        context.Laps.Where(x => x.SessionId == id).ExecuteDelete();

        context.ChangeTracker.AutoDetectChangesEnabled = false;
        const int chunkSize = 500;
        for (var i = 0; i < keptRecords.Count; i += chunkSize)
        {
            foreach (var record in keptRecords.Skip(i).Take(chunkSize))
            {
                context.TelemetrySamples.Add(ToSampleEntity(id, record));
            }

            context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        foreach (var lap in laps)
        {
            context.Laps.Add(new LapEntity
            {
                SessionId = id,
                Number = lap.Number,
                TimeSeconds = lap.Time.TotalSeconds,
                IsValid = lap.IsValid ? 1 : 0
            });
        }

        context.Sessions.Where(x => x.Id == id).ExecuteUpdate(s => s.SetProperty(x => x.IsFinalized, 1));
        context.SaveChanges();
        transaction.Commit();
    }

    public void DiscardSession(Guid sessionId)
    {
        DeleteSession(sessionId);
    }

    public List<SessionInfo> LoadSessions()
    {
        using var context = CreateContext();
        var entities = context.Sessions
            .AsNoTracking()
            .Include(x => x.Laps)
            .OrderByDescending(x => x.StartTimeUtc)
            .ToList();

        var sessions = new List<SessionInfo>(entities.Count);
        foreach (var entity in entities)
        {
            var info = ToSessionInfo(entity);
            if (info is null)
            {
                continue;
            }

            info.LapInfo = entity.Laps
                .OrderBy(x => x.Number)
                .Select(x => new LapInfo(x.Number, TimeSpan.FromSeconds(x.TimeSeconds), x.IsValid != 0))
                .ToList();
            info.LapInfo.MinBy(x => x.Time)?.IsFastest = true;
            sessions.Add(info);
        }

        return sessions;
    }

    public SessionDetails LoadSessionDetails(SessionInfo session)
    {
        using var context = CreateContext();
        var sessionId = session.Id.ToString();
        var samples = context.TelemetrySamples
            .AsNoTracking()
            .Where(x => x.SessionId == sessionId)
            .OrderBy(x => x.Id)
            .ToList();

        var records = new List<TelemetryRecord>(samples.Count);
        foreach (var sample in samples)
        {
            records.Add(ToTelemetryRecord(sample));
        }

        return new SessionDetails(session, records);
    }

    public void DeleteSession(Guid sessionId)
    {
        using var context = CreateContext();
        var id = sessionId.ToString();
        context.TelemetrySamples.Where(x => x.SessionId == id).ExecuteDelete();
        context.Laps.Where(x => x.SessionId == id).ExecuteDelete();
        context.Sessions.Where(x => x.Id == id).ExecuteDelete();
    }

    public void DeleteLap(Guid sessionId, int lapNumber)
    {
        using var context = CreateContext();
        var id = sessionId.ToString();
        context.TelemetrySamples
            .Where(x => x.SessionId == id && x.CurrentLap == lapNumber)
            .ExecuteDelete();
        context.Laps
            .Where(x => x.SessionId == id && x.Number == lapNumber)
            .ExecuteDelete();
    }

    public void Dispose()
    {
    }

    private DbContext CreateContext() => new(_connectionString);

    private static TelemetrySampleEntity ToSampleEntity(string sessionId, TelemetryRecord r)
    {
        return new TelemetrySampleEntity
        {
            SessionId = sessionId,
            TimestampUtc = ToUnixSeconds(r.Timestamp),
            CurrentLap = r.CurrentLap,
            SpeedKmh = r.SpeedKmh,
            Gas = r.Gas,
            Brake = r.Brake,
            Clutch = r.Clutch,
            SteerAngle = r.SteerAngle,
            Fuel = r.Fuel,
            CurrentGear = (int)r.CurrentGear,
            EngineRpm = r.EngineRpm,
            MaxRpm = r.MaxRpm,
            TireTempFl = r.TireTemperatures.FrontLeft,
            TireTempFr = r.TireTemperatures.FrontRight,
            TireTempRl = r.TireTemperatures.RearLeft,
            TireTempRr = r.TireTemperatures.RearRight,
            TirePressureFl = r.TirePressures.FrontLeft,
            TirePressureFr = r.TirePressures.FrontRight,
            TirePressureRl = r.TirePressures.RearLeft,
            TirePressureRr = r.TirePressures.RearRight,
            LapTimeSeconds = r.LapTime.TotalSeconds,
            Distance = r.Distance,
            LastLapTimeSeconds = r.LastLapTime.TotalSeconds,
            BestLapTimeSeconds = r.BestLapTime.TotalSeconds,
            DeltaLapTimeSeconds = r.DeltaLapTime.TotalSeconds,
            IsDeltaPositive = r.IsDeltaPositive ? 1 : 0,
            AbsSetting = r.AbsSetting,
            Tc1Setting = r.Tc1Setting,
            Tc2Setting = r.Tc2Setting,
            Position = r.Position,
            EngineMap = r.EngineMap,
            BrakeBias = r.BrakeBias,
            IsValidLap = r.IsValidLap ? 1 : 0,
            SectorIndex = r.SectorIndex,
            LastSectorTimeSeconds = r.LastSectorTime.TotalSeconds,
            PosX = r.CarPosition.X,
            PosY = r.CarPosition.Y,
            PosZ = r.CarPosition.Z,
            GForceLat = r.GForceLat,
            GForceLon = r.GForceLon,
        };
    }

    private static SessionInfo? ToSessionInfo(SessionEntity entity)
    {
        if (!Guid.TryParse(entity.Id, out var id))
        {
            return null;
        }

        var game = SteamGame.GetByAppId(entity.GameAppId);
        if (game is null)
        {
            return null;
        }

        return new SessionInfo(
            id,
            game,
            (SessionType)entity.SessionType,
            Car.Create(entity.CarName),
            Track.Create(entity.TrackName),
            FromUnixSeconds(entity.StartTimeUtc));
    }

    private static TelemetryRecord ToTelemetryRecord(TelemetrySampleEntity s)
    {
        return new TelemetryRecord
        {
            Timestamp = FromUnixSeconds(s.TimestampUtc),
            CurrentLap = s.CurrentLap,
            SpeedKmh = (float)s.SpeedKmh,
            Gas = (float)s.Gas,
            Brake = (float)s.Brake,
            Clutch = (float)s.Clutch,
            SteerAngle = (float)s.SteerAngle,
            Fuel = (float)s.Fuel,
            CurrentGear = (Gear)s.CurrentGear,
            EngineRpm = (float)s.EngineRpm,
            TireTemperatures = new TireStats((float)s.TireTempFl, (float)s.TireTempFr, (float)s.TireTempRl, (float)s.TireTempRr),
            LapTime = TimeSpan.FromSeconds(s.LapTimeSeconds),
            Distance = (float)s.Distance,
            MaxRpm = (float)s.MaxRpm,
            TirePressures = new TireStats((float)s.TirePressureFl, (float)s.TirePressureFr, (float)s.TirePressureRl, (float)s.TirePressureRr),
            LastLapTime = TimeSpan.FromSeconds(s.LastLapTimeSeconds),
            BestLapTime = TimeSpan.FromSeconds(s.BestLapTimeSeconds),
            AbsSetting = s.AbsSetting,
            Tc1Setting = s.Tc1Setting,
            Tc2Setting = s.Tc2Setting,
            DeltaLapTime = TimeSpan.FromSeconds(s.DeltaLapTimeSeconds),
            Position = s.Position,
            EngineMap = s.EngineMap,
            BrakeBias = (float)s.BrakeBias,
            IsDeltaPositive = s.IsDeltaPositive != 0,
            IsValidLap = s.IsValidLap != 0,
            SectorIndex = s.SectorIndex,
            LastSectorTime = TimeSpan.FromSeconds(s.LastSectorTimeSeconds),
            CarPosition = new Vector3((float)s.PosX, (float)s.PosY, (float)s.PosZ),
            GForceLat = (float)s.GForceLat,
            GForceLon = (float)s.GForceLon,
        };
    }

    private static double ToUnixSeconds(DateTime dt)
    {
        if (dt.Kind == DateTimeKind.Unspecified)
        {
            dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }

        return (dt.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;
    }

    private static DateTime FromUnixSeconds(double seconds) => DateTime.UnixEpoch.AddSeconds(seconds);
}
