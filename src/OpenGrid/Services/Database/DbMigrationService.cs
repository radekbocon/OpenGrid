using System.Globalization;
using Microsoft.Data.Sqlite;
using OpenGrid.Services.DbMigration;
using Serilog;

namespace OpenGrid.Services.Database;

/// <summary>
/// Applies pending database migrations once, tracking the applied version in
/// SQLite's <c>user_version</c> pragma. Migrations are supplied by the caller,
/// so this service is not tied to any particular database or domain model.
/// </summary>
public sealed class DbMigrationService
{
    private readonly Func<SqliteConnection> _connectionFactory;
    private readonly IReadOnlyList<IDbMigration> _migrations;
    private readonly SemaphoreSlim _migrationGate = new(1, 1);
    private bool _migrationsCompleted;

    public DbMigrationService(Func<SqliteConnection> connectionFactory, IEnumerable<IDbMigration> migrations)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(migrations);

        _connectionFactory = connectionFactory;
        _migrations = migrations.OrderBy(x => x.Version).ToArray();
        ValidateMigrations(_migrations);
    }

    /// <summary>
    /// Version the database will be at after all registered migrations are applied.
    /// </summary>
    public int TargetVersion => _migrations.Count == 0 ? 0 : _migrations[^1].Version;

    public bool HasPendingMigrations
    {
        get
        {
            using var connection = _connectionFactory();
            connection.Open();
            return GetCurrentVersion(connection) < TargetVersion;
        }
    }

    /// <summary>
    /// Runs deferred migrations once. Progress is optional so callers without a UI
    /// can still wait for migrations to finish.
    /// </summary>
    public async Task EnsureMigratedAsync(IProgress<DbMigrationProgress>? progress = null)
    {
        if (_migrationsCompleted)
        {
            return;
        }

        await _migrationGate.WaitAsync();
        try
        {
            if (_migrationsCompleted)
            {
                return;
            }

            await Task.Run(() => Migrate(progress));
            _migrationsCompleted = true;
        }
        finally
        {
            _migrationGate.Release();
        }
    }

    private void Migrate(IProgress<DbMigrationProgress>? progress)
    {
        using var connection = _connectionFactory();
        connection.Open();
        Migrate(connection, progress);
    }

    private void Migrate(SqliteConnection connection, IProgress<DbMigrationProgress>? progress)
    {
        var reporter = progress ?? NullProgress.Instance;
        var currentVersion = GetCurrentVersion(connection);
        if (currentVersion > TargetVersion)
        {
            Log.Warning(
                "Database version {Current} is newer than the supported version {Target}; skipping migrations",
                currentVersion,
                TargetVersion);
            reporter.Report(new DbMigrationProgress(1, "Database is newer than this version of OpenGrid"));
            return;
        }

        var pending = _migrations.Where(x => x.Version > currentVersion).ToArray();
        if (pending.Length == 0)
        {
            reporter.Report(new DbMigrationProgress(1, "Database is up to date"));
            return;
        }

        reporter.Report(new DbMigrationProgress(0, "Preparing database...", "Preparing database"));
        for (var index = 0; index < pending.Length; index++)
        {
            var migration = pending[index];
            reporter.Report(new DbMigrationProgress(
                (double)index / pending.Length,
                $"Applying {migration.Description}...",
                migration.Description));

            using var transaction = connection.BeginTransaction();
            try
            {
                Log.Information(
                    "Applying database migration {Version}: {Description}",
                    migration.Version,
                    migration.Description);

                migration.Apply(connection, (SqliteTransaction)transaction, new MigrationProgressScope(index, pending.Length, reporter, migration.Description));
                SetCurrentVersion(connection, (SqliteTransaction)transaction, migration.Version);
                transaction.Commit();

                Log.Information("Applied database migration {Version}", migration.Version);
                reporter.Report(new DbMigrationProgress(
                    (double)(index + 1) / pending.Length,
                    $"Completed {migration.Description}",
                    migration.Description));
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }

    private static int GetCurrentVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var value = command.ExecuteScalar();
        return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static void SetCurrentVersion(SqliteConnection connection, SqliteTransaction transaction, int version)
    {
        // PRAGMA values cannot be parameterized; version is an int validated by ValidateMigrations.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    private static void ValidateMigrations(IReadOnlyList<IDbMigration> migrations)
    {
        for (var index = 0; index < migrations.Count; index++)
        {
            if (migrations[index].Version != index + 1)
            {
                throw new InvalidOperationException(
                    $"Database migrations must be unique and numbered consecutively starting at 1; " +
                    $"found version {migrations[index].Version} at position {index}.");
            }
        }
    }

    private sealed class MigrationProgressScope(
        int index,
        int count,
        IProgress<DbMigrationProgress> target,
        string description) : IProgress<DbMigrationProgress>
    {
        public void Report(DbMigrationProgress value)
        {
            var fraction = (index + Math.Clamp(value.Fraction, 0, 1)) / count;
            target.Report(new DbMigrationProgress(fraction, value.Message, description));
        }
    }

    private sealed class NullProgress : IProgress<DbMigrationProgress>
    {
        public static NullProgress Instance { get; } = new();

        public void Report(DbMigrationProgress value)
        {
        }
    }
}
