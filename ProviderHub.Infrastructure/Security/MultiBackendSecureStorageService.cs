using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

public sealed class MultiBackendSecureStorageService : IMultiBackendSecureStorageService
{
    private readonly IReadOnlyDictionary<SecureStorageBackend, ISecureStorageService> _backends;

    public MultiBackendSecureStorageService(IEnumerable<ISecureStorageService> backends)
    {
        Guard.NotNull(backends, nameof(backends));
        Dictionary<SecureStorageBackend, ISecureStorageService> dict = new();
        foreach (ISecureStorageService backend in backends)
        {
            if (backend == null) continue;
            dict[backend.Backend] = backend;
        }
        if (dict.Count == 0)
            throw new ArgumentException("At least one secure storage backend must be provided.", nameof(backends));
        _backends = dict;
    }

    public ISecureStorageService For(SecureStorageBackend backend)
    {
        if (_backends.TryGetValue(backend, out ISecureStorageService? svc) && svc != null)
            return svc;
        if (_backends.Count > 0)
        {
            ISecureStorageService fallback = _backends.Values.First();
            return fallback;
        }
        throw new SecureStorageException(backend.ToString(), nameof(For), $"No storage backend registered for {backend}, and no fallback available.");
    }

    /// <summary>Hydrates an API key's in-memory secret from secure storage (post-restart).</summary>
    public async Task<bool> HydrateApiKeyAsync(ProviderHub.Core.Domain.Entities.ApiKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Secret != null || string.IsNullOrEmpty(key.StorageReference)) return key.Secret != null;
        try
        {
            using ProviderHub.Core.Domain.ValueObjects.ProtectedString ps =
                await For(key.StorageBackend).RetrieveSecretAsync(key.StorageReference, ct).ConfigureAwait(false);
            string plain = ps.RevealCopy();
            if (string.IsNullOrEmpty(plain)) return false;
            key.AttachLoadedSecret(ProviderHub.Core.Domain.ValueObjects.ProtectedString.FromPlaintext(plain));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Hydrates a proxy's in-memory password from secure storage (post-restart).</summary>
    public async Task<bool> HydrateProxyAsync(ProviderHub.Core.Domain.Entities.Proxy proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (proxy.Password != null || string.IsNullOrEmpty(proxy.StorageReference)) return proxy.Password != null;
        try
        {
            using ProviderHub.Core.Domain.ValueObjects.ProtectedString ps =
                await For(proxy.PasswordStorageBackend).RetrieveSecretAsync(proxy.StorageReference, ct).ConfigureAwait(false);
            string plain = ps.RevealCopy();
            if (string.IsNullOrEmpty(plain)) return false;
            proxy.AttachLoadedPassword(ProviderHub.Core.Domain.ValueObjects.ProtectedString.FromPlaintext(plain));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string> StoreDefaultAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, SecureStorageBackend preferredBackend, CancellationToken ct = default)
    {
        (string storageReference, _) = await StoreDefaultWithBackendAsync(entityType, entityId, purpose, secret, preferredBackend, ct).ConfigureAwait(false);
        return storageReference;
    }

    public async Task<(string StorageReference, SecureStorageBackend Backend)> StoreDefaultWithBackendAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, SecureStorageBackend preferredBackend, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(entityType, nameof(entityType));
        Guard.NotNull(secret, nameof(secret));
        Guard.NotNullOrWhitespace(purpose, nameof(purpose));
        List<Exception> errors = new();
        SecureStorageBackend[] order = BuildPreferenceOrder(preferredBackend);
        foreach (SecureStorageBackend backend in order)
        {
            if (!_backends.TryGetValue(backend, out ISecureStorageService? svc) || svc == null) continue;
            try
            {
                string storageRef = await svc.StoreSecretAsync(entityType, entityId, purpose, secret, ct).ConfigureAwait(false);
                return (storageRef, backend);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }
        throw new SecureStorageException(preferredBackend.ToString(), nameof(StoreDefaultAsync),
            $"All storage backends failed. Attempted: {string.Join(", ", order)}. Errors: {string.Join(" | ", errors.Select(e => e.Message))}",
            new AggregateException(errors));
    }

    private static SecureStorageBackend[] BuildPreferenceOrder(SecureStorageBackend preferred)
    {
        List<SecureStorageBackend> result = new() { preferred };
        foreach (SecureStorageBackend val in Enum.GetValues<SecureStorageBackend>())
        {
            if (!result.Contains(val)) result.Add(val);
        }
        return result.ToArray();
    }
}
