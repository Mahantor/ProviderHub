using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>Adds Providers.CatalogId (catalog preset chosen at creation — drives the card logo).</summary>
public sealed class V010_ProviderCatalogId : IMigration
{
    public int Version => 10;
    public string Description => "Providers.CatalogId column (catalog preset logo on the card)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        if (!await HasColumnAsync(conn, "Providers", "CatalogId", ct).ConfigureAwait(false))
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE Providers ADD COLUMN CatalogId TEXT NULL;";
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
