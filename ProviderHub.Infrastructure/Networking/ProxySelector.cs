using System.Collections.Concurrent;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.Networking;

/// <summary>
/// Resolves the effective proxy following the priority chain:
/// PerProvider → Pool → Global → DefaultPool → Direct.
/// </summary>
public sealed class ProxySelector : IProxySelector
{
    private readonly IUnitOfWork _db;
    private readonly IProxyPoolStrategyResolver _strategies;
    private readonly ISecretResolver _secrets;
    private readonly ILogger<ProxySelector> _log;

    public ProxySelector(IUnitOfWork db, IProxyPoolStrategyResolver strategies, ISecretResolver secrets, ILogger<ProxySelector> log)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _strategies = strategies ?? throw new ArgumentNullException(nameof(strategies));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Legacy marker id — replaced by PreferDirect in V009 (kept for read-repair only).</summary>
    internal static readonly Guid DirectSentinel = new("00000000-0000-0000-0000-0000000000D1");

    public async Task<ProxySelection> ResolveForProviderAsync(Guid? providerId, CancellationToken ct = default)
    {
        AppSettings settings = await _db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);

        // 1) Provider-level override: the provider pins its own proxy (or explicit Direct).
        if (providerId.HasValue)
        {
            Provider? provider = await _db.Providers.GetByIdAsync(providerId.Value, ct: ct).ConfigureAwait(false);
            if (provider?.PreferDirect == true || provider?.PreferredProxyId == DirectSentinel)
                return ProxySelection.Direct();
            if (provider?.PreferredProxyId != null)
            {
                Proxy? pinned = await _db.Proxies.GetByIdAsync(provider.PreferredProxyId.Value, ct).ConfigureAwait(false);
                if (pinned != null && pinned.IsEnabled)
                {
                    await HydrateProxyAsync(pinned, ct).ConfigureAwait(false);
                    return ProxySelection.Of(pinned);
                }
                _log.LogWarning("Provider {ProviderId} pinned proxy {ProxyId} is missing/disabled; falling back to global chain.", providerId, provider.PreferredProxyId);
            }
        }

        // 2) Global chain.
        return await ResolveAsync(settings.ActiveProxyScope, settings.ActiveGlobalProxyId, settings.ActiveDefaultProxyPoolId, ct).ConfigureAwait(false);
    }

    public async Task<ProxySelection> ResolveAsync(ProxyScope scope, Guid? proxyId, Guid? poolId, CancellationToken ct = default)
    {
        switch (scope)
        {
            case ProxyScope.Global when proxyId.HasValue:
            {
                Proxy? proxy = await _db.Proxies.GetByIdAsync(proxyId.Value, ct).ConfigureAwait(false);
                if (proxy != null && proxy.IsEnabled)
                {
                    await HydrateProxyAsync(proxy, ct).ConfigureAwait(false);
                    return ProxySelection.Of(proxy);
                }
                _log.LogWarning("Configured global proxy {ProxyId} is missing or disabled; falling back to default pool.", proxyId);
                return await ResolveDefaultPoolAsync(ct).ConfigureAwait(false);
            }

            case ProxyScope.ProxyPool when poolId.HasValue:
            {
                ProxyPool? pool = await _db.ProxyPools.GetByIdAsync(poolId.Value, includeMembers: true, ct).ConfigureAwait(false);
                if (pool == null)
                {
                    _log.LogWarning("Configured proxy pool {PoolId} not found; falling back to default pool.", poolId);
                    return await ResolveDefaultPoolAsync(ct).ConfigureAwait(false);
                }
                ProxySelection selection = await PickFromPoolAsync(pool, ct).ConfigureAwait(false);
                if (selection.Proxy != null) return selection;
                _log.LogWarning("Pool {PoolName} yielded no enabled proxy; falling back to direct.", pool.Name);
                return ProxySelection.Direct(pool);
            }

            case ProxyScope.Direct:
                return ProxySelection.Direct();

            default:
                return await ResolveDefaultPoolAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<ProxySelection> ResolveDefaultPoolAsync(CancellationToken ct)
    {
        ProxyPool? defaultPool = await _db.ProxyPools.GetDefaultPoolAsync(ct).ConfigureAwait(false);
        if (defaultPool == null) return ProxySelection.Direct();
        ProxySelection selection = await PickFromPoolAsync(defaultPool, ct).ConfigureAwait(false);
        return selection.Proxy != null ? selection : ProxySelection.Direct(defaultPool);
    }

    private async Task<ProxySelection> PickFromPoolAsync(ProxyPool pool, CancellationToken ct)
    {
        // Single JOIN query: avoids N GetById round-trips per resolution.
        IReadOnlyList<Proxy> members = await _db.ProxyPools.GetEnabledMembersAsync(pool.Id, ct).ConfigureAwait(false);
        if (members.Count == 0) return ProxySelection.Direct(pool);
        IProxyPoolStrategy strategy = _strategies.For(pool.Mode);
        Proxy? picked = strategy.PickNext(pool, members.ToList());
        if (picked != null)
            await HydrateProxyAsync(picked, ct).ConfigureAwait(false);
        return picked != null ? ProxySelection.Of(picked, pool) : ProxySelection.Direct(pool);
    }

    /// <summary>Loads the proxy password from secure storage when it is not in memory (post-restart).</summary>
    private async Task HydrateProxyAsync(Proxy proxy, CancellationToken ct)
    {
        if (proxy.Password != null || string.IsNullOrEmpty(proxy.StorageReference)) return;
        try
        {
            string? plain = await _secrets.RevealProxyPasswordAsync(proxy, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(plain))
                proxy.AttachLoadedPassword(ProtectedString.FromPlaintext(plain));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not hydrate proxy password for {ProxyName}.", proxy.Name);
        }
    }
}
