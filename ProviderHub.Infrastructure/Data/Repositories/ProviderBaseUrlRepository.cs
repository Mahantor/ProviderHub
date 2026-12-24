using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProviderBaseUrlRepository : IProviderBaseUrlRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProviderBaseUrlRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<ProviderBaseUrl?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderBaseUrls WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<IReadOnlyList<ProviderBaseUrl>> GetAllByProviderAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderBaseUrls WHERE ProviderId = $pid ORDER BY CreatedAt ASC, rowid ASC;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProviderBaseUrl> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<ProviderBaseUrl?> FindByUrlAsync(Guid providerId, NormalizedUrl url, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderBaseUrls WHERE ProviderId = $pid AND NormalizedUrl = $url LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        cmd.Parameters.AddWithValue("$url", url.NormalizedValue);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<ProviderBaseUrl> AddAsync(ProviderBaseUrl entry, CancellationToken ct = default)
    {
        Guard.NotNull(entry, nameof(entry));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ProviderBaseUrls (Id,ProviderId,Url,NormalizedUrl,Tag,CreatedAt,UpdatedAt)
            VALUES ($Id,$ProviderId,$Url,$NormalizedUrl,$Tag,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, entry);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return entry;
    }

    public async Task<ProviderBaseUrl> UpdateAsync(ProviderBaseUrl entry, CancellationToken ct = default)
    {
        Guard.NotNull(entry, nameof(entry));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ProviderBaseUrls SET ProviderId=$ProviderId,Url=$Url,NormalizedUrl=$NormalizedUrl,
                Tag=$Tag,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, entry);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return entry;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProviderBaseUrls WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> DeleteAllByProviderAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProviderBaseUrls WHERE ProviderId = $pid;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ProviderBaseUrls WHERE ProviderId = $pid;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    internal static ProviderBaseUrl Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        Guid providerId = ReadGuid(r["ProviderId"]);
        string url = ReadString(r["Url"]) ?? "https://invalid.local";
        if (!NormalizedUrl.TryParse(url, out NormalizedUrl nu))
            nu = NormalizedUrl.Parse("https://invalid.local");
        string? tag = ReadString(r["Tag"]);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        ProviderBaseUrl e = (ProviderBaseUrl)Activator.CreateInstance(typeof(ProviderBaseUrl), true)!;
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.Id))!.SetValue(e, id);
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.ProviderId))!.SetValue(e, providerId);
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.Url))!.SetValue(e, nu);
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.Tag))!.SetValue(e, tag);
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.CreatedAt))!.SetValue(e, createdAt);
        typeof(ProviderBaseUrl).GetProperty(nameof(ProviderBaseUrl.UpdatedAt))!.SetValue(e, updatedAt);
        return e;
    }

    private static void AddParameters(SqliteCommand cmd, ProviderBaseUrl e)
    {
        cmd.Parameters.AddWithValue("$Id", e.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$ProviderId", e.ProviderId.ToString("N"));
        cmd.Parameters.AddWithValue("$Url", e.Url.OriginalValue);
        cmd.Parameters.AddWithValue("$NormalizedUrl", e.Url.NormalizedValue);
        cmd.Parameters.AddWithValue("$Tag", (object?)e.Tag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$CreatedAt", e.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", e.UpdatedAt.ToDb());
    }
}
