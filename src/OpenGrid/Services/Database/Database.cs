using System.Numerics;
using Dapper;
using Microsoft.Data.Sqlite;
using OpenGrid.Models;
using OpenGrid.Models.Telemetry;
using OpenGrid.Services.Database.Dbos;

namespace OpenGrid.Services.Database;

public sealed class Database : IDisposable
{
    private const int SampleBatchSize = 500;
    private const string InsertSampleSql = """
        INSERT INTO telemetry_samples (
            session_id, timestamp_utc, current_lap,
            speed_kmh, gas, brake, clutch, steer_angle, fuel, current_gear, engine_rpm, max_rpm,
            tire_temp_fl, tire_temp_fr, tire_temp_rl, tire_temp_rr,
            tire_pressure_fl, tire_pressure_fr, tire_pressure_rl, tire_pressure_rr,
            lap_time_seconds, distance, delta_lap_time_seconds, is_delta_positive,
            abs_setting, tc1_setting, tc2_setting, position, engine_map, brake_bias, is_valid_lap,
            sector_index, last_sector_time_seconds, pos_x, pos_y, pos_z, g_force_lat, g_force_lon
        ) VALUES (
            @SessionId, @TimestampUtc, @CurrentLap,
            @SpeedKmh, @Gas, @Brake, @Clutch, @SteerAngle, @Fuel, @CurrentGear, @EngineRpm, @MaxRpm,
            @TireTempFl, @TireTempFr, @TireTempRl, @TireTempRr,
            @TirePressureFl, @TirePressureFr, @TirePressureRl, @TirePressureRr,
            @LapTimeSeconds, @Distance, @DeltaLapTimeSeconds, @IsDeltaPositive,
            @AbsSetting, @Tc1Setting, @Tc2Setting, @Position, @EngineMap, @BrakeBias, @IsValidLap,
            @SectorIndex, @LastSectorTimeSeconds, @PosX, @PosY, @PosZ, @GForceLat, @GForceLon
        );
        """;

    static Database()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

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
        using var connection = OpenConnection();
        connection.Execute("""
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            """);

        // Bootstrap the baseline schema so the database is usable before migrations run.
        SessionSchema.EnsureCreated(connection);
    }

    public void InsertSession(SessionInfo info)
    {
        using var connection = OpenConnection();
        connection.Execute("""
            INSERT INTO sessions (id, game_app_id, car_name, track_name, session_type, start_time_utc)
            VALUES (@Id, @GameAppId, @CarName, @TrackName, @SessionType, @StartTimeUtc);
            """,
            new SessionDbo
            {
                Id = info.Id.ToString(),
                GameAppId = info.Game.AppId,
                CarName = info.Car?.Name ?? string.Empty,
                TrackName = info.Track?.Name ?? string.Empty,
                SessionType = (int)info.Type,
                StartTimeUtc = ToUnixSeconds(info.StartTime),
            });
    }

    public void SaveSamples(Guid sessionId, IReadOnlyList<TelemetryRecord> records)
    {
        if (records.Count == 0)
        {
            return;
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        InsertSamples(connection, transaction, sessionId.ToString(), records);
        transaction.Commit();
    }

    public void FinalizeSession(Guid sessionId, IReadOnlyList<TelemetryRecord> keptRecords, IReadOnlyList<LapInfo> laps)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        var id = sessionId.ToString();
        connection.Execute("DELETE FROM telemetry_samples WHERE session_id = @id;", new { id }, transaction);
        connection.Execute("DELETE FROM laps WHERE session_id = @id;", new { id }, transaction);

        InsertSamples(connection, transaction, id, keptRecords);

        if (laps.Count > 0)
        {
            connection.Execute("""
                INSERT INTO laps (session_id, number, time_seconds, is_valid)
                VALUES (@SessionId, @Number, @TimeSeconds, @IsValid);
                """,
                laps.Select(lap => new LapDbo
                {
                    SessionId = id,
                    Number = lap.Number,
                    TimeSeconds = lap.Time.TotalSeconds,
                    IsValid = lap.IsValid ? 1 : 0
                }),
                transaction);
        }

        transaction.Commit();
    }

    public void DiscardSession(Guid sessionId)
    {
        DeleteSession(sessionId);
    }

    public List<SessionInfo> LoadSessions()
    {
        using var connection = OpenConnection();
        var entities = connection.Query<SessionDbo>(
                "SELECT * FROM sessions ORDER BY start_time_utc DESC;")
            .AsList();

        var sessionIds = entities.Select(x => x.Id).ToArray();
        var lapsBySession = sessionIds.Length == 0
            ? new Dictionary<string, List<LapDbo>>()
            : connection.Query<LapDbo>(
                    "SELECT * FROM laps WHERE session_id IN @sessionIds ORDER BY session_id, number;",
                    new { sessionIds })
                .GroupBy(x => x.SessionId)
                .ToDictionary(g => g.Key, g => g.AsList());

        var sessions = new List<SessionInfo>(entities.Count);
        foreach (var entity in entities)
        {
            var info = ToSessionInfo(entity);
            if (info is null)
            {
                continue;
            }

            if (lapsBySession.TryGetValue(entity.Id, out var laps))
            {
                info.LapInfo = laps
                    .Select(x => new LapInfo(x.Number, TimeSpan.FromSeconds(x.TimeSeconds), x.IsValid != 0))
                    .ToList();
                info.LapInfo.Where(x => x.IsValid).MinBy(x => x.Time)?.IsFastest = true;
            }

            sessions.Add(info);
        }

        return sessions;
    }

    public SessionDetails LoadSessionDetails(SessionInfo session)
    {
        using var connection = OpenConnection();
        var sessionId = session.Id.ToString();
        var samples = connection.Query<TelemetrySampleDbo>(
            "SELECT * FROM telemetry_samples WHERE session_id = @sessionId ORDER BY id;",
            new { sessionId }).AsList();

        var records = new List<TelemetryRecord>(samples.Count);
        foreach (var sample in samples)
        {
            records.Add(ToTelemetryRecord(sample));
        }

        return new SessionDetails(session, records);
    }

    public void DeleteSession(Guid sessionId)
    {
        using var connection = OpenConnection();
        var id = sessionId.ToString();
        connection.Execute("DELETE FROM telemetry_samples WHERE session_id = @id;", new { id });
        connection.Execute("DELETE FROM laps WHERE session_id = @id;", new { id });
        connection.Execute("DELETE FROM sessions WHERE id = @id;", new { id });
    }

    public void DeleteLap(Guid sessionId, int lapNumber)
    {
        using var connection = OpenConnection();
        var id = sessionId.ToString();
        connection.Execute(
            "DELETE FROM telemetry_samples WHERE session_id = @id AND current_lap = @lapNumber;",
            new { id, lapNumber });
        connection.Execute(
            "DELETE FROM laps WHERE session_id = @id AND number = @lapNumber;",
            new { id, lapNumber });
    }

    public void Dispose()
    {
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static void InsertSamples(SqliteConnection connection, SqliteTransaction transaction, string sessionId, IReadOnlyList<TelemetryRecord> records)
    {
        for (var i = 0; i < records.Count; i += SampleBatchSize)
        {
            var chunk = records.Skip(i).Take(SampleBatchSize).Select(r => ToSampleEntity(sessionId, r));
            connection.Execute(InsertSampleSql, chunk, transaction);
        }
    }

    private static TelemetrySampleDbo ToSampleEntity(string sessionId, TelemetryRecord r)
    {
        return new TelemetrySampleDbo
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

    private static SessionInfo? ToSessionInfo(SessionDbo dbo)
    {
        if (!Guid.TryParse(dbo.Id, out var id))
        {
            return null;
        }

        var game = SteamGame.GetByAppId(dbo.GameAppId);
        if (game is null)
        {
            return null;
        }

        return new SessionInfo(
            id,
            game,
            (SessionType)dbo.SessionType,
            Car.Create(dbo.CarName),
            Track.Create(dbo.TrackName),
            FromUnixSeconds(dbo.StartTimeUtc));
    }

    private static TelemetryRecord ToTelemetryRecord(TelemetrySampleDbo s)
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
