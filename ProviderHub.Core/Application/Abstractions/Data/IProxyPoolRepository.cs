using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProxyPoolRepository
{
    Task<ProxyPool?> GetByIdAsync(Guid id, bool includeMembers = true, CancellationToken ct = default);
    Task<IReadOnlyList<Proxy>> GetEnabledMembersAsync(Guid poolId, CancellationToken ct = default);
    Task<PagedResult<ProxyPool>> GetPagedAsync(int pageNumber, int pageSize, string? searchTerm = null, CancellationToken ct = default);
    Task<IReadOnlyList<ProxyPool>> GetAllAsync(bool includeMembers = true, CancellationToken ct = default);
    Task<ProxyPool?> GetDefaultPoolAsync(CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct = default);
    Task<ProxyPool> AddAsync(ProxyPool pool, CancellationToken ct = default);
    Task<ProxyPool> UpdateAsync(ProxyPool pool, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
}
