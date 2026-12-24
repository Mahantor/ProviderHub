using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>Adds Providers.PrimaryBaseUrlTag (free-form tag of the primary Base URL).</summary>
public sealed class V017_PrimaryBaseUrlTag : IMigration
{
    public int Version => 17;
    public string Description => "Providers.PrimaryBaseUrlTag column (tag badge on the primary URL)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        if (!await HasColumnAsync(conn, "Providers", "PrimaryBaseUrlTag", ct).ConfigureAwait(false))
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE Providers ADD COLUMN PrimaryBaseUrlTag TEXT NULL;";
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
