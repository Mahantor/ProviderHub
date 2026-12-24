using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Security;

/// <summary>
/// Application service that resolves the plain secret of an entity from secure storage,
/// without persisting or logging it. Callers must treat the revealed value as ephemeral.
/// </summary>
public interface ISecretResolver
{
    /// <summary>Reveals the API key secret for temporary use (copy/test). Returns null when unavailable.</summary>
    Task<string?> RevealApiKeySecretAsync(ApiKey apiKey, CancellationToken ct = default);

    /// <summary>Reveals the proxy password. Returns null when the proxy has no password.</summary>
    Task<string?> RevealProxyPasswordAsync(Proxy proxy, CancellationToken ct = default);

    /// <summary>Reveals the Cloudflare worker auth token.</summary>
    Task<string?> RevealWorkerTokenAsync(CloudflareWorker worker, CancellationToken ct = default);

    /// <summary>Reveals the Cloudflare worker secret.</summary>
    Task<string?> RevealWorkerSecretAsync(CloudflareWorker worker, CancellationToken ct = default);
}

public sealed class SecretResolver : ISecretResolver
{
    private readonly IMultiBackendSecureStorageService _storage;

    public SecretResolver(IMultiBackendSecureStorageService storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    }

    public async Task<string?> RevealApiKeySecretAsync(ApiKey apiKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        if (apiKey.Secret != null)
            return apiKey.Secret.RevealCopy();
        if (string.IsNullOrEmpty(apiKey.StorageReference))
            return null;
        ISecureStorageService backend = _storage.For(apiKey.StorageBackend);
        using ProtectedString ps = await backend.RetrieveSecretAsync(apiKey.StorageReference, ct).ConfigureAwait(false);
        return ps.RevealCopy();
    }

    public async Task<string?> RevealProxyPasswordAsync(Proxy proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (proxy.Password != null)
            return proxy.Password.RevealCopy();
        if (string.IsNullOrEmpty(proxy.StorageReference))
            return null;
        ISecureStorageService backend = _storage.For(proxy.PasswordStorageBackend);
        using ProtectedString ps = await backend.RetrieveSecretAsync(proxy.StorageReference, ct).ConfigureAwait(false);
        return ps.RevealCopy();
    }

    public async Task<string?> RevealWorkerTokenAsync(CloudflareWorker worker, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(worker);
        if (worker.AuthToken != null)
            return worker.AuthToken.RevealCopy();
        if (string.IsNullOrEmpty(worker.StorageReference))
            return null;
        ISecureStorageService backend = _storage.For(worker.TokenStorageBackend);
        using ProtectedString ps = await backend.RetrieveSecretAsync(worker.StorageReference, ct).ConfigureAwait(false);
        return ps.RevealCopy();
    }

    public async Task<string?> RevealWorkerSecretAsync(CloudflareWorker worker, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(worker);
        if (worker.WorkerSecret != null)
            return worker.WorkerSecret.RevealCopy();
        if (string.IsNullOrEmpty(worker.StorageReference))
            return null;
        ISecureStorageService backend = _storage.For(worker.TokenStorageBackend);
        using ProtectedString ps = await backend.RetrieveSecretAsync(worker.StorageReference, ct).ConfigureAwait(false);
        return ps.RevealCopy();
    }
}
