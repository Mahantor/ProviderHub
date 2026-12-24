using Microsoft.Data.Sqlite;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;
using static ProviderHub.Infrastructure.Data.Repositories.RepositoryHelpers;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal sealed class ProxyPoolRepository : IProxyPoolRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public ProxyPoolRepository(ISqliteConnectionFactory factory) => _factory = factory;

    public async Task<ProxyPool?> GetByIdAsync(Guid id, bool includeMembers = true, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProxyPools WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
        ProxyPool pool = Map(r);
        if (includeMembers)
        {
            await AttachMembersAsync(conn, pool, ct).ConfigureAwait(false);
        }
        return pool;
    }

    public async Task<PagedResult<ProxyPool>> GetPagedAsync(int pageNumber, int pageSize, string? searchTerm = null, CancellationToken ct = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 500);
        int skip = (pageNumber - 1) * pageSize;
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand ccmd = conn.CreateCommand();
        string where = "WHERE 1=1 " + (!string.IsNullOrWhiteSpace(searchTerm) ? "AND (Name LIKE $s ESCAPE '!' OR Description LIKE $s ESCAPE '!') " : "");
        ccmd.CommandText = "SELECT COUNT(*) FROM ProxyPools " + where + ";";
        if (!string.IsNullOrWhiteSpace(searchTerm)) ccmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        int total = Convert.ToInt32(await ccmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        using SqliteCommand qcmd = conn.CreateCommand();
        qcmd.CommandText = "SELECT * FROM ProxyPools " + where + " ORDER BY IsDefaultPool DESC, Name ASC LIMIT $skip, $take;";
        if (!string.IsNullOrWhiteSpace(searchTerm)) qcmd.Parameters.AddWithValue("$s", SafeLike(searchTerm));
        qcmd.Parameters.AddWithValue("$skip", skip);
        qcmd.Parameters.AddWithValue("$take", pageSize);
        await using SqliteDataReader r = await qcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProxyPool> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            ProxyPool pool = Map(r);
            await AttachMembersAsync(conn, pool, ct).ConfigureAwait(false);
            items.Add(pool);
        }
        return new PagedResult<ProxyPool> { Items = items, TotalCount = total, PageNumber = pageNumber, PageSize = pageSize };
    }

    public async Task<IReadOnlyList<ProxyPool>> GetAllAsync(bool includeMembers = true, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProxyPools ORDER BY IsDefaultPool DESC, Name ASC;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProxyPool> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            ProxyPool pool = Map(r);
            if (includeMembers) await AttachMembersAsync(conn, pool, ct).ConfigureAwait(false);
            items.Add(pool);
        }
        return items;
    }

    public async Task<IReadOnlyList<Proxy>> GetEnabledMembersAsync(Guid poolId, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.* FROM Proxies p
            INNER JOIN ProxyPoolMembers m ON m.ProxyId = p.Id
            WHERE m.ProxyPoolId = $pid AND m.IsActiveMember = 1 AND p.IsEnabled = 1
            ORDER BY m.MemberOrder ASC;
            """;
        cmd.Parameters.AddWithValue("$pid", poolId.ToString("N"));
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<Proxy> items = new();
        while (await r.ReadAsync(ct).ConfigureAwait(false)) items.Add(ProxyRepository.Map(r));
        return items;
    }

    public async Task<ProxyPool?> GetDefaultPoolAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM ProxyPools WHERE IsDefaultPool = 1 LIMIT 1;";
        await using SqliteDataReader r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
        ProxyPool pool = Map(r);
        await AttachMembersAsync(conn, pool, ct).ConfigureAwait(false);
        return pool;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM ProxyPools WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) != null;
    }

    public async Task<ProxyPool> AddAsync(ProxyPool pool, CancellationToken ct = default)
    {
        Guard.NotNull(pool, nameof(pool));
        await using SqliteConnection conn = _factory.Create();
        using var tx = conn.BeginTransaction();
        try
        {
            using (SqliteCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO ProxyPools (Id,Name,Description,PoolMode,IsDefaultPool,FailoverTimeoutMs,FailoverMaxRetries,FastestRefreshIntervalSec,CreatedAt,UpdatedAt)
                    VALUES ($Id,$Name,$Description,$PoolMode,$IsDefaultPool,$FailoverTimeoutMs,$FailoverMaxRetries,$FastestRefreshIntervalSec,$CreatedAt,$UpdatedAt);
                    """;
                AddParameters(cmd, pool);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await SaveMembersAsync(conn, pool, ct).ConfigureAwait(false);
            tx.Commit();
            return pool;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task<ProxyPool> UpdateAsync(ProxyPool pool, CancellationToken ct = default)
    {
        Guard.NotNull(pool, nameof(pool));
        await using SqliteConnection conn = _factory.Create();
        using var tx = conn.BeginTransaction();
        try
        {
            using (SqliteCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    UPDATE ProxyPools SET Name=$Name,Description=$Description,PoolMode=$PoolMode,IsDefaultPool=$IsDefaultPool,
                        FailoverTimeoutMs=$FailoverTimeoutMs,FailoverMaxRetries=$FailoverMaxRetries,
                        FastestRefreshIntervalSec=$FastestRefreshIntervalSec,UpdatedAt=$UpdatedAt
                    WHERE Id=$Id;
                    """;
                AddParameters(cmd, pool);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            using (SqliteCommand delCmd = conn.CreateCommand())
            {
                delCmd.CommandText = "DELETE FROM ProxyPoolMembers WHERE ProxyPoolId = $pid;";
                delCmd.Parameters.AddWithValue("$pid", pool.Id.ToString("N"));
                await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await SaveMembersAsync(conn, pool, ct).ConfigureAwait(false);
            tx.Commit();
            return pool;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ProxyPools WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString("N"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using SqliteConnection conn = _factory.Create();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ProxyPools;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    private static async Task AttachMembersAsync(SqliteConnection conn, ProxyPool pool, CancellationToken ct)
    {
        using SqliteCommand mcmd = conn.CreateCommand();
        mcmd.CommandText = "SELECT * FROM ProxyPoolMembers WHERE ProxyPoolId = $pid ORDER BY MemberOrder ASC;";
        mcmd.Parameters.AddWithValue("$pid", pool.Id.ToString("N"));
        await using SqliteDataReader mr = await mcmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ProxyPoolMember> members = new();
        while (await mr.ReadAsync(ct).ConfigureAwait(false))
        {
            members.Add(MapMember(mr));
        }
        typeof(ProxyPool).GetMethod("AttachLoadedMembers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(pool, new object[] { members });
    }

    private static async Task SaveMembersAsync(SqliteConnection conn, ProxyPool pool, CancellationToken ct)
    {
        foreach (ProxyPoolMember m in pool.Members)
        {
            using SqliteCommand mcmd = conn.CreateCommand();
            mcmd.CommandText = """
                INSERT INTO ProxyPoolMembers (ProxyPoolId,ProxyId,MemberOrder,Weight,IsActiveMember)
                VALUES ($ProxyPoolId,$ProxyId,$MemberOrder,$Weight,$IsActiveMember);
                """;
            mcmd.Parameters.AddWithValue("$ProxyPoolId", pool.Id.ToString("N"));
            mcmd.Parameters.AddWithValue("$ProxyId", m.ProxyId.ToString("N"));
            mcmd.Parameters.AddWithValue("$MemberOrder", m.MemberOrder);
            mcmd.Parameters.AddWithValue("$Weight", m.Weight);
            mcmd.Parameters.AddWithValue("$IsActiveMember", m.IsActiveMember ? 1 : 0);
            await mcmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    internal static ProxyPool Map(SqliteDataReader r)
    {
        Guid id = ReadGuid(r["Id"]);
        string name = ReadString(r["Name"])!;
        string? description = ReadString(r["Description"]);
        ProxyPoolMode mode = ReadEnum<ProxyPoolMode>(r["PoolMode"]);
        bool isDefaultPool = ReadBool(r["IsDefaultPool"]);
        int? failoverTimeoutMs = ReadIntOrNull(r["FailoverTimeoutMs"]);
        int? failoverMaxRetries = ReadIntOrNull(r["FailoverMaxRetries"]);
        int? fastestRefreshIntervalSec = ReadIntOrNull(r["FastestRefreshIntervalSec"]);
        DateTimeOffset createdAt = ReadDateTimeOffset(r["CreatedAt"]);
        DateTimeOffset updatedAt = ReadDateTimeOffset(r["UpdatedAt"]);
        ProxyPool p = (ProxyPool)Activator.CreateInstance(typeof(ProxyPool), true)!;
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.Id))!.SetValue(p, id);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.Name))!.SetValue(p, name);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.Description))!.SetValue(p, description);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.Mode))!.SetValue(p, mode);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.IsDefaultPool))!.SetValue(p, isDefaultPool);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.FailoverTimeoutMs))!.SetValue(p, failoverTimeoutMs);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.FailoverMaxRetries))!.SetValue(p, failoverMaxRetries);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.FastestRefreshIntervalSec))!.SetValue(p, fastestRefreshIntervalSec);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.CreatedAt))!.SetValue(p, createdAt);
        typeof(ProxyPool).GetProperty(nameof(ProxyPool.UpdatedAt))!.SetValue(p, updatedAt);
        return p;
    }

    internal static ProxyPoolMember MapMember(SqliteDataReader r)
    {
        Guid proxyPoolId = ReadGuid(r["ProxyPoolId"]);
        Guid proxyId = ReadGuid(r["ProxyId"]);
        int memberOrder = ReadInt(r["MemberOrder"]);
        int weight = ReadInt(r["Weight"]);
        bool isActiveMember = ReadBool(r["IsActiveMember"]);
        ProxyPoolMember m = (ProxyPoolMember)Activator.CreateInstance(typeof(ProxyPoolMember), true)!;
        typeof(ProxyPoolMember).GetProperty(nameof(ProxyPoolMember.ProxyPoolId))!.SetValue(m, proxyPoolId);
        typeof(ProxyPoolMember).GetProperty(nameof(ProxyPoolMember.ProxyId))!.SetValue(m, proxyId);
        typeof(ProxyPoolMember).GetProperty(nameof(ProxyPoolMember.MemberOrder))!.SetValue(m, memberOrder);
        typeof(ProxyPoolMember).GetProperty(nameof(ProxyPoolMember.Weight))!.SetValue(m, weight);
        typeof(ProxyPoolMember).GetProperty(nameof(ProxyPoolMember.IsActiveMember))!.SetValue(m, isActiveMember);
        return m;
    }

    private static void AddParameters(SqliteCommand cmd, ProxyPool p)
    {
        cmd.Parameters.AddWithValue("$Id", p.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$Name", p.Name);
        cmd.Parameters.AddWithValue("$Description", (object?)p.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$PoolMode", (int)p.Mode);
        cmd.Parameters.AddWithValue("$IsDefaultPool", p.IsDefaultPool ? 1 : 0);
        cmd.Parameters.AddWithValue("$FailoverTimeoutMs", (object?)p.FailoverTimeoutMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$FailoverMaxRetries", (object?)p.FailoverMaxRetries ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$FastestRefreshIntervalSec", (object?)p.FastestRefreshIntervalSec ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$CreatedAt", p.CreatedAt.ToDb());
        cmd.Parameters.AddWithValue("$UpdatedAt", p.UpdatedAt.ToDb());
    }
}
