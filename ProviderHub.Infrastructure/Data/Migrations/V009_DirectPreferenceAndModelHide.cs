using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// - Adds Providers.PreferDirect (explicit per-provider "Direct" choice). The old
///   DirectSentinel GUID stored in PreferredProxyId violated the
///   REFERENCES Proxies(Id) foreign key and crashed the app (SQLite Error 19)
///   whenever "Direct connection" was picked — existing sentinel rows are repaired.
/// - Adds ProviderModels.IsHidden (user-hideable broken models).
/// </summary>
public sealed class V009_DirectPreferenceAndModelHide : IMigration
{
    public int Version => 9;
    public string Description => "Providers.PreferDirect + repair DirectSentinel rows; ProviderModels.IsHidden";

    internal const string DirectSentinelN = "000000000000000000000000000000d1";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        // Idempotent: each step checks first so a retried migration never fails
        // on "duplicate column name" (SQLite has no ADD COLUMN IF NOT EXISTS).
        if (!await HasColumnAsync(conn, "Providers", "PreferDirect", ct).ConfigureAwait(false))
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE Providers ADD COLUMN PreferDirect INTEGER NOT NULL DEFAULT 0;";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        using (SqliteCommand fix = conn.CreateCommand())
        {
            fix.CommandText = "UPDATE Providers SET PreferDirect = 1, PreferredProxyId = NULL WHERE PreferredProxyId = '000000000000000000000000000000d1';";
            await fix.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        if (!await HasColumnAsync(conn, "ProviderModels", "IsHidden", ct).ConfigureAwait(false))
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE ProviderModels ADD COLUMN IsHidden INTEGER NOT NULL DEFAULT 0;";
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
