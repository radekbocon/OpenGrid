namespace OpenGrid.Services.Database.Migrations;

/// <summary>
/// Location used by the version of OpenGrid that stored sessions as CSV files.
/// </summary>
internal static class LegacySessionCsvDirectory
{
    public static string Resolve()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return Path.Combine(documents, "OpenGrid", "Telemetry");
    }
}
