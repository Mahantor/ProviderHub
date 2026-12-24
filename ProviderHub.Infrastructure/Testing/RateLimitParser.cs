using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Infrastructure.Testing;

/// <summary>
/// Extracts rate-limit information from common response headers:
/// x-ratelimit-remaining / x-ratelimit-remaining-requests, retry-after,
/// x-ratelimit-reset-requests, x-ratelimit-reset.
/// </summary>
public sealed class RateLimitParser : IRateLimitParser
{
    public RateLimitInfo Parse(System.Net.Http.Headers.HttpResponseHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        long? remaining = GetLong(headers, "x-ratelimit-remaining")
            ?? GetLong(headers, "x-ratelimit-remaining-requests")
            ?? GetLong(headers, "x-ratelimit-requests-remaining");
        long? limit = GetLong(headers, "x-ratelimit-limit")
            ?? GetLong(headers, "x-ratelimit-limit-requests");

        int? retryAfter = null;
        if (headers.TryGetValues("retry-after", out IEnumerable<string>? retryValues))
        {
            string? raw = retryValues?.FirstOrDefault();
            if (raw != null && int.TryParse(raw, out int seconds) && seconds >= 0)
                retryAfter = seconds;
        }

        DateTimeOffset? resetAt = null;
        if (headers.TryGetValues("x-ratelimit-reset", out IEnumerable<string>? resetValues))
        {
            string? raw = resetValues?.FirstOrDefault();
            if (raw != null)
            {
                if (long.TryParse(raw, out long epochSeconds) && epochSeconds > 0)
                    resetAt = DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
                else if (int.TryParse(raw, out int relativeSeconds) && relativeSeconds > 0)
                    resetAt = DateTimeOffset.UtcNow.AddSeconds(relativeSeconds);
            }
        }

        if (remaining == null && limit == null && retryAfter == null && resetAt == null)
            return RateLimitInfo.None;

        return new RateLimitInfo
        {
            Limit = limit,
            Remaining = remaining,
            ResetAt = resetAt,
            RetryAfterSeconds = retryAfter
        };
    }

    private static long? GetLong(System.Net.Http.Headers.HttpResponseHeaders headers, string name)
    {
        if (headers.TryGetValues(name, out IEnumerable<string>? values))
        {
            string? raw = values?.FirstOrDefault();
            if (raw != null && long.TryParse(raw, out long value))
                return value;
        }
        return null;
    }
}
