using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Adds the ProviderModels table: per-provider model catalog with manual + synced entries,
/// availability test results, and capability flags (vision / free / endpoints).
/// </summary>
public sealed class V004_AddProviderModels : IMigration
{
    public int Version => 4;
    public string Description => "ProviderModels table (synced + manual models per provider, with test status)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS ProviderModels (
                Id                    TEXT NOT NULL PRIMARY KEY,
                ProviderId            TEXT NOT NULL,
                ModelId               TEXT NOT NULL,
                DisplayName           TEXT NULL,
                IsSynced              INTEGER NOT NULL DEFAULT 0,
                IsEnabled             INTEGER NOT NULL DEFAULT 1,
                SupportedEndpointsCsv TEXT NULL,
                SupportsVision        INTEGER NOT NULL DEFAULT 0,
                IsFree                INTEGER NOT NULL DEFAULT 0,
                ContextWindowOverride INTEGER NULL,
                LastTestStatus        INTEGER NULL,
                LastLatencyMs         INTEGER NULL,
                LastTestedAt          TEXT NULL,
                LastTestError         TEXT NULL,
                CreatedAt             TEXT NOT NULL,
                UpdatedAt             TEXT NOT NULL,
                FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE CASCADE,
                UNIQUE(ProviderId, ModelId)
            );
            CREATE INDEX IF NOT EXISTS IX_ProviderModels_ProviderId ON ProviderModels(ProviderId);
            CREATE INDEX IF NOT EXISTS IX_ProviderModels_Synced ON ProviderModels(IsSynced);
            CREATE INDEX IF NOT EXISTS IX_ProviderModels_TestStatus ON ProviderModels(LastTestStatus);
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
