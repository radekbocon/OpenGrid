using Microsoft.EntityFrameworkCore;

namespace OpenGrid.Services.Database;

/// <summary>
/// Idempotent schema for the current session database version.
/// New schema changes should be introduced by a new migration instead of editing this in place.
/// </summary>
internal static class SessionSchema
{
    public static void EnsureCreated(Microsoft.EntityFrameworkCore.DbContext context)
    {
        context.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS sessions (
                id              TEXT    NOT NULL PRIMARY KEY,
                game_app_id     INTEGER NOT NULL,
                car_name        TEXT    NOT NULL DEFAULT '',
                track_name      TEXT    NOT NULL DEFAULT '',
                session_type    INTEGER NOT NULL,
                start_time_utc  REAL    NOT NULL,
                is_finalized    INTEGER NOT NULL DEFAULT 0,
                created_at_utc  REAL    NOT NULL DEFAULT (unixepoch('subsec'))
            );

            CREATE TABLE IF NOT EXISTS laps (
                session_id      TEXT    NOT NULL,
                number          INTEGER NOT NULL,
                time_seconds    REAL    NOT NULL,
                is_valid        INTEGER NOT NULL,
                PRIMARY KEY (session_id, number),
                FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
            ) WITHOUT ROWID;

            CREATE TABLE IF NOT EXISTS telemetry_samples (
                id                  INTEGER PRIMARY KEY,
                session_id          TEXT    NOT NULL,
                timestamp_utc       REAL    NOT NULL,
                current_lap         INTEGER NOT NULL,

                speed_kmh           REAL    NOT NULL,
                gas                 REAL    NOT NULL,
                brake               REAL    NOT NULL,
                clutch              REAL    NOT NULL,
                steer_angle         REAL    NOT NULL,
                fuel                REAL    NOT NULL,
                current_gear        INTEGER NOT NULL,
                engine_rpm          REAL    NOT NULL,
                max_rpm             REAL    NOT NULL,

                tire_temp_fl        REAL    NOT NULL,
                tire_temp_fr        REAL    NOT NULL,
                tire_temp_rl        REAL    NOT NULL,
                tire_temp_rr        REAL    NOT NULL,

                tire_pressure_fl    REAL    NOT NULL,
                tire_pressure_fr    REAL    NOT NULL,
                tire_pressure_rl    REAL    NOT NULL,
                tire_pressure_rr    REAL    NOT NULL,

                lap_time_seconds    REAL    NOT NULL,
                distance            REAL    NOT NULL,

                last_lap_time_seconds   REAL NOT NULL,
                best_lap_time_seconds   REAL NOT NULL,
                delta_lap_time_seconds  REAL NOT NULL,
                is_delta_positive       INTEGER NOT NULL,

                abs_setting         INTEGER NOT NULL,
                tc1_setting         INTEGER NOT NULL,
                tc2_setting         INTEGER NOT NULL,

                position            INTEGER NOT NULL,
                engine_map          INTEGER NOT NULL,
                brake_bias          REAL    NOT NULL,
                is_valid_lap        INTEGER NOT NULL,

                sector_index        INTEGER NOT NULL,
                last_sector_time_seconds REAL NOT NULL,

                pos_x               REAL    NOT NULL,
                pos_y               REAL    NOT NULL,
                pos_z               REAL    NOT NULL,
                g_force_lat         REAL    NOT NULL,
                g_force_lon         REAL    NOT NULL,

                FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_sessions_start_time
                ON sessions(start_time_utc DESC);
            
            CREATE INDEX IF NOT EXISTS idx_laps_session
                ON laps(session_id);
            
            CREATE INDEX IF NOT EXISTS idx_samples_session_lap_id
                ON telemetry_samples(session_id, current_lap, id);
            
            CREATE INDEX IF NOT EXISTS idx_samples_session_id
                ON telemetry_samples(session_id, id);

            """);
    }
}
