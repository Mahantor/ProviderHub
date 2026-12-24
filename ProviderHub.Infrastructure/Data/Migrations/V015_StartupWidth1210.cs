using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Sets the fixed startup width to 1210 (existing installs may still carry
/// the older 1360 floor from V014 — clamp them down to exactly 1210x700).
/// </summary>
public sealed class V015_StartupWidth1210 : IMigration
{
    public int Version => 15;
    public string Description => "Set fixed startup size to 1210x700";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AppSettings SET WindowWidth = 1210, WindowHeight = 700 WHERE Id = 1;";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
