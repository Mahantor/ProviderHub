using System.Linq.Expressions;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IApiKeyRepository
{
    Task<ApiKey?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<ApiKey>> GetPagedByProviderAsync(Guid providerId, int pageNumber, int pageSize,
        ApiKeyStatus? status = null, string? searchTerm = null, CancellationToken ct = default);
    Task<IReadOnlyList<ApiKey>> GetAllByProviderAsync(Guid providerId, ApiKeyStatus? status = null, CancellationToken ct = default);
    Task<IReadOnlyList<ApiKey>> GetAllActiveAsync(CancellationToken ct = default);
    Task<(int Working, int Failed)> CountActiveByTestStatusAsync(CancellationToken ct = default);
    Task<bool> ExistsByFingerprintAsync(Guid providerId, Fingerprint fingerprint, CancellationToken ct = default);
    Task<ApiKey?> FindByFingerprintAsync(Guid providerId, Fingerprint fingerprint, CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct = default);
    Task<ApiKey> AddAsync(ApiKey apiKey, CancellationToken ct = default);
    Task<ApiKey> UpdateAsync(ApiKey apiKey, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> CountAsync(Expression<Func<ApiKey, bool>>? predicate = null, CancellationToken ct = default);
}
