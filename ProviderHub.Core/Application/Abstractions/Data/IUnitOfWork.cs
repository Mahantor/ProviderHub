using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Data;

public interface IUnitOfWork : IDisposable
{
    IProviderRepository Providers { get; }
    IApiKeyRepository ApiKeys { get; }
    IProviderModelRepository Models { get; }
    IProviderBaseUrlRepository BaseUrls { get; }
    IProviderNoteRepository Notes { get; }
    IProxyRepository Proxies { get; }
    ICloudflareWorkerRepository CloudflareWorkers { get; }
    IProxyPoolRepository ProxyPools { get; }
    ITestHistoryRepository TestHistory { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task BeginTransactionAsync(CancellationToken ct = default);
    Task CommitTransactionAsync(CancellationToken ct = default);
    Task RollbackTransactionAsync(CancellationToken ct = default);
    AppSettings Settings { get; }
    Task<AppSettings> LoadOrCreateSettingsAsync(CancellationToken ct = default);
    Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);
}
