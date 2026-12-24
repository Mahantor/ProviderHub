using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProviderBaseUrlRepository
{
    Task<ProviderBaseUrl?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ProviderBaseUrl>> GetAllByProviderAsync(Guid providerId, CancellationToken ct = default);
    Task<ProviderBaseUrl?> FindByUrlAsync(Guid providerId, NormalizedUrl url, CancellationToken ct = default);
    Task<ProviderBaseUrl> AddAsync(ProviderBaseUrl entry, CancellationToken ct = default);
    Task<ProviderBaseUrl> UpdateAsync(ProviderBaseUrl entry, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> DeleteAllByProviderAsync(Guid providerId, CancellationToken ct = default);
    Task<int> CountAsync(Guid providerId, CancellationToken ct = default);
}
