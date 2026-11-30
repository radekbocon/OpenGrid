using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using CsvHelper.TypeConversion;
using Microsoft.EntityFrameworkCore;
using OpenGrid.Services.Database.Entities;
using OpenGrid.Services.Database.Migrations.LegacyCsv;
using OpenGrid.Services.DbMigration;
using Serilog;
using DbContext = OpenGrid.Services.Database.DbContext;

namespace OpenGrid.Services.Database.Migrations;

/// <summary>
/// Imports sessions saved by the legacy CSV writer into the current SQLite schema.
/// Legacy files are left in place so a failed or interrupted import can be retried.
/// </summary>
public sealed class ImportCsvSessionsMigration : IDbMigration
{
    public const int MigrationVersion = 2;
    private const int BatchSize = 500;

    private static readonly CsvConfiguration CsvConfig = new(CultureInfo.InvariantCulture)
    {
        HasHeaderRecord = true,
        IgnoreBlankLines = false,
        MissingFieldFound = null,
        HeaderValidated = null
    };

    private readonly string _csvFolder;

    public ImportCsvSessionsMigration(string? csvFolder = null)
    {
        _csvFolder = csvFolder ?? LegacySessionCsvDirectory.Resolve();
    }

    public int Version => MigrationVersion;

    public string Description => "Import legacy CSV sessions into SQLite";

    public void Apply(Microsoft.EntityFrameworkCore.DbContext context, IProgress<DbMigrationProgress> progress)
    {
        var db = (DbContext)context;

        // Databases stamped by earlier builds may be missing indexes or tables if startup was interrupted.
        SessionSchema.EnsureCreated(db);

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
            var transaction = db.Database.CurrentTransaction;
            var savepoint = transaction is null ? null : $"csv_import_{index}";
            if (transaction is not null && savepoint is not null)
            {
                transaction.CreateSavepoint(savepoint);
            }

            try
            {
                if (ImportFile(db, file))
                {
                    imported++;
                }

                if (transaction is not null && savepoint is not null)
                {
                    transaction.ReleaseSavepoint(savepoint);
                }
            }
            catch (DbUpdateException e)
            {
                // A single bad legacy file must not block the application from starting.
                if (transaction is not null && savepoint is not null)
                {
                    transaction.RollbackToSavepoint(savepoint);
                }

                db.ChangeTracker.Clear();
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

    private bool ImportFile(DbContext context, string filePath)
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
        if (context.Sessions.Any(x => x.Id == sessionIdText))
        {
            Log.Information("Session {Session} from {File} is already in the database; skipping it", sessionId, filePath);
            return false;
        }

        context.Sessions.Add(new SessionEntity
        {
            Id = sessionIdText,
            GameAppId = meta.GameAppId,
            CarName = meta.CarKey,
            TrackName = meta.TrackKey,
            SessionType = meta.SessionType,
            StartTimeUtc = meta.StartTime,
            // An unfinished CSV has no lap section rows; keep it as a non-finalized session.
            IsFinalized = laps.Count > 0 ? 1 : 0
        });

        foreach (var lap in laps)
        {
            context.Laps.Add(new LapEntity
            {
                SessionId = sessionIdText,
                Number = lap.Number,
                TimeSeconds = lap.Time,
                IsValid = lap.IsValid ? 1 : 0
            });
        }

        context.SaveChanges();

        for (var index = 0; index < samples.Count; index += BatchSize)
        {
            foreach (var sample in samples.Skip(index).Take(BatchSize))
            {
                context.TelemetrySamples.Add(ToSampleEntity(sessionIdText, sample));
            }

            context.SaveChanges();
            context.ChangeTracker.Clear();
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

    private static TelemetrySampleEntity ToSampleEntity(string sessionId, TelemetryCsvRow row)
    {
        return new TelemetrySampleEntity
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
            LastLapTimeSeconds = row.LastLapTime,
            BestLapTimeSeconds = row.BestLapTime,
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
