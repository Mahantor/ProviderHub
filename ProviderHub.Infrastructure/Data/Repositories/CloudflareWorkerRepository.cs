using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class CloudflareWorkerRepository : ICloudflareWorkerRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public CloudflareWorkerRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<CloudflareWorker?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM CloudflareWorkers WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<PagedResult<CloudflareWorker>> GetPagedAsync(int pageNumber, int pageSize, bool? enabledOnly = null,
        string? searchTerm = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        string where = "WHERE 1=1 " + (enabledOnly.HasValue ? "AND IsEnabled = $e " : "")
                     + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (Name LIKE $s ESCAPE '!' OR WorkerUrl LIKE $s ESCAPE '!' OR WorkerScriptName LIKE $s ESCAPE '!') " : "");
        ccmd.CommandText = "SELECT COUNT(*) FROM CloudflareWorkers " + where + ";";
        if (enabledOnly.HasValue) ccmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM CloudflareWorkers " + where + " ORDER BY Name ASC LIMIT $skip, $take;";
        if (enabledOnly.HasValue) qcmd.Parameters.AddWithValue("$e", enabledOnly.Value ? 1 : 0);
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<CloudflareWorker> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return new PagedResult<CloudflareWorker> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<CloudflareWorker>> GetAllEnabledAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM CloudflareWorkers WHERE IsEnabled = 1 ORDER BY Name ASC;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<CloudflareWorker> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM CloudflareWorkers WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<CloudflareWorker> AddAsync(CloudflareWorker worker, CancellationToken ct = default)
    {
        Guard.NotNull(worker, nameof(worker));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CloudflareWorkers (Id,Name,WorkerUrl,TokenStorageReference,TokenStorageBackend,AccountId,ZoneId,WorkerScriptName,HealthCheckIntervalSec,ExpectedHealthResponse,MaxConcurrentConn,RoutingMode,LastHealthCheckAt,LastHealthStatus,LastHealthLatencyMs,IsEnabled,CreatedAt,UpdatedAt)
            VALUES ($Id,$Name,$WorkerUrl,$TokenStorageReference,$TokenStorageBackend,$AccountId,$ZoneId,$WorkerScriptName,$HealthCheckIntervalSec,$ExpectedHealthResponse,$MaxConcurrentConn,$RoutingMode,$LastHealthCheckAt,$LastHealthStatus,$LastHealthLatencyMs,$IsEnabled,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, worker);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return worker;
    }

    public async Task<CloudflareWorker> UpdateAsync(CloudflareWorker worker, CancellationToken ct = default)
    {
        Guard.NotNull(worker, nameof(worker));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE CloudflareWorkers SET Name=$Name,WorkerUrl=$WorkerUrl,TokenStorageReference=$TokenStorageReference,
                TokenStorageBackend=$TokenStorageBackend,AccountId=$AccountId,ZoneId=$ZoneId,WorkerScriptName=$WorkerScriptName,
                HealthCheckIntervalSec=$HealthCheckIntervalSec,ExpectedHealthResponse=$ExpectedHealthResponse,
                MaxConcurrentConn=$MaxConcurrentConn,RoutingMode=$RoutingMode,LastHealthCheckAt=$LastHealthCheckAt,
                LastHealthStatus=$LastHealthStatus,LastHealthLatencyMs=$LastHealthLatencyMs,IsEnabled=$IsEnabled,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, worker);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return worker;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM CloudflareWorkers WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM CloudflareWorkers;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    internal static CloudflareWorker Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        string name = ReadString(r["Name"])!;
        string workerUrl = ReadString(r["WorkerUrl"])!;
        string? tokenStorageReference = ReadString(r["TokenStorageReference"]);
        SecureStorageBackend tokenStorageBackend = ReadEnum<SecureStorageBackend>(r["TokenStorageBackend"]);
        string? accountId = ReadString(r["AccountId"]);
        string? zoneId = ReadString(r["ZoneId"]);
        string? workerScriptName = ReadString(r["WorkerScriptName"]);
        int? healthCheckIntervalSec = ReadIntOrNull(r["HealthCheckIntervalSec"]);
        string? expectedHealthResponse = ReadString(r["ExpectedHealthResponse"]);
        int? maxConcurrentConn = ReadIntOrNull(r["MaxConcurrentConn"]);
        WorkerRoutingMode routingMode = ReadEnum<WorkerRoutingMode>(r["RoutingMode"]);
        DateTimeOffset? lastHealthCheckAt = r["LastHealthCheckAt"] is DBNull ? null : ReadDateTimeOffset(r["LastHealthCheckAt"]);
        TestStatus? lastHealthStatus = ReadEnumOrNull<TestStatus>(r["LastHealthStatus"]);
        LatencyMilliseconds? lastHealthLatency = ReadIntOrNull(r["LastHealthLatencyMs"]) is int ll ? new LatencyMilliseconds(ll) : null;
        bool isEnabled = ReadBool(r["IsEnabled"]);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        CloudflareWorker w = (CloudflareWorker)Activator.CreateInstance(typeof(CloudflareWorker), true)!;
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.Id))!.SetValue(w, id);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.Name))!.SetValue(w, name);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.WorkerUrl))!.SetValue(w, workerUrl);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.StorageReference))!.SetValue(w, tokenStorageReference);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.TokenStorageBackend))!.SetValue(w, tokenStorageBackend);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.AccountId))!.SetValue(w, accountId);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.ZoneId))!.SetValue(w, zoneId);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.WorkerScriptName))!.SetValue(w, workerScriptName);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.HealthCheckIntervalSeconds))!.SetValue(w, healthCheckIntervalSec);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.ExpectedHealthCheckResponse))!.SetValue(w, expectedHealthResponse);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.MaxConcurrentConnections))!.SetValue(w, maxConcurrentConn);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.RoutingMode))!.SetValue(w, routingMode);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.LastHealthCheckAt))!.SetValue(w, lastHealthCheckAt);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.LastHealthStatus))!.SetValue(w, lastHealthStatus);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.LastHealthLatency))!.SetValue(w, lastHealthLatency);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.IsEnabled))!.SetValue(w, isEnabled);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.CreatedAt))!.SetValue(w, createdAt);
        typeof(CloudflareWorker).GetProperty(nameof(CloudflareWorker.UpdatedAt))!.SetValue(w, updatedAt);
        return w;
    }

    private static void AddParameters(SqliteCommand cmd, CloudflareWorker w)
    {
        cmd.Parameters.AddWithValue("$Id", w.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$Name", w.Name);
        cmd.Parameters.AddWithValue("$WorkerUrl", w.WorkerUrl);
        cmd.Parameters.AddWithValue("$TokenStorageReference", (object?)w.StorageReference ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$TokenStorageBackend", (int)w.TokenStorageBackend);
        cmd.Parameters.AddWithValue("$AccountId", (object?)w.AccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ZoneId", (object?)w.ZoneId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$WorkerScriptName", (object?)w.WorkerScriptName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$HealthCheckIntervalSec", (object?)w.HealthCheckIntervalSeconds ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ExpectedHealthResponse", (object?)w.ExpectedHealthCheckResponse ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$MaxConcurrentConn", (object?)w.MaxConcurrentConnections ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$RoutingMode", (int)w.RoutingMode);
        cmd.Parameters.AddWithValue("$LastHealthCheckAt", w.LastHealthCheckAt.HasValue ? w.LastHealthCheckAt.Value.ToDb() : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastHealthStatus", w.LastHealthStatus.HasValue ? (int)w.LastHealthStatus.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastHealthLatencyMs", w.LastHealthLatency.HasValue ? w.LastHealthLatency.Value.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$IsEnabled", w.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$CreatedAt", w.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", w.UpdatedAt.ToDb());
    }
}
