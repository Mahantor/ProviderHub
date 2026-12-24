using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Per-provider preferred proxy: providers may pin a specific proxy for their tests,
/// overriding the global setting. NULL = follow the global chain.
/// </summary>
public sealed class V006_AddProviderPreferredProxy : IMigration
{
    public int Version => 6;
    public string Description => "Providers.PreferredProxyId column (per-provider proxy override)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE Providers ADD COLUMN PreferredProxyId TEXT NULL REFERENCES Proxies(Id) ON DELETE SET NULL;
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
