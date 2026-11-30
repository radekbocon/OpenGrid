namespace OpenGrid.Services.Database;

/// <summary>
/// Progress of the overall database migration.
/// </summary>
/// <param name="Fraction">Completion from 0.0 to 1.0.</param>
/// <param name="Message">Detailed status for the progress dialog.</param>
/// <param name="Description">Description of the migration currently being applied.</param>
public sealed record DbMigrationProgress(double Fraction, string Message, string Description = "");
