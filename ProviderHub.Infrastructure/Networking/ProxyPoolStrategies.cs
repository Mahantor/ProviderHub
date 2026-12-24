using System.Collections.Concurrent;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Infrastructure.Networking;

/// <summary>Single active member: the one flagged IsActiveMember, else the first by order.</summary>
public sealed class SinglePoolStrategy : IProxyPoolStrategy
{
    public Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(memberProxies);
        if (memberProxies.Count == 0) return null;
        ProxyPoolMember? active = pool.Members.FirstOrDefault(m => m.IsActiveMember);
        if (active == null) return memberProxies[0];
        return memberProxies.FirstOrDefault(p => p.Id == active.ProxyId) ?? memberProxies[0];
    }
}

/// <summary>Round-robin across members ordered by MemberOrder.</summary>
public sealed class RoundRobinPoolStrategy : IProxyPoolStrategy
{
    private int _cursor;

    public Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies)
    {
        ArgumentNullException.ThrowIfNull(memberProxies);
        if (memberProxies.Count == 0) return null;
        List<Proxy> ordered = memberProxies.OrderBy(p => p.Priority).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();
        int index = Interlocked.Increment(ref _cursor);
        return ordered[Math.Abs(index) % ordered.Count];
    }
}

/// <summary>Failover: always the highest-priority enabled member (the next one is used by callers re-resolving after a failure).</summary>
public sealed class FailoverPoolStrategy : IProxyPoolStrategy
{
    public Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies)
    {
        ArgumentNullException.ThrowIfNull(memberProxies);
        if (memberProxies.Count == 0) return null;
        ProxyPoolMember? active = pool.Members.FirstOrDefault(m => m.IsActiveMember);
        List<Proxy> ordered = memberProxies.OrderBy(p => p.Priority).ToList();
        if (active != null)
        {
            Proxy? preferred = ordered.FirstOrDefault(p => p.Id == active.ProxyId);
            if (preferred != null) return preferred;
        }
        return ordered[0];
    }
}

/// <summary>Fastest: the member with the lowest recorded latency (ties resolved by priority).</summary>
public sealed class FastestPoolStrategy : IProxyPoolStrategy
{
    public Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies)
    {
        ArgumentNullException.ThrowIfNull(memberProxies);
        if (memberProxies.Count == 0) return null;
        return memberProxies
            .OrderBy(p => p.LastLatency?.Value ?? int.MaxValue)
            .ThenBy(p => p.Priority)
            .First();
    }
}

/// <summary>Random pick among enabled members.</summary>
public sealed class RandomPoolStrategy : IProxyPoolStrategy
{
    public Proxy? PickNext(ProxyPool pool, IReadOnlyList<Proxy> memberProxies)
    {
        ArgumentNullException.ThrowIfNull(memberProxies);
        if (memberProxies.Count == 0) return null;
        return memberProxies[Random.Shared.Next(memberProxies.Count)];
    }
}

public sealed class ProxyPoolStrategyResolver : IProxyPoolStrategyResolver
{
    private static readonly SinglePoolStrategy Single = new();
    private static readonly RoundRobinPoolStrategy RoundRobin = new();
    private static readonly FailoverPoolStrategy Failover = new();
    private static readonly FastestPoolStrategy Fastest = new();
    private static readonly RandomPoolStrategy Random = new();

    public IProxyPoolStrategy For(ProxyPoolMode mode) => mode switch
    {
        ProxyPoolMode.Single => Single,
        ProxyPoolMode.RoundRobin => RoundRobin,
        ProxyPoolMode.Failover => Failover,
        ProxyPoolMode.Fastest => Fastest,
        ProxyPoolMode.Random => Random,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown proxy pool mode.")
    };
}
