using Microsoft.Extensions.Logging;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

/// <summary>
/// Implementation of <see cref="ILegacySecretMigrator"/>: re-stores every
/// OS-bound secret (DPAPI / Credential Manager) as a portable plaintext file
/// and re-points the entity rows at the new references. Source blobs are only
/// deleted after the portable copy verifies (read-back succeeds) and the row
/// update is persisted — a crash mid-migration leaves the old blob intact.
/// </summary>
public sealed class LegacySecretMigrator(
    IUnitOfWork db,
    IMultiBackendSecureStorageService storage,
    ISecretResolver secrets,
    ILogger<LegacySecretMigrator> log) : ILegacySecretMigrator
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IMultiBackendSecureStorageService _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly ISecretResolver _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    private readonly ILogger<LegacySecretMigrator> _log = log ?? throw new ArgumentNullException(nameof(log));

    public async Task<LegacySecretMigrationResult> MigrateToPlaintextAsync(CancellationToken ct = default)
    {
        int migratedKeys = 0, migratedProxies = 0, skipped = 0, failed = 0;
        List<string> errors = new();

        ISecureStorageService plain = _storage.For(SecureStorageBackend.Disabled);

        // ---- API keys (paged across all providers) ----
        int pageNumber = 1;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            PagedResult<Provider> page = await _db.Providers.GetPagedAsync(pageNumber, 500, ct: ct).ConfigureAwait(false);
            if (page.Items.Count == 0) break;
            foreach (Provider provider in page.Items)
            {
                IReadOnlyList<ApiKey> keys = await _db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
                foreach (ApiKey key in keys)
                {
                    string outcome = await MigrateOneAsync(
                        label: $"key '{key.Label}'",
                        currentBackend: key.StorageBackend,
                        storageRef: key.StorageReference,
                        reveal: () => _secrets.RevealApiKeySecretAsync(key, ct),
                        persist: async (newRef, token) =>
                        {
                            key.AttachStorageReference(newRef, SecureStorageBackend.Disabled);
                            await _db.ApiKeys.UpdateAsync(key, token).ConfigureAwait(false);
                        },
                        plain, ct).ConfigureAwait(false);
                    switch (outcome)
                    {
                        case "migrated": migratedKeys++; break;
                        case "skipped": skipped++; break;
                        default: failed++; errors.Add(outcome); break;
                    }
                }
            }
            if (page.Items.Count < 500) break;
            pageNumber++;
        }

        // ---- Proxy passwords (paged across all proxies) ----
        pageNumber = 1;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            PagedResult<Proxy> page = await _db.Proxies.GetPagedAsync(pageNumber, 500, ct: ct).ConfigureAwait(false);
            if (page.Items.Count == 0) break;
            foreach (Proxy proxy in page.Items)
            {
                string outcome = await MigrateOneAsync(
                    label: $"proxy '{proxy.Name}'",
                    currentBackend: proxy.PasswordStorageBackend,
                    storageRef: proxy.StorageReference,
                    reveal: () => _secrets.RevealProxyPasswordAsync(proxy, ct),
                    persist: async (newRef, token) =>
                    {
                        proxy.AttachStorageReference(newRef, SecureStorageBackend.Disabled);
                        await _db.Proxies.UpdateAsync(proxy, token).ConfigureAwait(false);
                    },
                    plain, ct).ConfigureAwait(false);
                switch (outcome)
                {
                    case "migrated": migratedProxies++; break;
                    case "skipped": skipped++; break;
                    default: failed++; errors.Add(outcome); break;
                }
            }
            if (page.Items.Count < 500) break;
            pageNumber++;
        }

        if (migratedKeys > 0 || migratedProxies > 0 || failed > 0)
            _log.LogInformation("Legacy secret migration: {Keys} keys, {Proxies} proxies migrated; {Skipped} skipped, {Failed} failed.",
                migratedKeys, migratedProxies, skipped, failed);

        return new LegacySecretMigrationResult
        {
            MigratedKeys = migratedKeys,
            MigratedProxies = migratedProxies,
            Skipped = skipped,
            Failed = failed,
            Errors = errors.Take(10).ToList()
        };
    }

    /// <summary>Returns "migrated", "skipped", or an error description.</summary>
    private async Task<string> MigrateOneAsync(
        string label,
        SecureStorageBackend currentBackend,
        string? storageRef,
        Func<Task<string?>> reveal,
        Func<string, CancellationToken, Task> persist,
        ISecureStorageService plain,
        CancellationToken ct)
    {
        // Already portable (or nothing stored) — nothing to do.
        if (currentBackend == SecureStorageBackend.Disabled || string.IsNullOrEmpty(storageRef))
            return "skipped";
        try
        {
            string? secret = await reveal().ConfigureAwait(false);
            if (string.IsNullOrEmpty(secret))
                return $"{label}: stored secret could not be read (re-add it manually)";
            // Write the portable copy first.
            string newRef;
            using (ProtectedString ps = ProtectedString.FromPlaintext(secret))
            {
                // Entity id is embedded in the old ref; reuse a stable per-label id.
                newRef = await plain.StoreSecretAsync("Migrated", Guid.NewGuid(), "secret", ps, ct).ConfigureAwait(false);
            }
            // Verify read-back before re-pointing the row.
            using (ProtectedString check = await plain.RetrieveSecretAsync(newRef, ct).ConfigureAwait(false))
            {
                if (check.RevealCopy() != secret)
                    return $"{label}: portable copy verification failed";
            }
            await persist(newRef, ct).ConfigureAwait(false);
            // Old blob is now orphaned — best-effort delete (row no longer points at it).
            try { await _storage.For(currentBackend).DeleteSecretAsync(storageRef, ct).ConfigureAwait(false); }
            catch (Exception ex) { _log.LogWarning(ex, "Could not delete legacy blob for {Label}.", label); }
            return "migrated";
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Legacy secret migration failed for {Label}.", label);
            return $"{label}: {ex.Message}";
        }
    }
}
