namespace ProviderHub.Core.Domain.Enums;

public enum ProxyPoolMode
{
    Single = 0,
    RoundRobin = 1,
    Failover = 2,
    Fastest = 3,
    Random = 4
}
