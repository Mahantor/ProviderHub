using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ApiKeyRepository : IApiKeyRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ApiKeyRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<ApiKey?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ApiKeys WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
        try { return Map(r); }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "ApiKey map failed for {Id} — row skipped.", id.ToString("N")[..8]);
            return null;
        }
    }

    public async Task<PagedResult<ApiKey>> GetPagedByProviderAsync(Guid providerId, int pageNumber, int pageSize,
        ApiKeyStatus? status = null, string? searchTerm = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        string where = "WHERE ProviderId = $pid " + (status.HasValue ? "AND Status = $s " : "")
                     + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (Label LIKE $st ESCAPE '!' OR TagsCsv LIKE $st ESCAPE '!') " : "");
        ccmd.CommandText = "SELECT COUNT(*) FROM ApiKeys " + where + ";";
        ccmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        if (status.HasValue) ccmd.Parameters.AddWithValue("$s", (int)status.Value);
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$st", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM ApiKeys " + where + " ORDER BY CreatedAt ASC, rowid ASC LIMIT $skip, $take;";
        qcmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        if (status.HasValue) qcmd.Parameters.AddWithValue("$s", (int)status.Value);
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$st", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ApiKey> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            try { items.Add(Map(r)); }
            catch (Exception mex) { Serilog.Log.Warning(mex, "Skipping unreadable ApiKey row."); }
        }
        return new PagedResult<ApiKey> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<ApiKey>> GetAllByProviderAsync(Guid providerId, ApiKeyStatus? status = null, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        string where = "WHERE ProviderId = $pid " + (status.HasValue ? "AND Status = $s " : "");
        cmd.CommandText = "SELECT * FROM ApiKeys " + where + " ORDER BY CreatedAt ASC, rowid ASC;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        if (status.HasValue) cmd.Parameters.AddWithValue("$s", (int)status.Value);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ApiKey> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            try { items.Add(Map(r)); }
            catch (Exception mex) { Serilog.Log.Warning(mex, "Skipping unreadable ApiKey row."); }
        }
        return items;
    }

    public async Task<IReadOnlyList<ApiKey>> GetAllActiveAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ApiKeys WHERE Status = $status ORDER BY CreatedAt DESC;";
        cmd.Parameters.AddWithValue("$status", (int)ApiKeyStatus.Active);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ApiKey> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            try { items.Add(Map(r)); }
            catch (Exception mex) { Serilog.Log.Warning(mex, "Skipping unreadable ApiKey row."); }
        }
        return items;
    }

    public async Task<(int Working, int Failed)> CountActiveByTestStatusAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(CASE WHEN LastTestStatus = $success THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN LastTestStatus = $failed THEN 1 ELSE 0 END), 0)
            FROM ApiKeys WHERE Status = $status;
            """;
        cmd.Parameters.AddWithValue("$success", (int)TestStatus.Success);
        cmd.Parameters.AddWithValue("$failed", (int)TestStatus.Failed);
        cmd.Parameters.AddWithValue("$status", (int)ApiKeyStatus.Active);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return (0, 0);
        return (Convert.ToInt32(r[0]), Convert.ToInt32(r[1]));
    }

    public async Task<bool> ExistsByFingerprintAsync(Guid providerId, Fingerprint fingerprint, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM ApiKeys WHERE ProviderId = $pid AND Fingerprint = $fp LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        cmd.Parameters.AddWithValue("$fp", fingerprint.Value);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<ApiKey?> FindByFingerprintAsync(Guid providerId, Fingerprint fingerprint, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ApiKeys WHERE ProviderId = $pid AND Fingerprint = $fp LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        cmd.Parameters.AddWithValue("$fp", fingerprint.Value);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM ApiKeys WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<ApiKey> AddAsync(ApiKey apiKey, CancellationToken ct = default)
    {
        Guard.NotNull(apiKey, nameof(apiKey));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ApiKeys (Id,ProviderId,Label,StorageReference,StorageBackend,Fingerprint,ModelOverride,UsageLimit,UsageCount,ExpiresAt,Status,LastTestedAt,LastTestStatus,LastLatencyMs,LastTestError,TagsCsv,Priority,CreatedAt,UpdatedAt)
            VALUES ($Id,$ProviderId,$Label,$StorageReference,$StorageBackend,$Fingerprint,$ModelOverride,$UsageLimit,$UsageCount,$ExpiresAt,$Status,$LastTestedAt,$LastTestStatus,$LastLatencyMs,$LastTestError,$TagsCsv,$Priority,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, apiKey);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return apiKey;
    }

    public async Task<ApiKey> UpdateAsync(ApiKey apiKey, CancellationToken ct = default)
    {
        Guard.NotNull(apiKey, nameof(apiKey));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ApiKeys SET ProviderId=$ProviderId,Label=$Label,StorageReference=$StorageReference,StorageBackend=$StorageBackend,
                Fingerprint=$Fingerprint,ModelOverride=$ModelOverride,UsageLimit=$UsageLimit,UsageCount=$UsageCount,
                ExpiresAt=$ExpiresAt,Status=$Status,LastTestedAt=$LastTestedAt,LastTestStatus=$LastTestStatus,
                LastLatencyMs=$LastLatencyMs,LastTestError=$LastTestError,TagsCsv=$TagsCsv,Priority=$Priority,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, apiKey);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return apiKey;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ApiKeys WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Expression<Func<ApiKey, bool>>? predicate = null, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ApiKeys;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    internal static ApiKey Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        if (id == Guid.Empty)
            throw new InvalidDataException("ApiKey row has an unreadable Id.");
        Guid providerId = ReadGuid(r["ProviderId"]);
        // NOTE: never return ThrowOnNull from here — callers (GetById, lists)
        // must never crash on one bad row. Guard every non-nullable read.
        string label = ReadString(r["Label"]) ?? "(unnamed)";
        string? storageReference = ReadString(r["StorageReference"]);
        SecureStorageBackend storageBackend = ReadEnum<SecureStorageBackend>(r["StorageBackend"]);
        string fpHex = ReadString(r["Fingerprint"]) ?? string.Empty;
        Fingerprint fingerprint;
        try { fingerprint = Fingerprint.FromHex(fpHex); }
        catch { fingerprint = Fingerprint.FromSha256("providerhub:v1:missing-fingerprint:" + id.ToString("N")); }
        string? modelOverride = ReadString(r["ModelOverride"]);
        int? usageLimit = ReadIntOrNull(r["UsageLimit"]);
        int usageCount = ReadInt(r["UsageCount"]);
        DateTimeOffset? expiresAt = r["ExpiresAt"] is DBNull ? null : ReadDateTimeOffset(r["ExpiresAt"]);
        ApiKeyStatus status = ReadEnum<ApiKeyStatus>(r["Status"]);
        DateTimeOffset? lastTestedAt = r["LastTestedAt"] is DBNull ? null : ReadDateTimeOffset(r["LastTestedAt"]);
        TestStatus? lastTestStatus = ReadEnumOrNull<TestStatus>(r["LastTestStatus"]);
        LatencyMilliseconds? lastLatency = ReadIntOrNull(r["LastLatencyMs"]) is int ll ? new LatencyMilliseconds(ll) : null;
        string? lastTestError = HasColumn(r, "LastTestError") ? ReadString(r["LastTestError"]) : null;
        string? tagsCsv = ReadString(r["TagsCsv"]);
        int priority = ReadInt(r["Priority"], 1);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        ApiKey ak = (ApiKey)Activator.CreateInstance(typeof(ApiKey), true)!;
        typeof(ApiKey).GetProperty(nameof(ApiKey.Id))!.SetValue(ak, id);
        typeof(ApiKey).GetProperty(nameof(ApiKey.ProviderId))!.SetValue(ak, providerId);
        typeof(ApiKey).GetProperty(nameof(ApiKey.Label))!.SetValue(ak, label);
        typeof(ApiKey).GetProperty(nameof(ApiKey.StorageReference))!.SetValue(ak, storageReference);
        typeof(ApiKey).GetProperty(nameof(ApiKey.StorageBackend))!.SetValue(ak, storageBackend);
        typeof(ApiKey).GetProperty(nameof(ApiKey.Fingerprint))!.SetValue(ak, fingerprint);
        typeof(ApiKey).GetProperty(nameof(ApiKey.ModelOverride))!.SetValue(ak, modelOverride);
        typeof(ApiKey).GetProperty(nameof(ApiKey.UsageLimit))!.SetValue(ak, usageLimit);
        typeof(ApiKey).GetProperty(nameof(ApiKey.UsageCount))!.SetValue(ak, usageCount);
        typeof(ApiKey).GetProperty(nameof(ApiKey.ExpiresAt))!.SetValue(ak, expiresAt);
        typeof(ApiKey).GetProperty(nameof(ApiKey.Status))!.SetValue(ak, status);
        typeof(ApiKey).GetProperty(nameof(ApiKey.LastTestedAt))!.SetValue(ak, lastTestedAt);
        typeof(ApiKey).GetProperty(nameof(ApiKey.LastTestStatus))!.SetValue(ak, lastTestStatus);
        typeof(ApiKey).GetProperty(nameof(ApiKey.LastLatency))!.SetValue(ak, lastLatency);
        typeof(ApiKey).GetProperty(nameof(ApiKey.LastTestError))!.SetValue(ak, lastTestError);
        typeof(ApiKey).GetProperty(nameof(ApiKey.TagsCsv))!.SetValue(ak, tagsCsv);
        typeof(ApiKey).GetProperty(nameof(ApiKey.Priority))!.SetValue(ak, priority);
        typeof(ApiKey).GetProperty(nameof(ApiKey.CreatedAt))!.SetValue(ak, createdAt);
        typeof(ApiKey).GetProperty(nameof(ApiKey.UpdatedAt))!.SetValue(ak, updatedAt);
        return ak;
    }

    private static void AddParameters(SqliteCommand cmd, ApiKey ak)
    {
        cmd.Parameters.AddWithValue("$Id", ak.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$ProviderId", ak.ProviderId.ToString("N"));
        cmd.Parameters.AddWithValue("$Label", ak.Label);
        cmd.Parameters.AddWithValue("$StorageReference", (object?)ak.StorageReference ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$StorageBackend", (int)ak.StorageBackend);
        cmd.Parameters.AddWithValue("$Fingerprint", ak.Fingerprint.Value);
        cmd.Parameters.AddWithValue("$ModelOverride", (object?)ak.ModelOverride ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$UsageLimit", (object?)ak.UsageLimit ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$UsageCount", ak.UsageCount);
        cmd.Parameters.AddWithValue("$ExpiresAt", ak.ExpiresAt.HasValue ? ak.ExpiresAt.Value.ToDb() : DBNull.Value);
        cmd.Parameters.AddWithValue("$Status", (int)ak.Status);
        cmd.Parameters.AddWithValue("$LastTestedAt", ak.LastTestedAt.HasValue ? ak.LastTestedAt.Value.ToDb() : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestStatus", ak.LastTestStatus.HasValue ? (int)ak.LastTestStatus.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastLatencyMs", ak.LastLatency.HasValue ? ak.LastLatency.Value.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestError", (object?)ak.LastTestError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$TagsCsv", (object?)ak.TagsCsv ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$Priority", ak.Priority);
        cmd.Parameters.AddWithValue("$CreatedAt", ak.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", ak.UpdatedAt.ToDb());
    }
}
