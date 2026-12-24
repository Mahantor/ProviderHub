using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Domain.Entities;

public sealed record TestResult
{
    public TestType TestType { get; init; }
    public TestStatus Status { get; init; }
    public ErrorCategory? ErrorCategory { get; init; }
    public string? SanitizedErrorMessage { get; init; }
    public LatencyMilliseconds Latency { get; init; }
    public HttpStatusRecord? HttpStatus { get; init; }
    public RateLimitInfo? RateLimits { get; init; }
    public IReadOnlyList<string>? DiscoveredModels { get; init; }
    public int? AvailableModelsCount { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public Dictionary<string, string>? Metadata { get; init; }

    public static TestResult Success(TestType type, LatencyMilliseconds latency,
        HttpStatusRecord? httpStatus = null, RateLimitInfo? limits = null,
        IReadOnlyList<string>? models = null, Dictionary<string, string>? metadata = null)
        => new()
        {
            TestType = type,
            Status = TestStatus.Success,
            Latency = latency,
            HttpStatus = httpStatus,
            RateLimits = limits,
            DiscoveredModels = models,
            AvailableModelsCount = models?.Count,
            StartedAt = DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Math.Max(0, latency.Value)),
            FinishedAt = DateTimeOffset.UtcNow,
            Metadata = metadata
        };

    public static TestResult Failed(TestType type, LatencyMilliseconds latency,
        ErrorCategory category, string sanitizedMessage,
        HttpStatusRecord? httpStatus = null, RateLimitInfo? limits = null,
        Dictionary<string, string>? metadata = null)
        => new()
        {
            TestType = type,
            Status = TestStatus.Failed,
            ErrorCategory = category,
            SanitizedErrorMessage = sanitizedMessage,
            Latency = latency,
            HttpStatus = httpStatus,
            RateLimits = limits,
            StartedAt = DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Math.Max(0, latency.Value)),
            FinishedAt = DateTimeOffset.UtcNow,
            Metadata = metadata
        };
}
