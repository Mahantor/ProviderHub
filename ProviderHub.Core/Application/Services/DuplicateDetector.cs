using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Services;

public interface IDuplicateDetector
{
    Task<(bool IsDuplicate, string? Key)> DetectProviderDuplicateAsync(Provider provider, CancellationToken ct = default);
    Task<(bool IsDuplicate, string? Key)> DetectApiKeyDuplicateAsync(Guid providerId, Fingerprint keyFingerprint, CancellationToken ct = default);
    Task<(bool IsDuplicate, string? Key)> DetectProxyDuplicateAsync(Proxy proxy, CancellationToken ct = default);
    Task ThrowIfDuplicateAsync(Provider provider, CancellationToken ct = default);
    Task ThrowIfDuplicateAsync(Guid providerId, Fingerprint keyFingerprint, CancellationToken ct = default);
    Task ThrowIfDuplicateAsync(Proxy proxy, CancellationToken ct = default);
}

public sealed class DuplicateDetector : IDuplicateDetector
{
    private readonly IUnitOfWork _db;
    private readonly IFingerprintService _fps;

    public DuplicateDetector(IUnitOfWork db, IFingerprintService fps)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _fps = fps ?? throw new ArgumentNullException(nameof(fps));
    }

    public async Task<(bool IsDuplicate, string? Key)> DetectProviderDuplicateAsync(Provider provider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        Fingerprint fp = _fps.ComputeProviderFingerprint(provider);
        Provider? existing = await _db.Providers.FindByFingerprintAsync(fp, ct).ConfigureAwait(false);
        if (existing != null && existing.Id != provider.Id)
            return (true, $"Provider fingerprint '{fp}' collides with existing Provider Id={existing.Id}");
        Provider? existingByUrl = await _db.Providers.FindByNormalizedUrlAsync(provider.BaseUrl, ct).ConfigureAwait(false);
        if (existingByUrl != null && existingByUrl.Id != provider.Id)
            return (true, $"Provider with normalized BaseUrl '{provider.BaseUrl}' already exists (Id={existingByUrl.Id})");
        return (false, null);
    }

    public async Task<(bool IsDuplicate, string? Key)> DetectApiKeyDuplicateAsync(Guid providerId, Fingerprint keyFingerprint, CancellationToken ct = default)
    {
        if (providerId == Guid.Empty) throw new ArgumentException("Provider id cannot be empty.", nameof(providerId));
        bool exists = await _db.ApiKeys.ExistsByFingerprintAsync(providerId, keyFingerprint, ct).ConfigureAwait(false);
        return exists
            ? (true, $"ApiKey with same fingerprint already exists under Provider Id={providerId}")
            : (false, null);
    }

    public async Task<(bool IsDuplicate, string? Key)> DetectProxyDuplicateAsync(Proxy proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        Proxy? existing = await _db.Proxies.FindByFingerprintAsync(proxy.Fingerprint, ct).ConfigureAwait(false);
        if (existing != null && existing.Id != proxy.Id)
            return (true, $"Proxy fingerprint '{proxy.Fingerprint}' collides with existing Proxy Id={existing.Id}");
        return (false, null);
    }

    public async Task ThrowIfDuplicateAsync(Provider provider, CancellationToken ct = default)
    {
        (bool dup, string? key) = await DetectProviderDuplicateAsync(provider, ct).ConfigureAwait(false);
        if (dup) throw new DuplicateEntityException(nameof(Provider), key!);
    }

    public async Task ThrowIfDuplicateAsync(Guid providerId, Fingerprint keyFingerprint, CancellationToken ct = default)
    {
        (bool dup, string? key) = await DetectApiKeyDuplicateAsync(providerId, keyFingerprint, ct).ConfigureAwait(false);
        if (dup) throw new DuplicateEntityException(nameof(ApiKey), key!);
    }

    public async Task ThrowIfDuplicateAsync(Proxy proxy, CancellationToken ct = default)
    {
        (bool dup, string? key) = await DetectProxyDuplicateAsync(proxy, ct).ConfigureAwait(false);
        if (dup) throw new DuplicateEntityException(nameof(Proxy), key!);
    }
}
