using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Security;

public interface ISecureStorageService
{
    SecureStorageBackend Backend { get; }
    Task<string> StoreSecretAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, CancellationToken ct = default);
    Task<ProtectedString> RetrieveSecretAsync(string storageReference, CancellationToken ct = default);
    Task DeleteSecretAsync(string storageReference, CancellationToken ct = default);
    Task<bool> ExistsAsync(string storageReference, CancellationToken ct = default);
}

public interface IMultiBackendSecureStorageService
{
    ISecureStorageService For(SecureStorageBackend backend);
    Task<string> StoreDefaultAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, SecureStorageBackend preferredBackend, CancellationToken ct = default);

    /// <summary>
    /// Same as <see cref="StoreDefaultAsync"/> but also reports which backend
    /// actually stored the secret (the fallback may win when the preferred one fails).
    /// Callers MUST persist the returned backend alongside the reference —
    /// otherwise future reads go to the wrong backend and the secret is "lost".
    /// </summary>
    Task<(string StorageReference, SecureStorageBackend Backend)> StoreDefaultWithBackendAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, SecureStorageBackend preferredBackend, CancellationToken ct = default);
}
