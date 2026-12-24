using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class ProxyPool
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public ProxyPoolMode Mode { get; private set; }
    public bool IsDefaultPool { get; private set; }
    public int? FailoverTimeoutMs { get; private set; }
    public int? FailoverMaxRetries { get; private set; }
    public int? FastestRefreshIntervalSec { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    private readonly List<ProxyPoolMember> _members = new();
    public IReadOnlyList<ProxyPoolMember> Members => _members.AsReadOnly();

    private ProxyPool() { }

    private ProxyPool(Guid id, string name, string? description, ProxyPoolMode mode, bool isDefaultPool,
        int? failoverTimeoutMs, int? failoverMaxRetries, int? fastestRefreshIntervalSec,
        DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        Name = name;
        Description = description;
        Mode = mode;
        IsDefaultPool = isDefaultPool;
        FailoverTimeoutMs = failoverTimeoutMs;
        FailoverMaxRetries = failoverMaxRetries;
        FastestRefreshIntervalSec = fastestRefreshIntervalSec;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static ProxyPool Create(string name, string? description, ProxyPoolMode mode, bool isDefaultPool = false,
        int? failoverTimeoutMs = 5000, int? failoverMaxRetries = 3, int? fastestRefreshIntervalSec = 300)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        return new ProxyPool(Guid.NewGuid(), name, description, mode, isDefaultPool,
            failoverTimeoutMs, failoverMaxRetries, fastestRefreshIntervalSec,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void UpdateBasicInfo(string name, string? description, ProxyPoolMode mode,
        int? failoverTimeoutMs, int? failoverMaxRetries, int? fastestRefreshIntervalSec)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Name = name;
        Description = description;
        Mode = mode;
        FailoverTimeoutMs = failoverTimeoutMs;
        FailoverMaxRetries = failoverMaxRetries;
        FastestRefreshIntervalSec = fastestRefreshIntervalSec;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void MarkAsDefault()
    {
        IsDefaultPool = true;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ClearDefault()
    {
        IsDefaultPool = false;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    internal void AttachLoadedMembers(IEnumerable<ProxyPoolMember> members)
    {
        _members.Clear();
        _members.AddRange(members);
    }

    public void AddMember(Guid proxyId, int memberOrder, int weight = 1, bool isActiveMember = false)
    {
        if (_members.Any(m => m.ProxyId == proxyId))
            throw new InvalidOperationException($"Proxy {proxyId} is already a member of this pool.");
        _members.Add(ProxyPoolMember.Create(Id, proxyId, memberOrder, weight, isActiveMember));
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void RemoveMember(Guid proxyId)
    {
        _members.RemoveAll(m => m.ProxyId == proxyId);
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
