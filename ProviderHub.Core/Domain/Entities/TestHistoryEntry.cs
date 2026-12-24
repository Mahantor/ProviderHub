using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Domain.Entities;

public class TestHistoryEntry
{
    public long Id { get; private set; }
    public Guid? ProviderId { get; private set; }
    public Guid? ApiKeyId { get; private set; }
    public Guid? ProxyId { get; private set; }
    public Guid? CloudflareWorkerId { get; private set; }
    public TestType TestType { get; private set; }
    public TestStatus Status { get; private set; }
    public ErrorCategory? ErrorCategory { get; private set; }
    public string? SanitizedErrorMessage { get; private set; }
    public int LatencyMs { get; private set; }
    public int? HttpResponseCode { get; private set; }
    public int? RateLimitRemaining { get; private set; }
    public int? RateLimitResetSec { get; private set; }
    public int? DiscoveredModelCount { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset FinishedAt { get; private set; }

    private TestHistoryEntry(long id, Guid? providerId, Guid? apiKeyId, Guid? proxyId, Guid? cloudflareWorkerId,
        TestType testType, TestStatus status, ErrorCategory? errorCategory, string? sanitizedErrorMessage,
        int latencyMs, int? httpResponseCode, int? rateLimitRemaining, int? rateLimitResetSec,
        int? discoveredModelCount, DateTimeOffset startedAt, DateTimeOffset finishedAt)
    {
        Id = id;
        ProviderId = providerId;
        ApiKeyId = apiKeyId;
        ProxyId = proxyId;
        CloudflareWorkerId = cloudflareWorkerId;
        TestType = testType;
        Status = status;
        ErrorCategory = errorCategory;
        SanitizedErrorMessage = sanitizedErrorMessage;
        LatencyMs = latencyMs;
        HttpResponseCode = httpResponseCode;
        RateLimitRemaining = rateLimitRemaining;
        RateLimitResetSec = rateLimitResetSec;
        DiscoveredModelCount = discoveredModelCount;
        StartedAt = startedAt;
        FinishedAt = finishedAt;
    }

    public static TestHistoryEntry CreateNew(Guid? providerId, Guid? apiKeyId, Guid? proxyId, Guid? cloudflareWorkerId,
        TestType testType, TestStatus status, ErrorCategory? errorCategory, string? sanitizedErrorMessage,
        int latencyMs, int? httpResponseCode, int? rateLimitRemaining, int? rateLimitResetSec,
        int? discoveredModelCount, DateTimeOffset startedAt, DateTimeOffset finishedAt)
    {
        return new TestHistoryEntry(0, providerId, apiKeyId, proxyId, cloudflareWorkerId,
            testType, status, errorCategory, sanitizedErrorMessage,
            latencyMs, httpResponseCode, rateLimitRemaining, rateLimitResetSec,
            discoveredModelCount, startedAt, finishedAt);
    }

    public static TestHistoryEntry FromPersisted(long id, Guid? providerId, Guid? apiKeyId, Guid? proxyId, Guid? cloudflareWorkerId,
        TestType testType, TestStatus status, ErrorCategory? errorCategory, string? sanitizedErrorMessage,
        int latencyMs, int? httpResponseCode, int? rateLimitRemaining, int? rateLimitResetSec,
        int? discoveredModelCount, DateTimeOffset startedAt, DateTimeOffset finishedAt)
    {
        return new TestHistoryEntry(id, providerId, apiKeyId, proxyId, cloudflareWorkerId,
            testType, status, errorCategory, sanitizedErrorMessage,
            latencyMs, httpResponseCode, rateLimitRemaining, rateLimitResetSec,
            discoveredModelCount, startedAt, finishedAt);
    }
}
