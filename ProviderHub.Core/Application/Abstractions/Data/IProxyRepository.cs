using System.Linq.Expressions;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProxyRepository
{
    Task<Proxy?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<Proxy>> GetPagedAsync(int pageNumber, int pageSize, ProxyType? type = null, string? countryIso = null,
        bool? enabledOnly = null, string? searchTerm = null, CancellationToken ct = default);
    Task<IReadOnlyList<Proxy>> GetAllEnabledAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Proxy>> GetByTypeAsync(ProxyType type, bool enabledOnly = true, CancellationToken ct = default);
    Task<Proxy?> FindByFingerprintAsync(Fingerprint fingerprint, CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct = default);
    Task<Proxy> AddAsync(Proxy proxy, CancellationToken ct = default);
    Task<Proxy> UpdateAsync(Proxy proxy, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> CountAsync(Expression<Func<Proxy, bool>>? predicate = null, CancellationToken ct = default);
}
