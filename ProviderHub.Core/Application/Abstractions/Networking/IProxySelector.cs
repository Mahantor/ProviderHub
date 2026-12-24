using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Application.Abstractions.Networking;

/// <summary>
/// Result of resolving which proxy (if any) should be used for an outbound request.
/// Priority chain: PerProvider → Pool → Global → DefaultPool → Direct.
/// </summary>
public sealed record ProxySelection
{
    public Proxy? Proxy { get; init; }
    public ProxyPool? Pool { get; init; }
    public bool IsDirect => Proxy == null;
    public string DisplayName => Proxy?.Name ?? (Pool != null ? $"Pool: {Pool.Name}" : "Direct Connection");

    public static ProxySelection Direct(ProxyPool? pool = null) => new() { Proxy = null, Pool = pool };
    public static ProxySelection Of(Proxy proxy, ProxyPool? pool = null) => new() { Proxy = proxy, Pool = pool };
}

public interface IProxySelector
{
    /// <summary>Resolves the effective proxy for a provider, following the configured scope chain.</summary>
    Task<ProxySelection> ResolveForProviderAsync(Guid? providerId, CancellationToken ct = default);

    /// <summary>Resolves the effective proxy for an explicit proxy scope setting.</summary>
    Task<ProxySelection> ResolveAsync(ProxyScope scope, Guid? proxyId, Guid? poolId, CancellationToken ct = default);
}
