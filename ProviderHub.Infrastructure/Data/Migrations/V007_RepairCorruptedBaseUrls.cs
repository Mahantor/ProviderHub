using Microsoft.Data.Sqlite;

namespace ProviderHub.Infrastructure.Data.Migrations;

/// <summary>
/// Repairs BaseUrl/NormalizedBaseUrl rows corrupted by the old slash-collapsing
/// bug ("https://host" stored as "https:/host") and trims trailing slashes.
/// New rows are unaffected (the parser bug was fixed in code).
/// </summary>
public sealed class V007_RepairCorruptedBaseUrls : IMigration
{
    public int Version => 7;
    public string Description => "Repair BaseUrl rows corrupted by the old slash-collapsing bug (https:/ → https://)";

    public async Task ApplyAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        using SqliteCommand sel = conn.CreateCommand();
        sel.CommandText = "SELECT Id, BaseUrl, NormalizedBaseUrl FROM Providers;";
        List<(string Id, string Base, string Norm)> rows = new();
        await using (SqliteDataReader r = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                rows.Add((r.GetString(0), r.IsDBNull(1) ? string.Empty : r.GetString(1), r.IsDBNull(2) ? string.Empty : r.GetString(2)));
        }

        foreach ((string id, string baseUrl, string normUrl) in rows)
        {
            string fixedBase = Repair(baseUrl);
            string fixedNorm = Repair(normUrl);
            if (fixedBase == baseUrl && fixedNorm == normUrl) continue;
            using SqliteCommand upd = conn.CreateCommand();
            upd.CommandText = "UPDATE Providers SET BaseUrl = $b, NormalizedBaseUrl = $n, UpdatedAt = $u WHERE Id = $id;";
            upd.Parameters.AddWithValue("$b", fixedBase);
            upd.Parameters.AddWithValue("$n", fixedNorm);
            upd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToString("O"));
            upd.Parameters.AddWithValue("$id", id);
            await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    internal static string Repair(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        string s = url.Trim();
        // "https:/host" or "http:/host" (single slash) → restore "://".
        s = System.Text.RegularExpressions.Regex.Replace(s, @"^(https?):/(?!/)", "$1://", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // Collapse duplicate slashes inside the path only (never touch "://").
        int schemeEnd = s.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            string head = s[..(schemeEnd + 3)];
            string tail = s[(schemeEnd + 3)..];
            tail = System.Text.RegularExpressions.Regex.Replace(tail, @"/{2,}", "/");
            s = head + tail;
        }
        // Drop trailing slashes (but keep a bare "https://host").
        if (s.Length > 9)
            s = s.TrimEnd('/');
        return s;
    }
}
