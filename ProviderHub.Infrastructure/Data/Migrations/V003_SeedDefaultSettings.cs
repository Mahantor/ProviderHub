using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

public sealed class V003_SeedDefaultSettings : IMigration
{
    public int Version => 3;
    public string Description => "Insert default AppSettings row (Id=1) if missing";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM AppSettings WHERE Id = 1;";
        long existing = (long)(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
        if (existing == 0)
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AppSettings
                (Id, ActiveProxyScope, ActiveGlobalProxyId, ActiveDefaultProxyPoolId, ThemeMode,
                 WindowWidth, WindowHeight, TestTimeoutSeconds, MaxParallelTests, DefaultStorageBackend, AutoLockSeconds)
                 VALUES
                  (1, 3, NULL, NULL, 2, 1210, 700, 30, 10, 0, 300);
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }
}
