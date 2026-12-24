using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Core.Application.Abstractions.Providers;

public sealed record ModelSyncResult
{
    public required IReadOnlyList<string> DiscoveredModels { get; init; }
    public int AddedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int RemovedCount { get; init; }
    public string? Error { get; init; }
    public bool Success => Error == null;
}

public interface IModelSyncService
{
    /// <summary>
    /// Fetches the provider's model list from its /models endpoint (using the first active
    /// key when available), upserts synced ProviderModels, and (optionally) removes
    /// stale synced entries that no longer exist upstream.
    /// </summary>
    Task<ModelSyncResult> SyncAsync(Provider provider, bool removeStale, CancellationToken ct = default);
}

public interface IModelTester
{
    /// <summary>Tests whether a specific model is reachable/available on the provider (chat-completion probe).</summary>
    Task<TestOutcome> TestModelAsync(Provider provider, ApiKey? apiKey, string modelId, Proxy? viaProxy, CancellationToken ct = default);
}
