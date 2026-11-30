using Microsoft.EntityFrameworkCore;
using OpenGrid.Services.Database.Entities;

namespace OpenGrid.Services.Database;

public sealed class DbContext : Microsoft.EntityFrameworkCore.DbContext
{
    private readonly string _connectionString;

    public DbContext(string connectionString)
    {
        _connectionString = connectionString;
    }

    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();
    public DbSet<LapEntity> Laps => Set<LapEntity>();
    public DbSet<TelemetrySampleEntity> TelemetrySamples => Set<TelemetrySampleEntity>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.UseSqlite(_connectionString);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SessionEntity>(entity =>
        {
            entity.ToTable("sessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.GameAppId).HasColumnName("game_app_id");
            entity.Property(x => x.CarName).HasColumnName("car_name").HasDefaultValue(string.Empty);
            entity.Property(x => x.TrackName).HasColumnName("track_name").HasDefaultValue(string.Empty);
            entity.Property(x => x.SessionType).HasColumnName("session_type");
            entity.Property(x => x.StartTimeUtc).HasColumnName("start_time_utc");
            entity.Property(x => x.IsFinalized).HasColumnName("is_finalized").HasDefaultValue(0);
            entity.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").HasDefaultValueSql("unixepoch('subsec')");
            entity.HasIndex(x => x.StartTimeUtc).HasDatabaseName("idx_sessions_start_time").IsDescending();
            entity.HasMany(x => x.Laps).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LapEntity>(entity =>
        {
            entity.ToTable("laps");
            entity.HasKey(x => new { x.SessionId, x.Number });
            entity.Property(x => x.SessionId).HasColumnName("session_id");
            entity.Property(x => x.Number).HasColumnName("number");
            entity.Property(x => x.TimeSeconds).HasColumnName("time_seconds");
            entity.Property(x => x.IsValid).HasColumnName("is_valid");
            entity.HasIndex(x => x.SessionId).HasDatabaseName("idx_laps_session");
        });

        modelBuilder.Entity<TelemetrySampleEntity>(entity =>
        {
            entity.ToTable("telemetry_samples");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SessionId).HasColumnName("session_id");
            entity.Property(x => x.TimestampUtc).HasColumnName("timestamp_utc");
            entity.Property(x => x.CurrentLap).HasColumnName("current_lap");

            entity.Property(x => x.SpeedKmh).HasColumnName("speed_kmh");
            entity.Property(x => x.Gas).HasColumnName("gas");
            entity.Property(x => x.Brake).HasColumnName("brake");
            entity.Property(x => x.Clutch).HasColumnName("clutch");
            entity.Property(x => x.SteerAngle).HasColumnName("steer_angle");
            entity.Property(x => x.Fuel).HasColumnName("fuel");
            entity.Property(x => x.CurrentGear).HasColumnName("current_gear");
            entity.Property(x => x.EngineRpm).HasColumnName("engine_rpm");
            entity.Property(x => x.MaxRpm).HasColumnName("max_rpm");

            entity.Property(x => x.TireTempFl).HasColumnName("tire_temp_fl");
            entity.Property(x => x.TireTempFr).HasColumnName("tire_temp_fr");
            entity.Property(x => x.TireTempRl).HasColumnName("tire_temp_rl");
            entity.Property(x => x.TireTempRr).HasColumnName("tire_temp_rr");

            entity.Property(x => x.TirePressureFl).HasColumnName("tire_pressure_fl");
            entity.Property(x => x.TirePressureFr).HasColumnName("tire_pressure_fr");
            entity.Property(x => x.TirePressureRl).HasColumnName("tire_pressure_rl");
            entity.Property(x => x.TirePressureRr).HasColumnName("tire_pressure_rr");

            entity.Property(x => x.LapTimeSeconds).HasColumnName("lap_time_seconds");
            entity.Property(x => x.Distance).HasColumnName("distance");

            entity.Property(x => x.LastLapTimeSeconds).HasColumnName("last_lap_time_seconds");
            entity.Property(x => x.BestLapTimeSeconds).HasColumnName("best_lap_time_seconds");
            entity.Property(x => x.DeltaLapTimeSeconds).HasColumnName("delta_lap_time_seconds");
            entity.Property(x => x.IsDeltaPositive).HasColumnName("is_delta_positive");

            entity.Property(x => x.AbsSetting).HasColumnName("abs_setting");
            entity.Property(x => x.Tc1Setting).HasColumnName("tc1_setting");
            entity.Property(x => x.Tc2Setting).HasColumnName("tc2_setting");

            entity.Property(x => x.Position).HasColumnName("position");
            entity.Property(x => x.EngineMap).HasColumnName("engine_map");
            entity.Property(x => x.BrakeBias).HasColumnName("brake_bias");
            entity.Property(x => x.IsValidLap).HasColumnName("is_valid_lap");

            entity.Property(x => x.SectorIndex).HasColumnName("sector_index");
            entity.Property(x => x.LastSectorTimeSeconds).HasColumnName("last_sector_time_seconds");

            entity.Property(x => x.PosX).HasColumnName("pos_x");
            entity.Property(x => x.PosY).HasColumnName("pos_y");
            entity.Property(x => x.PosZ).HasColumnName("pos_z");
            entity.Property(x => x.GForceLat).HasColumnName("g_force_lat");
            entity.Property(x => x.GForceLon).HasColumnName("g_force_lon");

            entity.HasIndex(x => new { x.SessionId, x.CurrentLap, x.Id }).HasDatabaseName("idx_samples_session_lap_id");
            entity.HasIndex(x => new { x.SessionId, x.Id }).HasDatabaseName("idx_samples_session_id");
            entity.HasOne<SessionEntity>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}