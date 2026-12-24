using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class CloudflareWorker
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string WorkerUrl { get; private set; }
    public ProtectedString? AuthToken { get; private set; }
    public ProtectedString? WorkerSecret { get; private set; }
    public string? StorageReference { get; private set; }
    public SecureStorageBackend TokenStorageBackend { get; private set; }
    public string? AccountId { get; private set; }
    public string? ZoneId { get; private set; }
    public string? WorkerScriptName { get; private set; }
    public int? HealthCheckIntervalSeconds { get; private set; }
    public string? ExpectedHealthCheckResponse { get; private set; }
    public int? MaxConcurrentConnections { get; private set; }
    public WorkerRoutingMode RoutingMode { get; private set; }
    public DateTimeOffset? LastHealthCheckAt { get; private set; }
    public TestStatus? LastHealthStatus { get; private set; }
    public LatencyMilliseconds? LastHealthLatency { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private CloudflareWorker() { }

    private CloudflareWorker(Guid id, string name, string workerUrl, ProtectedString? authToken, ProtectedString? workerSecret,
        string? storageReference, SecureStorageBackend tokenStorageBackend, string? accountId, string? zoneId,
        string? workerScriptName, int? healthCheckIntervalSeconds, string? expectedHealthCheckResponse,
        int? maxConcurrentConnections, WorkerRoutingMode routingMode, DateTimeOffset? lastHealthCheckAt,
        TestStatus? lastHealthStatus, LatencyMilliseconds? lastHealthLatency, bool isEnabled,
        DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        Name = name;
        WorkerUrl = workerUrl;
        AuthToken = authToken;
        WorkerSecret = workerSecret;
        StorageReference = storageReference;
        TokenStorageBackend = tokenStorageBackend;
        AccountId = accountId;
        ZoneId = zoneId;
        WorkerScriptName = workerScriptName;
        HealthCheckIntervalSeconds = healthCheckIntervalSeconds;
        ExpectedHealthCheckResponse = expectedHealthCheckResponse;
        MaxConcurrentConnections = maxConcurrentConnections;
        RoutingMode = routingMode;
        LastHealthCheckAt = lastHealthCheckAt;
        LastHealthStatus = lastHealthStatus;
        LastHealthLatency = lastHealthLatency;
        IsEnabled = isEnabled;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static CloudflareWorker Create(string name, string workerUrl,
        string? plainAuthToken = null, string? plainWorkerSecret = null,
        string? storageReference = null, SecureStorageBackend tokenStorageBackend = SecureStorageBackend.CredentialManager,
        string? accountId = null, string? zoneId = null, string? workerScriptName = null,
        int? healthCheckIntervalSeconds = 60, string? expectedHealthCheckResponse = null,
        int? maxConcurrentConnections = null, WorkerRoutingMode routingMode = WorkerRoutingMode.DirectWorker,
        bool isEnabled = true)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Guard.NotNullOrWhitespace(workerUrl, nameof(workerUrl));
        ProtectedString? auth = string.IsNullOrEmpty(plainAuthToken) ? null : ProtectedString.FromPlaintext(plainAuthToken);
        ProtectedString? secret = string.IsNullOrEmpty(plainWorkerSecret) ? null : ProtectedString.FromPlaintext(plainWorkerSecret);
        return new CloudflareWorker(Guid.NewGuid(), name, workerUrl, auth, secret, storageReference,
            tokenStorageBackend, accountId, zoneId, workerScriptName, healthCheckIntervalSeconds,
            expectedHealthCheckResponse, maxConcurrentConnections, routingMode,
            null, null, null, isEnabled, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void UpdateBasicInfo(string name, string workerUrl, string? accountId, string? zoneId, string? workerScriptName,
        int? healthCheckIntervalSeconds, string? expectedHealthCheckResponse, int? maxConcurrentConnections,
        WorkerRoutingMode routingMode, bool isEnabled)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Guard.NotNullOrWhitespace(workerUrl, nameof(workerUrl));
        Name = name;
        WorkerUrl = workerUrl;
        AccountId = accountId;
        ZoneId = zoneId;
        WorkerScriptName = workerScriptName;
        HealthCheckIntervalSeconds = healthCheckIntervalSeconds;
        ExpectedHealthCheckResponse = expectedHealthCheckResponse;
        MaxConcurrentConnections = maxConcurrentConnections;
        RoutingMode = routingMode;
        IsEnabled = isEnabled;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void UpdateHealthResult(TestStatus status, LatencyMilliseconds latency)
    {
        LastHealthStatus = status;
        LastHealthLatency = latency;
        LastHealthCheckAt = DateTimeOffset.UtcNow;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ClearInMemorySecrets()
    {
        AuthToken?.Dispose();
        WorkerSecret?.Dispose();
        AuthToken = null;
        WorkerSecret = null;
    }

    public void AttachLoadedSecrets(ProtectedString? authToken, ProtectedString? workerSecret)
    {
        AuthToken?.Dispose();
        WorkerSecret?.Dispose();
        AuthToken = authToken;
        WorkerSecret = workerSecret;
    }
}
