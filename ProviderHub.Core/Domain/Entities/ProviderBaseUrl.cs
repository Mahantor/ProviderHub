using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

/// <summary>
/// An extra Base URL attached to a provider (the provider's own
/// <see cref="Provider.BaseUrl"/> stays the primary one). Each entry
/// carries a free-form tag (e.g. "anthropic", "openai") so the user can
/// tell multiple endpoints apart on the copy picker.
/// </summary>
public class ProviderBaseUrl
{
    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    public NormalizedUrl Url { get; private set; }
    public string? Tag { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private ProviderBaseUrl() { }

    private ProviderBaseUrl(Guid id, Guid providerId, NormalizedUrl url, string? tag,
        DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        ProviderId = providerId;
        Url = url;
        Tag = tag;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static ProviderBaseUrl Create(Guid providerId, string url, string? tag = null)
    {
        if (!NormalizedUrl.TryParse(url, out NormalizedUrl nu))
            throw new ArgumentException($"Invalid base URL format: {url}", nameof(url));
        string? t = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        return new ProviderBaseUrl(Guid.NewGuid(), providerId, nu, t,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void Update(string url, string? tag)
    {
        if (!NormalizedUrl.TryParse(url, out NormalizedUrl nu))
            throw new ArgumentException($"Invalid base URL format: {url}", nameof(url));
        Url = nu;
        Tag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Short display label: tag when present, otherwise the host.</summary>
    public string DisplayLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Tag)) return Tag!;
            try { return new Uri(Url.OriginalValue).Host; }
            catch { return Url.OriginalValue; }
        }
    }
}
