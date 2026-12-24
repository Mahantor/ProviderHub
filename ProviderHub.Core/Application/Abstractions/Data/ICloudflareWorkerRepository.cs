using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface ICloudflareWorkerRepository
{
    Task<CloudflareWorker?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<CloudflareWorker>> GetPagedAsync(int pageNumber, int pageSize, bool? enabledOnly = null,
        string? searchTerm = null, CancellationToken ct = default);
    Task<IReadOnlyList<CloudflareWorker>> GetAllEnabledAsync(CancellationToken ct = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct = default);
    Task<CloudflareWorker> AddAsync(CloudflareWorker worker, CancellationToken ct = default);
    Task<CloudflareWorker> UpdateAsync(CloudflareWorker worker, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
}
