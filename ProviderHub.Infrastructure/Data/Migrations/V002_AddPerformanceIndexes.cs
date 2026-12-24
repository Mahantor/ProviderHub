using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

public sealed class V002_AddPerformanceIndexes : IMigration
{
    public int Version => 2;
    public string Description => "Add indexes for Provider/ApiKey list filtering + pagination";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE INDEX IF NOT EXISTS IX_ApiKeys_Label ON ApiKeys(Label);
            CREATE INDEX IF NOT EXISTS IX_Providers_Name ON Providers(Name);
            CREATE INDEX IF NOT EXISTS IX_Proxies_Name ON Proxies(Name);
            CREATE INDEX IF NOT EXISTS IX_CloudflareWorkers_Name ON CloudflareWorkers(Name);
            CREATE INDEX IF NOT EXISTS IX_ProxyPools_Name ON ProxyPools(Name);
            CREATE INDEX IF NOT EXISTS IX_TestHistory_ProxyId ON TestHistory(ProxyId);
            CREATE INDEX IF NOT EXISTS IX_TestHistory_CloudflareWorkerId ON TestHistory(CloudflareWorkerId);
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
