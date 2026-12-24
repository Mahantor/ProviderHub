using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class Provider
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string DisplayName { get; private set; }
    public NormalizedUrl BaseUrl { get; private set; }
    public ProviderAdapterType AdapterType { get; private set; }
    public string? CustomAdapterConfigJson { get; private set; }
    public string? Description { get; private set; }
    public string? DefaultModelId { get; private set; }
    public int Priority { get; private set; }
    public bool IsEnabled { get; private set; }
    public int? MaxRequestsPerMinute { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Fingerprint Fingerprint { get; private set; }
    /// <summary>Per-provider proxy override — null = follow the global proxy chain.</summary>
    public Guid? PreferredProxyId { get; private set; }
    /// <summary>Explicit per-provider "Direct" choice (never persisted as a fake FK id).</summary>
    public bool PreferDirect { get; private set; }
    /// <summary>Catalog preset id chosen at creation (e.g. "custom-openai") — drives the card logo.</summary>
    public string? CatalogId { get; private set; }
    /// <summary>Free-form tag of the PRIMARY Base URL (e.g. "openai") — shown as a badge in the Base URLs tab.</summary>
    public string? PrimaryBaseUrlTag { get; private set; }
    private readonly List<ApiKey> _apiKeys = new();
    public IReadOnlyList<ApiKey> ApiKeys => _apiKeys.AsReadOnly();

    private Provider() { }

    private Provider(Guid id, string name, string displayName, NormalizedUrl baseUrl, ProviderAdapterType adapterType,
        string? customAdapterConfigJson, string? description, string? defaultModelId, int priority, bool isEnabled,
        int? maxRequestsPerMinute, DateTimeOffset createdAt, DateTimeOffset updatedAt, Fingerprint fingerprint)
    {
        Id = id;
        Name = name;
        DisplayName = displayName;
        BaseUrl = baseUrl;
        AdapterType = adapterType;
        CustomAdapterConfigJson = customAdapterConfigJson;
        Description = description;
        DefaultModelId = defaultModelId;
        Priority = priority;
        IsEnabled = isEnabled;
        MaxRequestsPerMinute = maxRequestsPerMinute;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Fingerprint = fingerprint;
        PreferredProxyId = null;
        PreferDirect = false;
    }

    public static Provider Create(string name, string displayName, NormalizedUrl baseUrl, ProviderAdapterType adapterType,
        string? customAdapterConfigJson = null, string? description = null, string? defaultModelId = null,
        int priority = 0, bool isEnabled = true, int? maxRequestsPerMinute = null, string? catalogId = null)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Guard.NotNullOrWhitespace(displayName, nameof(displayName));
        Fingerprint fp = Fingerprint.FromSha256("providerhub:v1:provider:" + baseUrl.NormalizedValue);
        Provider p = new(Guid.NewGuid(), name, displayName, baseUrl, adapterType, customAdapterConfigJson,
            description, defaultModelId, priority, isEnabled, maxRequestsPerMinute,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, fp);
        p.CatalogId = string.IsNullOrWhiteSpace(catalogId) ? null : catalogId.Trim();
        return p;
    }

    public void UpdateBasicInfo(string displayName, NormalizedUrl baseUrl, ProviderAdapterType adapterType,
        string? customAdapterConfigJson = null, string? description = null, string? defaultModelId = null,
        int priority = 0, bool isEnabled = true, int? maxRequestsPerMinute = null)
    {
        Guard.NotNullOrWhitespace(displayName, nameof(displayName));
        DisplayName = displayName;
        BaseUrl = baseUrl;
        AdapterType = adapterType;
        CustomAdapterConfigJson = customAdapterConfigJson;
        Description = description;
        DefaultModelId = defaultModelId;
        Priority = priority;
        IsEnabled = isEnabled;
        MaxRequestsPerMinute = maxRequestsPerMinute;
        Fingerprint = Fingerprint.FromSha256("providerhub:v1:provider:" + baseUrl.NormalizedValue);
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    internal void AttachLoadedApiKeys(IEnumerable<ApiKey> keys)
    {
        _apiKeys.Clear();
        _apiKeys.AddRange(keys);
    }

    /// <summary>Pins a specific proxy for this provider's tests (null = follow the global chain).</summary>
    public void SetPreferredProxy(Guid? proxyId)
    {
        PreferredProxyId = proxyId;
        PreferDirect = false;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Pins an explicit per-provider "Direct" choice (null-safe, FK-safe).</summary>
    public void SetPreferDirect(bool preferDirect)
    {
        PreferDirect = preferDirect;
        if (preferDirect) PreferredProxyId = null;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Refreshes the catalog preset (card logo) — used by the edit dialog when the
    /// adapter type changes (e.g. Custom OpenAI → Anthropic), so the icon follows the type.
    /// </summary>
    public void UpdateCatalogId(string? catalogId)
    {
        CatalogId = string.IsNullOrWhiteSpace(catalogId) ? null : catalogId.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Sets the free-form tag of the primary Base URL (null/empty = no tag).</summary>
    public void SetPrimaryBaseUrlTag(string? tag)
    {
        PrimaryBaseUrlTag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
