using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Adds the ProviderBaseUrls table (extra Base URLs per provider with a tag)
/// and the ProviderNotes table (one rich-text note per provider).
/// </summary>
public sealed class V016_BaseUrlsAndNotes : IMigration
{
    public int Version => 16;
    public string Description => "ProviderBaseUrls (tagged extra URLs) + ProviderNotes (rich-text note) tables";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS ProviderBaseUrls (
                Id              TEXT NOT NULL PRIMARY KEY,
                ProviderId      TEXT NOT NULL,
                Url             TEXT NOT NULL,
                NormalizedUrl   TEXT NOT NULL,
                Tag             TEXT NULL,
                CreatedAt       TEXT NOT NULL,
                UpdatedAt       TEXT NOT NULL,
                FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE CASCADE,
                UNIQUE(ProviderId, NormalizedUrl)
            );
            CREATE INDEX IF NOT EXISTS IX_ProviderBaseUrls_ProviderId ON ProviderBaseUrls(ProviderId);

            CREATE TABLE IF NOT EXISTS ProviderNotes (
                Id          TEXT NOT NULL PRIMARY KEY,
                ProviderId  TEXT NOT NULL UNIQUE,
                RtfContent  TEXT NOT NULL DEFAULT '',
                CreatedAt   TEXT NOT NULL,
                UpdatedAt   TEXT NOT NULL,
                FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_ProviderNotes_ProviderId ON ProviderNotes(ProviderId);
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
