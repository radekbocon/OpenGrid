using Microsoft.Data.Sqlite;
using OpenGrid.Services.Database;

namespace OpenGrid.Services.DbMigration;

/// <summary>
/// A single, ordered change to a database. Migrations are applied once, in version
/// order, and are responsible for bringing the database up to their version.
/// </summary>
public interface IDbMigration
{
    int Version { get; }

    string Description { get; }

    void Apply(SqliteConnection connection, SqliteTransaction transaction, IProgress<DbMigrationProgress> progress);
}
