using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Raises the stored window-size floor to 1200x700 to match the fixed startup
/// size (existing installs may still carry older values).
/// </summary>
public sealed class V012_MinWindowSize : IMigration
{
    public int Version => 12;
    public string Description => "Raise stored window size floor to 1200x700 to match the fixed startup size";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AppSettings SET WindowWidth = MAX(WindowWidth, 1200), WindowHeight = MAX(WindowHeight, 700) WHERE Id = 1;";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
