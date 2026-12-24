using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProviderModelRepository : IProviderModelRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProviderModelRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<ProviderModel?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderModels WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<IReadOnlyList<ProviderModel>> GetAllByProviderAsync(Guid providerId, bool enabledOnly = false, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderModels WHERE ProviderId = $pid " + (enabledOnly ? "AND IsEnabled = 1 " : "") + "ORDER BY ModelId ASC;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProviderModel> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return items;
    }

    public async Task<ProviderModel?> FindByModelIdAsync(Guid providerId, string modelId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProviderModels WHERE ProviderId = $pid AND ModelId = $mid LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        cmd.Parameters.AddWithValue("$mid", modelId);
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? Map(r) : null;
    }

    public async Task<bool> ExistsAsync(Guid providerId, string modelId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM ProviderModels WHERE ProviderId = $pid AND ModelId = $mid LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        cmd.Parameters.AddWithValue("$mid", modelId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<ProviderModel> AddAsync(ProviderModel model, CancellationToken ct = default)
    {
        Guard.NotNull(model, nameof(model));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ProviderModels (Id,ProviderId,ModelId,DisplayName,IsSynced,IsEnabled,SupportedEndpointsCsv,SupportsVision,IsFree,ContextWindowOverride,IsHidden,LastTestStatus,LastLatencyMs,LastTestedAt,LastTestError,CreatedAt,UpdatedAt)
            VALUES ($Id,$ProviderId,$ModelId,$DisplayName,$IsSynced,$IsEnabled,$SupportedEndpointsCsv,$SupportsVision,$IsFree,$ContextWindowOverride,$IsHidden,$LastTestStatus,$LastLatencyMs,$LastTestedAt,$LastTestError,$CreatedAt,$UpdatedAt);
            """;
        AddParameters(cmd, model);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return model;
    }

    public async Task<ProviderModel> UpdateAsync(ProviderModel model, CancellationToken ct = default)
    {
        Guard.NotNull(model, nameof(model));
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ProviderModels SET ModelId=$ModelId,DisplayName=$DisplayName,IsSynced=$IsSynced,IsEnabled=$IsEnabled,
                SupportedEndpointsCsv=$SupportedEndpointsCsv,SupportsVision=$SupportsVision,IsFree=$IsFree,
                ContextWindowOverride=$ContextWindowOverride,IsHidden=$IsHidden,LastTestStatus=$LastTestStatus,LastLatencyMs=$LastLatencyMs,
                LastTestedAt=$LastTestedAt,LastTestError=$LastTestError,UpdatedAt=$UpdatedAt
            WHERE Id=$Id;
            """;
        AddParameters(cmd, model);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return model;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProviderModels WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> DeleteAllByProviderAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProviderModels WHERE ProviderId = $pid;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(Guid providerId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ProviderModels WHERE ProviderId = $pid;";
        cmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    public async Task<PagedResult<ProviderModel>> GetPagedByProviderAsync(Guid providerId, int pageNumber, int pageSize,
        string? searchTerm = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 1000);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        string where = "WHERE ProviderId = $pid " + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (ModelId LIKE $s ESCAPE '!' OR DisplayName LIKE $s ESCAPE '!') " : "");
        using SqliteCommand ccmd = conn.CreateCommand();
        ccmd.CommandText = "SELECT COUNT(*) FROM ProviderModels " + where + ";";
        ccmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM ProviderModels " + where + " ORDER BY ModelId ASC LIMIT $skip, $take;";
        qcmd.Parameters.AddWithValue("$pid", providerId.ToString("N"));
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProviderModel> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(Map(r));
        return new PagedResult<ProviderModel> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    internal static ProviderModel Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        Guid providerId = ReadGuid(r["ProviderId"]);
        string modelId = ReadString(r["ModelId"])!;
        string? displayName = ReadString(r["DisplayName"]);
        bool isSynced = ReadBool(r["IsSynced"]);
        bool isEnabled = ReadBool(r["IsEnabled"]);
        string? endpointsCsv = ReadString(r["SupportedEndpointsCsv"]);
        bool supportsVision = ReadBool(r["SupportsVision"]);
        bool isFree = ReadBool(r["IsFree"]);
        int? contextWindow = ReadIntOrNull(r["ContextWindowOverride"]);
        // IsHidden added in V009 — tolerate pre-migration readers.
        bool isHidden = false;
        try { isHidden = HasColumn(r, "IsHidden") && ReadBool(r["IsHidden"]); }
        catch { isHidden = false; }
        TestStatus? lastStatus = ReadEnumOrNull<TestStatus>(r["LastTestStatus"]);
        int? lastLatency = ReadIntOrNull(r["LastLatencyMs"]);
        DateTimeOffset? lastTestedAt = r["LastTestedAt"] is DBNull ? null : ReadDateTimeOffset(r["LastTestedAt"]);
        string? lastError = ReadString(r["LastTestError"]);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);

        ProviderModel m = (ProviderModel)Activator.CreateInstance(typeof(ProviderModel), true)!;
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.Id))!.SetValue(m, id);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.ProviderId))!.SetValue(m, providerId);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.ModelId))!.SetValue(m, modelId);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.DisplayName))!.SetValue(m, displayName);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.IsSynced))!.SetValue(m, isSynced);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.IsEnabled))!.SetValue(m, isEnabled);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.SupportedEndpointsCsv))!.SetValue(m, endpointsCsv);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.SupportsVision))!.SetValue(m, supportsVision);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.IsFree))!.SetValue(m, isFree);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.ContextWindowOverride))!.SetValue(m, contextWindow);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.IsHidden))!.SetValue(m, isHidden);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.LastTestStatus))!.SetValue(m, lastStatus);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.LastLatencyMs))!.SetValue(m, lastLatency);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.LastTestedAt))!.SetValue(m, lastTestedAt);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.LastTestError))!.SetValue(m, lastError);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.CreatedAt))!.SetValue(m, createdAt);
        typeof(ProviderModel).GetProperty(nameof(ProviderModel.UpdatedAt))!.SetValue(m, updatedAt);
        return m;
    }

    private static void AddParameters(SqliteCommand cmd, ProviderModel m)
    {
        cmd.Parameters.AddWithValue("$Id", m.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$ProviderId", m.ProviderId.ToString("N"));
        cmd.Parameters.AddWithValue("$ModelId", m.ModelId);
        cmd.Parameters.AddWithValue("$DisplayName", (object?)m.DisplayName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$IsSynced", m.IsSynced ? 1 : 0);
        cmd.Parameters.AddWithValue("$IsEnabled", m.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$SupportedEndpointsCsv", (object?)m.SupportedEndpointsCsv ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$SupportsVision", m.SupportsVision ? 1 : 0);
        cmd.Parameters.AddWithValue("$IsFree", m.IsFree ? 1 : 0);
        cmd.Parameters.AddWithValue("$ContextWindowOverride", (object?)m.ContextWindowOverride ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$IsHidden", m.IsHidden ? 1 : 0);
        cmd.Parameters.AddWithValue("$LastTestStatus", m.LastTestStatus.HasValue ? (int)m.LastTestStatus.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastLatencyMs", (object?)m.LastLatencyMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestedAt", m.LastTestedAt.HasValue ? m.LastTestedAt.Value.ToDb() : DBNull.Value);
        cmd.Parameters.AddWithValue("$LastTestError", (object?)m.LastTestError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$CreatedAt", m.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", m.UpdatedAt.ToDb());
    }
}
