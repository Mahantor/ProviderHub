using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface ITestHistoryRepository
{
    Task<TestHistoryEntry?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<PagedResult<TestHistoryEntry>> GetPagedAsync(int pageNumber, int pageSize,
        Guid? providerId = null, Guid? apiKeyId = null, Guid? proxyId = null, Guid? cloudflareWorkerId = null,
        TestType? testType = null, TestStatus? status = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<TestHistoryEntry>> GetRecentForEntityAsync(Guid entityId, TestType forType, int limit = 50, CancellationToken ct = default);
    Task<long> AddAsync(TestHistoryEntry entry, CancellationToken ct = default);
    Task<int> PurgeOldEntriesOlderThan(DateTimeOffset olderThan, CancellationToken ct = default);
    Task<int> CountAsync(Guid? providerId = null, Guid? apiKeyId = null, CancellationToken ct = default);
}
