using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>Adds Proxies.LastTestError (failure cause shown under the proxy row).</summary>
public sealed class V011_ProxyLastTestError : IMigration
{
    public int Version => 11;
    public string Description => "Proxies.LastTestError column (failure cause shown under the proxy row)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        if (!await HasColumnAsync(conn, "Proxies", "LastTestError", ct).ConfigureAwait(false))
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE Proxies ADD COLUMN LastTestError TEXT NULL;";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool> HasColumnAsync(SqliteConnection conn, string table, string column, CancellationToken ct)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
