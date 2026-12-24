using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class ProxyPoolMember
{
    public Guid ProxyPoolId { get; private set; }
    public Guid ProxyId { get; private set; }
    public int MemberOrder { get; private set; }
    public int Weight { get; private set; }
    public bool IsActiveMember { get; private set; }

    private ProxyPoolMember() { }

    private ProxyPoolMember(Guid proxyPoolId, Guid proxyId, int memberOrder, int weight, bool isActiveMember)
    {
        ProxyPoolId = proxyPoolId;
        ProxyId = proxyId;
        MemberOrder = memberOrder;
        Weight = weight;
        IsActiveMember = isActiveMember;
    }

    public static ProxyPoolMember Create(Guid proxyPoolId, Guid proxyId, int memberOrder, int weight = 1, bool isActiveMember = false)
    {
        Guard.NotNegative(memberOrder, nameof(memberOrder));
        Guard.NotNegative(weight, nameof(weight));
        return new ProxyPoolMember(proxyPoolId, proxyId, memberOrder, Math.Max(1, weight), isActiveMember);
    }

    public void Update(int memberOrder, int weight, bool isActiveMember)
    {
        Guard.NotNegative(memberOrder, nameof(memberOrder));
        Guard.NotNegative(weight, nameof(weight));
        MemberOrder = memberOrder;
        Weight = Math.Max(1, weight);
        IsActiveMember = isActiveMember;
    }
}
