using OpenGrid.Services.DbMigration;

namespace OpenGrid.Services.Database.Migrations;

/// <summary>
/// Baseline migration: creates the SQLite schema introduced when sessions moved away from CSV.
/// This matches the schema of databases already stamped with version 1, so it is a no-op for them.
/// </summary>
public sealed class CreateSessionSchemaMigration : IDbMigration
{
    public const int MigrationVersion = 1;

    public int Version => MigrationVersion;

    public string Description => "Create the session database schema";

    public void Apply(Microsoft.EntityFrameworkCore.DbContext context, IProgress<DbMigrationProgress> progress)
    {
        SessionSchema.EnsureCreated(context);
    }
}
