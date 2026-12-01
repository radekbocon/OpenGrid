using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using CsvHelper.TypeConversion;
using Dapper;
using Microsoft.Data.Sqlite;
using OpenGrid.Services.Database.Dbos;
using OpenGrid.Services.Database.Migrations.LegacyCsv;
using OpenGrid.Services.DbMigration;
using Serilog;

namespace OpenGrid.Services.Database.Migrations;

/// <summary>
/// Imports sessions saved by the legacy CSV writer into the current SQLite schema.
/// Legacy files are left in place so a failed or interrupted import can be retried.
/// </summary>
public sealed class ImportCsvSessionsMigration : IDbMigration
{
    public const int MigrationVersion = 1;
    private const int BatchSize = 500;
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

    private static readonly CsvConfiguration CsvConfig = new(CultureInfo.InvariantCulture)
    {
        HasHeaderRecord = true,
        IgnoreBlankLines = false,
        MissingFieldFound = null,
        HeaderValidated = null,
    };

    private readonly string _csvFolder;

    public ImportCsvSessionsMigration(string? csvFolder = null)
    {
        _csvFolder = csvFolder ?? LegacySessionCsvDirectory.Resolve();
    }

    public int Version => MigrationVersion;

    public string Description => "Import legacy CSV sessions into SQLite";

    public void Apply(SqliteConnection connection, SqliteTransaction transaction, IProgress<DbMigrationProgress> progress)
    {
        SessionSchema.EnsureCreated(connection, transaction);

        if (!Directory.Exists(_csvFolder))
        {
            Log.Information("No legacy CSV session folder found at {Folder}; nothing to import", _csvFolder);
            progress.Report(new DbMigrationProgress(1, "No legacy sessions found"));
            return;
        }

        var files = Directory.GetFiles(_csvFolder, "*.csv");
        if (files.Length == 0)
        {
            progress.Report(new DbMigrationProgress(1, "No legacy sessions found"));
            return;
        }

        var imported = 0;
        for (var index = 0; index < files.Length; index++)
        {
            progress.Report(new DbMigrationProgress(
                (double)index / files.Length,
                $"Importing legacy session {index + 1} of {files.Length}"));

            var file = files[index];
            var savepoint = $"csv_import_{index}";
            transaction.Save(savepoint);

            try
            {
                if (ImportFile(connection, transaction, file))
                {
                    imported++;
                }

                transaction.Release(savepoint);
            }
            catch (SqliteException e)
            {
                // A single bad legacy file must not block the application from starting.
                transaction.Rollback(savepoint);
                Log.Warning(e, "Failed to import legacy session file {File}; skipping it", file);
            }
        }

        progress.Report(new DbMigrationProgress(1, $"Imported {imported} of {files.Length} session file(s)"));
        Log.Information(
            "Imported {Imported} of {Total} legacy session file(s) from {Folder}",
            imported,
            files.Length,
            _csvFolder);
    }

    private bool ImportFile(SqliteConnection connection, SqliteTransaction transaction, string filePath)
    {
        SessionMetaRow? meta;
        List<LapInfoRow> laps;
        List<TelemetryCsvRow> samples;

        try
        {
            (meta, laps, samples) = ReadFile(filePath);
        }
        catch (Exception e) when (e is IOException
                                  or InvalidDataException
                                  or UnauthorizedAccessException
                                  or CsvHelperException
                                  or FormatException
                                  or OverflowException
                                  or TypeConverterException)
        {
            Log.Warning(e, "Failed to read legacy session file {File}; skipping it", filePath);
            return false;
        }

        if (meta is null || !Guid.TryParse(meta.Id, out var sessionId))
        {
            Log.Warning("Legacy session file {File} has invalid metadata; skipping it", filePath);
            return false;
        }

        var sessionIdText = sessionId.ToString();
        var exists = connection.ExecuteScalar<int>(
            "SELECT 1 FROM sessions WHERE id = @Id LIMIT 1;",
            new { Id = sessionIdText },
            transaction);
        if (exists == 1)
        {
            Log.Information("Session {Session} from {File} is already in the database; skipping it", sessionId, filePath);
            return false;
        }

        connection.Execute("""
            INSERT INTO sessions (id, game_app_id, car_name, track_name, session_type, start_time_utc)
            VALUES (@Id, @GameAppId, @CarName, @TrackName, @SessionType, @StartTimeUtc);
            """,
            new SessionDbo
            {
                Id = sessionIdText,
                GameAppId = meta.GameAppId,
                CarName = meta.CarKey,
                TrackName = meta.TrackKey,
                SessionType = meta.SessionType,
                StartTimeUtc = meta.StartTime,
            },
            transaction);

        if (laps.Count > 0)
        {
            connection.Execute("""
                INSERT INTO laps (session_id, number, time_seconds, is_valid)
                VALUES (@SessionId, @Number, @TimeSeconds, @IsValid);
                """,
                laps.Select(lap => new LapDbo
                {
                    SessionId = sessionIdText,
                    Number = lap.Number,
                    TimeSeconds = lap.Time,
                    IsValid = lap.IsValid ? 1 : 0
                }),
                transaction);
        }

        for (var index = 0; index < samples.Count; index += BatchSize)
        {
            var batch = samples.Skip(index).Take(BatchSize).Select(sample => ToSampleEntity(sessionIdText, sample));
            connection.Execute(InsertSampleSql, batch, transaction);
        }

        Log.Information(
            "Imported legacy session {Session} from {File} ({Laps} lap(s), {Samples} sample(s))",
            sessionId,
            filePath,
            laps.Count,
            samples.Count);
        return true;
    }

    private static (SessionMetaRow? Meta, List<LapInfoRow> Laps, List<TelemetryCsvRow> Samples) ReadFile(string filePath)
    {
        using var reader = new StreamReader(filePath);
        using var csv = new CsvReader(reader, CsvConfig);

        SessionMetaRow? meta = null;
        var laps = new List<LapInfoRow>();
        var samples = new List<TelemetryCsvRow>();
        var expectHeader = true;

        while (csv.Read())
        {
            if (expectHeader)
            {
                csv.ReadHeader();
                expectHeader = false;
                continue;
            }

            // Blank lines separate the metadata, lap and telemetry sections.
            if (string.IsNullOrEmpty(csv.GetField(0)))
            {
                expectHeader = true;
                continue;
            }

            switch (csv.HeaderRecord?[0])
            {
                case "Id":
                    meta = csv.GetRecord<SessionMetaRow?>();
                    break;
                case "Number":
                    var lap = csv.GetRecord<LapInfoRow?>();
                    if (lap is not null)
                    {
                        if (laps.Any(x => x.Number == lap.Number))
                        {
                            throw new InvalidDataException($"Duplicate lap number {lap.Number}");
                        }

                        laps.Add(lap);
                    }

                    break;
                case "Timestamp":
                    var sample = csv.GetRecord<TelemetryCsvRow?>();
                    if (sample is not null)
                    {
                        samples.Add(sample);
                    }

                    break;
            }
        }

        return (meta, laps, samples);
    }

    private static TelemetrySampleDbo ToSampleEntity(string sessionId, TelemetryCsvRow row)
    {
        return new TelemetrySampleDbo
        {
            SessionId = sessionId,
            TimestampUtc = row.Timestamp,
            CurrentLap = row.CurrentLap,
            SpeedKmh = row.SpeedKmh,
            Gas = row.Gas,
            Brake = row.Brake,
            Clutch = row.Clutch,
            SteerAngle = row.SteerAngle,
            Fuel = row.Fuel,
            CurrentGear = row.CurrentGear,
            EngineRpm = row.EngineRpm,
            MaxRpm = row.MaxRpm,
            TireTempFl = row.TireTemperatureFL,
            TireTempFr = row.TireTemperatureFR,
            TireTempRl = row.TireTemperatureRL,
            TireTempRr = row.TireTemperatureRR,
            TirePressureFl = row.TirePressureFL,
            TirePressureFr = row.TirePressureFR,
            TirePressureRl = row.TirePressureRL,
            TirePressureRr = row.TirePressureRR,
            LapTimeSeconds = row.LapTime,
            Distance = row.Distance,
            DeltaLapTimeSeconds = row.DeltaLapTime,
            IsDeltaPositive = row.IsDeltaPositive ? 1 : 0,
            AbsSetting = row.AbsSetting,
            Tc1Setting = row.Tc1Setting,
            Tc2Setting = row.Tc2Setting,
            Position = row.Position,
            EngineMap = row.EngineMap,
            BrakeBias = row.BrakeBias,
            IsValidLap = row.IsValidLap ? 1 : 0,
            SectorIndex = row.SectorIndex,
            LastSectorTimeSeconds = row.LastSectorTimeSec,
            PosX = row.PosX,
            PosY = row.PosY,
            PosZ = row.PosZ,
            GForceLat = row.GForceLat,
            GForceLon = row.GForceLon
        };
    }
}
