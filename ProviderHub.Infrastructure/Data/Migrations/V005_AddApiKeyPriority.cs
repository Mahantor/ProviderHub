using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>Adds Priority (key selection order) to ApiKeys, mirroring OmniRoute's connection priority.</summary>
public sealed class V005_AddApiKeyPriority : IMigration
{
    public int Version => 5;
    public string Description => "ApiKeys.Priority column (connection/key selection order)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE ApiKeys ADD COLUMN Priority INTEGER NOT NULL DEFAULT 1;
            UPDATE ApiKeys SET Priority = 1 WHERE Priority IS NULL;
            CREATE INDEX IF NOT EXISTS IX_ApiKeys_Priority ON ApiKeys(ProviderId, Priority);
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
