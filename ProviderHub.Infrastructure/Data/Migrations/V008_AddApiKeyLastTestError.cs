using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>Adds LastTestError to ApiKeys so the failure cause survives restarts and shows under the row.</summary>
public sealed class V008_AddApiKeyLastTestError : IMigration
{
    public int Version => 8;
    public string Description => "ApiKeys.LastTestError column (failure cause shown under the key row)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE ApiKeys ADD COLUMN LastTestError TEXT NULL;
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
