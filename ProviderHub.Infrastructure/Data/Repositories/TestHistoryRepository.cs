using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class TestHistoryRepository : ITestHistoryRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public TestHistoryRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<TestHistoryEntry?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM TestHistory WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<PagedResult<TestHistoryEntry>> GetPagedAsync(int pageNumber, int pageSize,
        Guid? providerId = null, Guid? apiKeyId = null, Guid? proxyId = null, Guid? cloudflareWorkerId = null,
        TestType? testType = null, TestStatus? status = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        List<string> conditions = new() { "1=1" };
        if (providerId.HasValue) conditions.Add("ProviderId = $pid");
        if (apiKeyId.HasValue) conditions.Add("ApiKeyId = $aid");
        if (proxyId.HasValue) conditions.Add("ProxyId = $prid");
        if (cloudflareWorkerId.HasValue) conditions.Add("CloudflareWorkerId = $cfid");
        if (testType.HasValue) conditions.Add("TestType = $tt");
        if (status.HasValue) conditions.Add("Status = $st");
        if (from.HasValue) conditions.Add("StartedAt >= $from");
        if (to.HasValue) conditions.Add("StartedAt <= $to");
        string where = "WHERE " + string.Join(" AND ", conditions);
        ccmd.CommandText = "SELECT COUNT(*) FROM TestHistory " + where + ";";
        AddFilterParams(ccmd, providerId, apiKeyId, proxyId, cloudflareWorkerId, testType, status, from, to);
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM TestHistory " + where + " ORDER BY StartedAt DESC, Id DESC LIMIT $skip, $take;";
        AddFilterParams(qcmd, providerId, apiKeyId, proxyId, cloudflareWorkerId, testType, status, from, to);
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<TestHistoryEntry> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return new PagedResult<TestHistoryEntry> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<TestHistoryEntry>> GetRecentForEntityAsync(Guid entityId, TestType forType, int limit = 50, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        string idCol = forType switch
        {
            TestType.Provider => "ProviderId",
            TestType.ApiKey => "ApiKeyId",
            TestType.Proxy => "ProxyId",
            TestType.CloudflareWorker => "CloudflareWorkerId",
            _ => "ProviderId"
        };
        cmd.CommandText = $"SELECT * FROM TestHistory WHERE {idCol} = $eid AND TestType = $tt ORDER BY StartedAt DESC, Id DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$eid", entityId.ToString("N"));
        cmd.Parameters.AddWithValue("$tt", (int)forType);
        cmd.Parameters.AddWithValue("$lim", Math.Clamp(limit, 1, 1000));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<TestHistoryEntry> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<long> AddAsync(TestHistoryEntry entry, CancellationToken ct = default)
    {
        Guard.NotNull(entry, nameof(entry));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO TestHistory (ProviderId,ApiKeyId,ProxyId,CloudflareWorkerId,TestType,Status,ErrorCategory,SanitizedErrorMessage,LatencyMs,HttpResponseCode,RateLimitRemaining,RateLimitResetSec,DiscoveredModelCount,StartedAt,FinishedAt)
            VALUES ($ProviderId,$ApiKeyId,$ProxyId,$CloudflareWorkerId,$TestType,$Status,$ErrorCategory,$SanitizedErrorMessage,$LatencyMs,$HttpResponseCode,$RateLimitRemaining,$RateLimitResetSec,$DiscoveredModelCount,$StartedAt,$FinishedAt);
            SELECT last_insert_rowid();
            """;
        AddParameters(cmd, entry);
        object? result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        long id = result != null ? Convert.ToInt64(result) : 0;
        typeof(TestHistoryEntry).GetProperty(nameof(TestHistoryEntry.Id))!.SetValue(entry, id);
        return id;
    }

    public async Task<int> PurgeOldEntriesOlderThan(DateTimeOffset olderThan, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM TestHistory WHERE StartedAt < $cutoff;";
        cmd.Parameters.AddWithValue("$cutoff", olderThan.ToDb());
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Guid? providerId = null, Guid? apiKeyId = null, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        List<string> conditions = new() { "1=1" };
        if (providerId.HasValue) conditions.Add("ProviderId = $pid");
        if (apiKeyId.HasValue) conditions.Add("ApiKeyId = $aid");
        string where = "WHERE " + string.Join(" AND ", conditions);
        cmd.CommandText = "SELECT COUNT(*) FROM TestHistory " + where + ";";
        if (providerId.HasValue) cmd.Parameters.AddWithValue("$pid", providerId.Value.ToString("N"));
        if (apiKeyId.HasValue) cmd.Parameters.AddWithValue("$aid", apiKeyId.Value.ToString("N"));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    private static void AddFilterParams(SqliteCommand cmd, Guid? providerId, Guid? apiKeyId, Guid? proxyId, Guid? cloudflareWorkerId,
        TestType? testType, TestStatus? status, DateTimeOffset? from, DateTimeOffset? to)
    {
        if (providerId.HasValue) cmd.Parameters.AddWithValue("$pid", providerId.Value.ToString("N"));
        if (apiKeyId.HasValue) cmd.Parameters.AddWithValue("$aid", apiKeyId.Value.ToString("N"));
        if (proxyId.HasValue) cmd.Parameters.AddWithValue("$prid", proxyId.Value.ToString("N"));
        if (cloudflareWorkerId.HasValue) cmd.Parameters.AddWithValue("$cfid", cloudflareWorkerId.Value.ToString("N"));
        if (testType.HasValue) cmd.Parameters.AddWithValue("$tt", (int)testType.Value);
        if (status.HasValue) cmd.Parameters.AddWithValue("$st", (int)status.Value);
        if (from.HasValue) cmd.Parameters.AddWithValue("$from", from.Value.ToDb());
        if (to.HasValue) cmd.Parameters.AddWithValue("$to", to.Value.ToDb());
    }

    internal static TestHistoryEntry Map(SqliteDataReader r)
    {
        long id = ReadLong(r["Id"]);
        Guid? providerId = ReadGuidOrNull(r["ProviderId"]);
        Guid? apiKeyId = ReadGuidOrNull(r["ApiKeyId"]);
        Guid? proxyId = ReadGuidOrNull(r["ProxyId"]);
        Guid? cloudflareWorkerId = ReadGuidOrNull(r["CloudflareWorkerId"]);
        TestType testType = ReadEnum<TestType>(r["TestType"]);
        TestStatus status = ReadEnum<TestStatus>(r["Status"]);
        ErrorCategory? errorCategory = ReadEnumOrNull<ErrorCategory>(r["ErrorCategory"]);
        string? sanitizedErrorMessage = ReadString(r["SanitizedErrorMessage"]);
        int latencyMs = ReadInt(r["LatencyMs"]);
        int? httpResponseCode = ReadIntOrNull(r["HttpResponseCode"]);
        int? rateLimitRemaining = ReadIntOrNull(r["RateLimitRemaining"]);
        int? rateLimitResetSec = ReadIntOrNull(r["RateLimitResetSec"]);
        int? discoveredModelCount = ReadIntOrNull(r["DiscoveredModelCount"]);
        DateTimeOffset startedAt = ReadDateTimeOffset(r["StartedAt"]);
        DateTimeOffset finishedAt = ReadDateTimeOffset(r["FinishedAt"]);
        return TestHistoryEntry.FromPersisted(id, providerId, apiKeyId, proxyId, cloudflareWorkerId,
            testType, status, errorCategory, sanitizedErrorMessage, latencyMs,
            httpResponseCode, rateLimitRemaining, rateLimitResetSec, discoveredModelCount,
            startedAt, finishedAt);
    }

    private static void AddParameters(SqliteCommand cmd, TestHistoryEntry e)
    {
        cmd.Parameters.AddWithValue("$ProviderId", e.ProviderId.HasValue ? e.ProviderId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$ApiKeyId", e.ApiKeyId.HasValue ? e.ApiKeyId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$ProxyId", e.ProxyId.HasValue ? e.ProxyId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$CloudflareWorkerId", e.CloudflareWorkerId.HasValue ? e.CloudflareWorkerId.Value.ToString("N") : DBNull.Value);
        cmd.Parameters.AddWithValue("$TestType", (int)e.TestType);
        cmd.Parameters.AddWithValue("$Status", (int)e.Status);
        cmd.Parameters.AddWithValue("$ErrorCategory", e.ErrorCategory.HasValue ? (int)e.ErrorCategory.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$SanitizedErrorMessage", (object?)e.SanitizedErrorMessage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$LatencyMs", e.LatencyMs);
        cmd.Parameters.AddWithValue("$HttpResponseCode", (object?)e.HttpResponseCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$RateLimitRemaining", (object?)e.RateLimitRemaining ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$RateLimitResetSec", (object?)e.RateLimitResetSec ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$DiscoveredModelCount", (object?)e.DiscoveredModelCount ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$StartedAt", e.StartedAt.ToDb());
        cmd.Parameters.AddWithValue("$FinishedAt", e.FinishedAt.ToDb());
    }
}
