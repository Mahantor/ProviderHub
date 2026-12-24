using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProviderRepository : IProviderRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProviderRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<Provider?> GetByIdAsync(Guid id, bool includeApiKeys = false, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Providers WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
        Provider p = Map(r);
        if (includeApiKeys)
        {
            using SqliteCommand kcmd = conn.CreateCommand();
            kcmd.CommandText = "SELECT * FROM ApiKeys WHERE ProviderId = $pid;";
            kcmd.Parameters.AddWithValue("$pid", id.ToString("N"));
            await using SqliteDataReader kr = await kcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            List<ApiKey> keys = new();
            while (await kr.ReadAsync(ct).ConfigureAwait(false)) keys.Add(ApiKeyRepository.Map(kr));
            p.AttachLoadedApiKeys(keys);
        }
        return p;
    }

    public async Task<PagedResult<Provider>> GetPagedAsync(int pageNumber, int pageSize, string? searchTerm = null, bool? enabledOnly = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        string where = "WHERE 1=1 " + (enabledOnly.HasValue ? "AND IsEnabled = $e " : "")
                     + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (Name LIKE $s ESCAPE '!' OR DisplayName LIKE $s ESCAPE '!' OR BaseUrl LIKE $s ESCAPE '!') " : "");
        ccmd.CommandText = "SELECT COUNT(*) FROM Providers " + where + ";";
        if (enabledOnly.HasValue) ccmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        // List order: creation order (CreatedAt), NOT Priority/Name — the user
        // asked for providers in the order they were added.
        qcmd.CommandText = "SELECT * FROM Providers " + where + " ORDER BY CreatedAt ASC, ROWID ASC LIMIT $skip, $take;";
        if (enabledOnly.HasValue) qcmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Provider> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return new PagedResult<Provider> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<Provider>> GetAllEnabledAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Providers WHERE IsEnabled = 1 ORDER BY Priority ASC, DisplayName ASC;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Provider> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<Provider?> FindByNormalizedUrlAsync(NormalizedUrl normalizedUrl, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Providers WHERE NormalizedBaseUrl = $url LIMIT 1;";
        cmd.Parameters.AddWithValue("$url", normalizedUrl.NormalizedValue);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<Provider?> FindByFingerprintAsync(Fingerprint fingerprint, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Providers WHERE Fingerprint = $fp LIMIT 1;";
        cmd.Parameters.AddWithValue("$fp", fingerprint.Value);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Providers WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<Provider> AddAsync(Provider provider, CancellationToken ct = default)
    {
        Guard.NotNull(provider, nameof(provider));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Providers (Id,Name,DisplayName,BaseUrl,NormalizedBaseUrl,AdapterType,CustomAdapterConfig,Description,DefaultModelId,Priority,IsEnabled,MaxRequestsPerMinute,Fingerprint,PreferredProxyId,PreferDirect,CatalogId,PrimaryBaseUrlTag,CreatedAt,UpdatedAt)
            VALUES ($Id,$Name,$DisplayName,$BaseUrl,$NormalizedBaseUrl,$AdapterType,$CustomAdapterConfig,$Description,$DefaultModelId,$Priority,$IsEnabled,$MaxRequestsPerMinute,$Fingerprint,$PreferredProxyId,$PreferDirect,$CatalogId,$PrimaryBaseUrlTag,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, provider);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return provider;
    }

    public async Task<Provider> UpdateAsync(Provider provider, CancellationToken ct = default)
    {
        Guard.NotNull(provider, nameof(provider));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Providers SET Name=$Name,DisplayName=$DisplayName,BaseUrl=$BaseUrl,NormalizedBaseUrl=$NormalizedBaseUrl,
                AdapterType=$AdapterType,CustomAdapterConfig=$CustomAdapterConfig,Description=$Description,DefaultModelId=$DefaultModelId,
                Priority=$Priority,IsEnabled=$IsEnabled,MaxRequestsPerMinute=$MaxRequestsPerMinute,Fingerprint=$Fingerprint,
                PreferredProxyId=$PreferredProxyId,PreferDirect=$PreferDirect,CatalogId=$CatalogId,PrimaryBaseUrlTag=$PrimaryBaseUrlTag,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, provider);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return provider;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Providers WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Expression<Func<Provider, bool>>? predicate = null, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Providers;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    internal static Provider Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        string name = ReadString(r["Name"])!;
        string displayName = ReadString(r["DisplayName"])!;
        string baseUrl = ReadString(r["BaseUrl"])!;
        string normalizedBaseUrl = ReadString(r["NormalizedBaseUrl"])!;
        ProviderAdapterType adapterType = ReadEnum<ProviderAdapterType>(r["AdapterType"]);
        string? customAdapterConfig = ReadString(r["CustomAdapterConfig"]);
        string? description = ReadString(r["Description"]);
        string? defaultModelId = ReadString(r["DefaultModelId"]);
        int priority = ReadInt(r["Priority"]);
        bool isEnabled = ReadBool(r["IsEnabled"]);
        int? maxRequestsPerMinute = ReadIntOrNull(r["MaxRequestsPerMinute"]);
        Fingerprint fingerprint = Fingerprint.FromHex(ReadString(r["Fingerprint"])!);
        Guid? preferredProxyId = ReadGuidOrNull(r["PreferredProxyId"]);
        // PreferDirect was added in V009 — tolerate pre-migration readers.
        bool preferDirect = false;
        try { preferDirect = HasColumn(r, "PreferDirect") && ReadBool(r["PreferDirect"]); }
        catch { preferDirect = false; }
        // Repair legacy DirectSentinel rows on read too (belt + suspenders with V009).
        if (preferredProxyId.HasValue && preferredProxyId.Value.ToString("N").Equals("000000000000000000000000000000d1", StringComparison.OrdinalIgnoreCase))
        {
            preferredProxyId = null;
            preferDirect = true;
        }
        // CatalogId was added in V010 — tolerate pre-migration readers.
        string? catalogId = null;
        try { catalogId = HasColumn(r, "CatalogId") ? ReadString(r["CatalogId"]) : null; }
        catch { catalogId = null; }
        // PrimaryBaseUrlTag was added in V017 — tolerate pre-migration readers.
        string? primaryTag = null;
        try { primaryTag = HasColumn(r, "PrimaryBaseUrlTag") ? ReadString(r["PrimaryBaseUrlTag"]) : null; }
        catch { primaryTag = null; }
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        // NOTE: be defensive — a corrupted BaseUrl must not take down the whole provider list.
        // V007 repairs known corruptions at startup; this is the last line of defense.
        if (!NormalizedUrl.TryParse(baseUrl, out NormalizedUrl nu))
            nu = NormalizedUrl.Parse("https://invalid.local");
        Provider p = (Provider)Activator.CreateInstance(typeof(Provider), true)!;
        typeof(Provider).GetProperty(nameof(Provider.Id))!.SetValue(p, id);
        typeof(Provider).GetProperty(nameof(Provider.Name))!.SetValue(p, name);
        typeof(Provider).GetProperty(nameof(Provider.DisplayName))!.SetValue(p, displayName);
        typeof(Provider).GetProperty(nameof(Provider.BaseUrl))!.SetValue(p, nu);
        typeof(Provider).GetProperty(nameof(Provider.AdapterType))!.SetValue(p, adapterType);
        typeof(Provider).GetProperty(nameof(Provider.CustomAdapterConfigJson))!.SetValue(p, customAdapterConfig);
        typeof(Provider).GetProperty(nameof(Provider.Description))!.SetValue(p, description);
        typeof(Provider).GetProperty(nameof(Provider.DefaultModelId))!.SetValue(p, defaultModelId);
        typeof(Provider).GetProperty(nameof(Provider.Priority))!.SetValue(p, priority);
        typeof(Provider).GetProperty(nameof(Provider.IsEnabled))!.SetValue(p, isEnabled);
        typeof(Provider).GetProperty(nameof(Provider.MaxRequestsPerMinute))!.SetValue(p, maxRequestsPerMinute);
        typeof(Provider).GetProperty(nameof(Provider.Fingerprint))!.SetValue(p, fingerprint);
        typeof(Provider).GetProperty(nameof(Provider.PreferredProxyId))!.SetValue(p, preferredProxyId);
        typeof(Provider).GetProperty(nameof(Provider.PreferDirect))!.SetValue(p, preferDirect);
        typeof(Provider).GetProperty(nameof(Provider.CatalogId))!.SetValue(p, catalogId);
        try { typeof(Provider).GetProperty(nameof(Provider.PrimaryBaseUrlTag))!.SetValue(p, primaryTag); } catch { }
        typeof(Provider).GetProperty(nameof(Provider.CreatedAt))!.SetValue(p, createdAt);
        typeof(Provider).GetProperty(nameof(Provider.UpdatedAt))!.SetValue(p, updatedAt);
        return p;
    }

    private static void AddParameters(SqliteCommand cmd, Provider p)
    {
        cmd.Parameters.AddWithValue("$Id", p.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$Name", p.Name);
        cmd.Parameters.AddWithValue("$DisplayName", p.DisplayName);
        cmd.Parameters.AddWithValue("$BaseUrl", p.BaseUrl.OriginalValue);
        cmd.Parameters.AddWithValue("$NormalizedBaseUrl", p.BaseUrl.NormalizedValue);
        cmd.Parameters.AddWithValue("$AdapterType", (int)p.AdapterType);
        cmd.Parameters.AddWithValue("$CustomAdapterConfig", (object?)p.CustomAdapterConfigJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Description", (object?)p.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$DefaultModelId", (object?)p.DefaultModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Priority", p.Priority);
        cmd.Parameters.AddWithValue("$IsEnabled", p.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$MaxRequestsPerMinute", (object?)p.MaxRequestsPerMinute ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Fingerprint", p.Fingerprint.Value);
        cmd.Parameters.AddWithValue("$PreferredProxyId", p.PreferredProxyId.HasValue ? p.PreferredProxyId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$PreferDirect", p.PreferDirect ? 1 : 0);
        cmd.Parameters.AddWithValue("$CatalogId", (object?)p.CatalogId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$PrimaryBaseUrlTag", (object?)p.PrimaryBaseUrlTag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$CreatedAt", p.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", p.UpdatedAt.ToDb());
    }
}
