using System.Linq.Expressions;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProviderRepository
{
    Task<Provider?> GetByIdAsync(Guid id, bool includeApiKeys = false, CancellationToken ct = default);
    Task<PagedResult<Provider>> GetPagedAsync(int pageNumber, int pageSize, string? searchTerm = null, bool? enabledOnly = null, CancellationToken ct = default);
    Task<IReadOnlyList<Provider>> GetAllEnabledAsync(CancellationToken ct = default);
    Task<Provider?> FindByNormalizedUrlAsync(NormalizedUrl normalizedUrl, CancellationToken ct = default);
    Task<Provider?> FindByFingerprintAsync(Fingerprint fingerprint, CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct = default);
    Task<Provider> AddAsync(Provider provider, CancellationToken ct = default);
    Task<Provider> UpdateAsync(Provider provider, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> CountAsync(Expression<Func<Provider, bool>>? predicate = null, CancellationToken ct = default);
}
