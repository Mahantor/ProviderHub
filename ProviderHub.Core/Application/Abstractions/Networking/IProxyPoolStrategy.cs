using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Core.Application.Abstractions.Networking;

/// <summary>
/// Picks the next member proxy from a pool according to the pool mode
/// (Single / RoundRobin / Failover / Fastest / Random).
/// </summary>
public interface IProxyPoolStrategy
{
    /// <summary>Returns the proxy that should be used for the next request, or null if the pool is empty.</summary>
    Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies);
}

/// <summary>Resolves pool strategies by <see cref="Domain.Enums.ProxyPoolMode"/>.</summary>
public interface IProxyPoolStrategyResolver
{
    IProxyPoolStrategy For(Domain.Enums.ProxyPoolMode mode);
}
