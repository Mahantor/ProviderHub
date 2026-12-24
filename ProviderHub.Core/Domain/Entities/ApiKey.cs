using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class ApiKey
{
    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    public string Label { get; private set; }
    public ProtectedString? Secret { get; private set; }
    public Fingerprint Fingerprint { get; private set; }
    public string? StorageReference { get; private set; }
    public SecureStorageBackend StorageBackend { get; private set; }
    public string? ModelOverride { get; private set; }
    public int? UsageLimit { get; private set; }
    public int UsageCount { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public ApiKeyStatus Status { get; private set; }
    public DateTimeOffset? LastTestedAt { get; private set; }
    public TestStatus? LastTestStatus { get; private set; }
    public LatencyMilliseconds? LastLatency { get; private set; }
    /// <summary>Sanitized cause of the last failed test — shown under the row. Null when never failed.</summary>
    public string? LastTestError { get; private set; }
    public string? TagsCsv { get; private set; }
    /// <summary>Selection priority (1 = highest, like OmniRoute connections).</summary>
    public int Priority { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private ApiKey() { }

    private ApiKey(Guid id, Guid providerId, string label, ProtectedString? secret, Fingerprint fingerprint,
        string? storageReference, SecureStorageBackend storageBackend, string? modelOverride, int? usageLimit,
        int usageCount, DateTimeOffset? expiresAt, ApiKeyStatus status, DateTimeOffset? lastTestedAt,
        TestStatus? lastTestStatus, LatencyMilliseconds? lastLatency, string? lastTestError, string? tagsCsv, int priority,
        DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        ProviderId = providerId;
        Label = label;
        Secret = secret;
        Fingerprint = fingerprint;
        StorageReference = storageReference;
        StorageBackend = storageBackend;
        ModelOverride = modelOverride;
        UsageLimit = usageLimit;
        UsageCount = usageCount;
        ExpiresAt = expiresAt;
        Status = status;
        LastTestedAt = lastTestedAt;
        LastTestStatus = lastTestStatus;
        LastLatency = lastLatency;
        LastTestError = lastTestError;
        TagsCsv = tagsCsv;
        Priority = priority;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static ApiKey Create(Guid providerId, string label, string plainSecret, Fingerprint fingerprint,
        string? storageReference = null, SecureStorageBackend storageBackend = SecureStorageBackend.DpapiUser,
        string? modelOverride = null, int? usageLimit = null, DateTimeOffset? expiresAt = null, string? tagsCsv = null,
        int priority = 1)
    {
        Guard.NotNullOrWhitespace(label, nameof(label));
        return new ApiKey(Guid.NewGuid(), providerId, label,
            string.IsNullOrEmpty(plainSecret) ? null : ProtectedString.FromPlaintext(plainSecret),
            fingerprint, storageReference, storageBackend, modelOverride, usageLimit, 0,
            expiresAt, ApiKeyStatus.Active, null, null, null, null, tagsCsv, priority,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public static ApiKey CreateWithProtectedSecret(Guid providerId, string label, ProtectedString? secret, Fingerprint fingerprint,
        string? storageReference = null, SecureStorageBackend storageBackend = SecureStorageBackend.DpapiUser,
        string? modelOverride = null, int? usageLimit = null, DateTimeOffset? expiresAt = null, string? tagsCsv = null,
        int priority = 1)
    {
        Guard.NotNullOrWhitespace(label, nameof(label));
        return new ApiKey(Guid.NewGuid(), providerId, label, secret, fingerprint,
            storageReference, storageBackend, modelOverride, usageLimit, 0,
            expiresAt, ApiKeyStatus.Active, null, null, null, null, tagsCsv, priority,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void SetPriority(int priority)
    {
        Priority = Math.Max(1, priority);
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void UpdateTestResult(TestStatus status, LatencyMilliseconds latency, string? sanitizedError = null)
    {
        LastTestStatus = status;
        LastLatency = latency;
        LastTestError = status == TestStatus.Success ? null : sanitizedError;
        LastTestedAt = DateTimeOffset.UtcNow;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void MarkRevoked()
    {
        Status = ApiKeyStatus.Revoked;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void IncrementUsage()
    {
        UsageCount++;
        if (UsageLimit.HasValue && UsageCount >= UsageLimit.Value)
            Status = ApiKeyStatus.Depleted;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void UpdateLabel(string label, string? modelOverride, string? tagsCsv)
    {
        Label = Guard.NotNullOrWhitespace(label, nameof(label));
        ModelOverride = modelOverride;
        TagsCsv = tagsCsv;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ClearInMemorySecret()
    {
        Secret?.Dispose();
        Secret = null;
    }

    public void AttachLoadedSecret(ProtectedString secret)
    {
        Secret?.Dispose();
        Secret = secret;
    }

    /// <summary>
    /// Attaches a secure-storage reference after the secret has been persisted
    /// externally (DPAPI / Credential Manager). Without this the plaintext only
    /// lives in memory and is lost on restart, breaking later test/sync/export.
    /// </summary>
    public void AttachStorageReference(string storageReference, SecureStorageBackend storageBackend)
    {
        StorageReference = Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        StorageBackend = storageBackend;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
