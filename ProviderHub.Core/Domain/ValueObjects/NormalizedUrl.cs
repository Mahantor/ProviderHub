using System.Text.RegularExpressions;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.ValueObjects;

public readonly record struct NormalizedUrl
{
    public string OriginalValue { get; }
    public string NormalizedValue { get; }

    private NormalizedUrl(string original, string normalized)
    {
        OriginalValue = original;
        NormalizedValue = normalized;
    }

    public static NormalizedUrl Parse(string url)
    {
        Guard.NotNullOrEmpty(url, nameof(url));
        string trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
            throw new ArgumentException($"Invalid base URL format: {url}", nameof(url));
        string scheme = uri.Scheme.ToLowerInvariant();
        if (scheme != "http" && scheme != "https")
            throw new ArgumentException($"Base URL must start with http:// or https://: {url}", nameof(url));
        string host = uri.Host.ToLowerInvariant();
        string normalized = scheme + "://" + host;
        if (!((scheme == "http" && uri.Port == 80) || (scheme == "https" && uri.Port == 443)))
            normalized += ":" + uri.Port;
        // NOTE: never collapse slashes on the whole URL — that turns "https://" into "https:/"
        // and breaks every later Uri.TryCreate. Only dedupe inside the path segment.
        string path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length > 1)
            path = Regex.Replace(path, @"/{2,}", "/");
        normalized += path;
        return new NormalizedUrl(trimmed, normalized);
    }

    public static bool TryParse(string? url, out NormalizedUrl result)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                result = default;
                return false;
            }
            result = Parse(url);
            return true;
        }
        catch
        {
            result = default;
            return false;
        }
    }
    public bool Equals(NormalizedUrl other) => string.Equals(NormalizedValue, other.NormalizedValue, StringComparison.Ordinal);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(NormalizedValue);
    public override string ToString() => NormalizedValue;
    public static implicit operator string(NormalizedUrl u) => u.NormalizedValue;
}
