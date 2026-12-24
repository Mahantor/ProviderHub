using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProxyRepository : IProxyRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProxyRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<Proxy?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Proxies WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<PagedResult<Proxy>> GetPagedAsync(int pageNumber, int pageSize, ProxyType? type = null, string? countryIso = null,
        bool? enabledOnly = null, string? searchTerm = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        string where = "WHERE 1=1 " + (type.HasValue ? "AND ProxyType = $t " : "")
                     + (!string.IsNullOrWhiteSpace(countryIso) ? "AND CountryIso = $c " : "")
                     + (enabledOnly.HasValue ? "AND IsEnabled = $e " : "")
                     + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (Name LIKE $s ESCAPE '!' OR Host LIKE $s ESCAPE '!') " : "");
        ccmd.CommandText = "SELECT COUNT(*) FROM Proxies " + where + ";";
        if (type.HasValue) ccmd.Parameters.AddWithValue("$t", (int)type.Value);
        if (!string.IsNullOrWhiteSpace(countryIso)) ccmd.Parameters.AddWithValue("$c", countryIso);
        if (enabledOnly.HasValue) ccmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM Proxies " + where + " ORDER BY Priority ASC, Name ASC LIMIT $skip, $take;";
        if (type.HasValue) qcmd.Parameters.AddWithValue("$t", (int)type.Value);
        if (!string.IsNullOrWhiteSpace(countryIso)) qcmd.Parameters.AddWithValue("$c", countryIso);
        if (enabledOnly.HasValue) qcmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Proxy> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return new PagedResult<Proxy> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<Proxy>> GetAllEnabledAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Proxies WHERE IsEnabled = 1 ORDER BY Priority ASC, Name ASC;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Proxy> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<IReadOnlyList<Proxy>> GetByTypeAsync(ProxyType type, bool enabledOnly = true, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        string where = "WHERE ProxyType = $t " + (enabledOnly ? "AND IsEnabled = 1 " : "");
        cmd.CommandText = "SELECT * FROM Proxies " + where + " ORDER BY Priority ASC, Name ASC;";
        cmd.Parameters.AddWithValue("$t", (int)type);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Proxy> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<Proxy?> FindByFingerprintAsync(Fingerprint fingerprint, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Proxies WHERE Fingerprint = $fp LIMIT 1;";
        cmd.Parameters.AddWithValue("$fp", fingerprint.Value);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Proxies WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<Proxy> AddAsync(Proxy proxy, CancellationToken ct = default)
    {
        Guard.NotNull(proxy, nameof(proxy));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Proxies (Id,Name,ProxyType,Host,Port,AuthMethod,Username,PasswordStorageReference,PasswordStorageBackend,CloudflareWorkerId,CountryIso,IsEnabled,Priority,LastTestedAt,LastTestStatus,LastLatencyMs,LastTestError,BandwidthLimitBps,Fingerprint,CreatedAt,UpdatedAt)
            VALUES ($Id,$Name,$ProxyType,$Host,$Port,$AuthMethod,$Username,$PasswordStorageReference,$PasswordStorageBackend,$CloudflareWorkerId,$CountryIso,$IsEnabled,$Priority,$LastTestedAt,$LastTestStatus,$LastLatencyMs,$LastTestError,$BandwidthLimitBps,$Fingerprint,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, proxy);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return proxy;
    }

    public async Task<Proxy> UpdateAsync(Proxy proxy, CancellationToken ct = default)
    {
        Guard.NotNull(proxy, nameof(proxy));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Proxies SET Name=$Name,ProxyType=$ProxyType,Host=$Host,Port=$Port,AuthMethod=$AuthMethod,Username=$Username,
                PasswordStorageReference=$PasswordStorageReference,PasswordStorageBackend=$PasswordStorageBackend,
                CloudflareWorkerId=$CloudflareWorkerId,CountryIso=$CountryIso,IsEnabled=$IsEnabled,Priority=$Priority,
                LastTestedAt=$LastTestedAt,LastTestStatus=$LastTestStatus,LastLatencyMs=$LastLatencyMs,LastTestError=$LastTestError,
                BandwidthLimitBps=$BandwidthLimitBps,Fingerprint=$Fingerprint,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, proxy);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return proxy;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Proxies WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Expression<Func<Proxy, bool>>? predicate = null, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Proxies;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    internal static Proxy Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        string name = ReadString(r["Name"])!;
        ProxyType proxyType = ReadEnum<ProxyType>(r["ProxyType"]);
        string host = ReadString(r["Host"])!;
        int port = ReadInt(r["Port"]);
        ProxyAuthenticationMethod authMethod = ReadEnum<ProxyAuthenticationMethod>(r["AuthMethod"]);
        string? username = ReadString(r["Username"]);
        string? passwordStorageReference = ReadString(r["PasswordStorageReference"]);
        SecureStorageBackend passwordStorageBackend = ReadEnum<SecureStorageBackend>(r["PasswordStorageBackend"]);
        Guid? cloudflareWorkerId = ReadGuidOrNull(r["CloudflareWorkerId"]);
        string? countryIso = ReadString(r["CountryIso"]);
        bool isEnabled = ReadBool(r["IsEnabled"]);
        int priority = ReadInt(r["Priority"]);
        DateTimeOffset? lastTestedAt = r["LastTestedAt"] is DBNull ? null : ReadDateTimeOffset(r["LastTestedAt"]);
        TestStatus? lastTestStatus = ReadEnumOrNull<TestStatus>(r["LastTestStatus"]);
        LatencyMilliseconds? lastLatency = ReadIntOrNull(r["LastLatencyMs"]) is int ll ? new LatencyMilliseconds(ll) : null;
        // LastTestError added in V011 — tolerate pre-migration readers.
        string? lastTestError = null;
        try { lastTestError = HasColumn(r, "LastTestError") ? ReadString(r["LastTestError"]) : null; }
        catch { lastTestError = null; }
        long? bandwidthLimitBps = ReadLongOrNull(r["BandwidthLimitBps"]);
        Fingerprint fingerprint = Fingerprint.FromHex(ReadString(r["Fingerprint"])!);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        Proxy p = (Proxy)Activator.CreateInstance(typeof(Proxy), true)!;
        typeof(Proxy).GetProperty(nameof(Proxy.Id))!.SetValue(p, id);
        typeof(Proxy).GetProperty(nameof(Proxy.Name))!.SetValue(p, name);
        typeof(Proxy).GetProperty(nameof(Proxy.Type))!.SetValue(p, proxyType);
        typeof(Proxy).GetProperty(nameof(Proxy.Host))!.SetValue(p, host);
        typeof(Proxy).GetProperty(nameof(Proxy.Port))!.SetValue(p, port);
        typeof(Proxy).GetProperty(nameof(Proxy.AuthMethod))!.SetValue(p, authMethod);
        typeof(Proxy).GetProperty(nameof(Proxy.Username))!.SetValue(p, username);
        typeof(Proxy).GetProperty(nameof(Proxy.StorageReference))!.SetValue(p, passwordStorageReference);
        typeof(Proxy).GetProperty(nameof(Proxy.PasswordStorageBackend))!.SetValue(p, passwordStorageBackend);
        typeof(Proxy).GetProperty(nameof(Proxy.CloudflareWorkerId))!.SetValue(p, cloudflareWorkerId);
        typeof(Proxy).GetProperty(nameof(Proxy.CountryIso))!.SetValue(p, countryIso);
        typeof(Proxy).GetProperty(nameof(Proxy.IsEnabled))!.SetValue(p, isEnabled);
        typeof(Proxy).GetProperty(nameof(Proxy.Priority))!.SetValue(p, priority);
        typeof(Proxy).GetProperty(nameof(Proxy.LastTestedAt))!.SetValue(p, lastTestedAt);
        typeof(Proxy).GetProperty(nameof(Proxy.LastTestStatus))!.SetValue(p, lastTestStatus);
        typeof(Proxy).GetProperty(nameof(Proxy.LastLatency))!.SetValue(p, lastLatency);
        typeof(Proxy).GetProperty(nameof(Proxy.LastTestError))!.SetValue(p, lastTestError);
        typeof(Proxy).GetProperty(nameof(Proxy.BandwidthLimitBytesPerSec))!.SetValue(p, bandwidthLimitBps);
        typeof(Proxy).GetProperty(nameof(Proxy.Fingerprint))!.SetValue(p, fingerprint);
        typeof(Proxy).GetProperty(nameof(Proxy.CreatedAt))!.SetValue(p, createdAt);
        typeof(Proxy).GetProperty(nameof(Proxy.UpdatedAt))!.SetValue(p, updatedAt);
        return p;
    }

    private static void AddParameters(SqliteCommand cmd, Proxy p)
    {
        cmd.Parameters.AddWithValue("$Id", p.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$Name", p.Name);
        cmd.Parameters.AddWithValue("$ProxyType", (int)p.Type);
        cmd.Parameters.AddWithValue("$Host", p.Host);
        cmd.Parameters.AddWithValue("$Port", p.Port);
        cmd.Parameters.AddWithValue("$AuthMethod", (int)p.AuthMethod);
        cmd.Parameters.AddWithValue("$Username", (object?)p.Username ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$PasswordStorageReference", (object?)p.StorageReference ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$PasswordStorageBackend", (int)p.PasswordStorageBackend);
        cmd.Parameters.AddWithValue("$CloudflareWorkerId", p.CloudflareWorkerId.HasValue ? p.CloudflareWorkerId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$CountryIso", (object?)p.CountryIso ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$IsEnabled", p.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$Priority", p.Priority);
        cmd.Parameters.AddWithValue("$LastTestedAt", p.LastTestedAt.HasValue ? p.LastTestedAt.Value.ToDb() : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestStatus", p.LastTestStatus.HasValue ? (int)p.LastTestStatus.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastLatencyMs", p.LastLatency.HasValue ? p.LastLatency.Value.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestError", (object?)p.LastTestError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$BandwidthLimitBps", p.BandwidthLimitBytesPerSec.HasValue ? p.BandwidthLimitBytesPerSec.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$Fingerprint", p.Fingerprint.Value);
        cmd.Parameters.AddWithValue("$CreatedAt", p.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", p.UpdatedAt.ToDb());
    }
}
