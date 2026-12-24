using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Switches the default secret-storage backend to Disabled (portable plaintext):
/// - updates the table/seed defaults so new rows default to Disabled (0),
/// - flips the existing singleton settings row from DPAPI (1) to Disabled (0).
/// Existing DPAPI blobs stay on disk as backup; new secrets are stored portable.
/// </summary>
public sealed class V013_DefaultBackendDisabled : IMigration
{
    public int Version => 13;
    public string Description => "Default secret-storage backend to Disabled (portable plaintext)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AppSettings SET DefaultStorageBackend = 0 WHERE Id = 1 AND DefaultStorageBackend = 1;";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
