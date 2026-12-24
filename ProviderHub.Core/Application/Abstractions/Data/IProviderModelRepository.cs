using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IProviderModelRepository
{
    Task<ProviderModel?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ProviderModel>> GetAllByProviderAsync(Guid providerId, bool enabledOnly = false, CancellationToken ct = default);
    Task<ProviderModel?> FindByModelIdAsync(Guid providerId, string modelId, CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid providerId, string modelId, CancellationToken ct = default);
    Task<ProviderModel> AddAsync(ProviderModel model, CancellationToken ct = default);
    Task<ProviderModel> UpdateAsync(ProviderModel model, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> DeleteAllByProviderAsync(Guid providerId, CancellationToken ct = default);
    Task<int> CountAsync(Guid providerId, CancellationToken ct = default);
    Task<PagedResult<ProviderModel>> GetPagedByProviderAsync(Guid providerId, int pageNumber, int pageSize,
        string? searchTerm = null, CancellationToken ct = default);
}
