namespace ProviderHub.Core.Domain.ValueObjects;

public sealed record RateLimitInfo
{
    public long? Limit { get; init; }
    public long? Remaining { get; init; }
    public DateTimeOffset? ResetAt { get; init; }
    public int? RetryAfterSeconds { get; init; }
    public bool IsRateLimited => Remaining <= 0 || RetryAfterSeconds.HasValue;

    public static RateLimitInfo None => new();
}
