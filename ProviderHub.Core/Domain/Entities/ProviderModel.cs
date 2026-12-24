using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

/// <summary>
/// A model entry associated with a provider — either synced from the
/// provider's /models endpoint (IsSynced=true) or added manually by the user.
/// </summary>
public class ProviderModel
{
    public Guid Id { get; private set; }
    public Guid ProviderId { get; private set; }
    public string ModelId { get; private set; }
    public string? DisplayName { get; private set; }
    public bool IsSynced { get; private set; }
    public bool IsEnabled { get; private set; }
    public string? SupportedEndpointsCsv { get; private set; }
    public bool SupportsVision { get; private set; }
    public bool IsFree { get; private set; }
    public int? ContextWindowOverride { get; private set; }
    /// <summary>User-hideable flag: failed models can be parked (grayed) instead of deleted.</summary>
    public bool IsHidden { get; private set; }
    /// <summary>Result of the last availability test — null = untested.</summary>
    public TestStatus? LastTestStatus { get; private set; }
    public int? LastLatencyMs { get; private set; }
    public DateTimeOffset? LastTestedAt { get; private set; }
    public string? LastTestError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private ProviderModel() { }

    private ProviderModel(Guid id, Guid providerId, string modelId, string? displayName, bool isSynced,
        bool isEnabled, string? supportedEndpointsCsv, bool supportsVision, bool isFree,
        int? contextWindowOverride, bool isHidden, TestStatus? lastTestStatus, int? lastLatencyMs,
        DateTimeOffset? lastTestedAt, string? lastTestError, DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        ProviderId = providerId;
        ModelId = modelId;
        DisplayName = displayName;
        IsSynced = isSynced;
        IsEnabled = isEnabled;
        SupportedEndpointsCsv = supportedEndpointsCsv;
        SupportsVision = supportsVision;
        IsFree = isFree;
        ContextWindowOverride = contextWindowOverride;
        IsHidden = isHidden;
        LastTestStatus = lastTestStatus;
        LastLatencyMs = lastLatencyMs;
        LastTestedAt = lastTestedAt;
        LastTestError = lastTestError;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static ProviderModel CreateSynced(Guid providerId, string modelId, string? displayName = null)
    {
        Guard.NotNullOrWhitespace(modelId, nameof(modelId));
        return new ProviderModel(Guid.NewGuid(), providerId, modelId.Trim(), displayName, true, true,
            "chat", false, false, null, false, null, null, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public static ProviderModel CreateManual(Guid providerId, string modelId, string? displayName,
        string? supportedEndpointsCsv, bool supportsVision, bool isFree, int? contextWindowOverride)
    {
        Guard.NotNullOrWhitespace(modelId, nameof(modelId));
        return new ProviderModel(Guid.NewGuid(), providerId, modelId.Trim(), displayName, false, true,
            string.IsNullOrWhiteSpace(supportedEndpointsCsv) ? "chat" : supportedEndpointsCsv.Trim(),
            supportsVision, isFree, contextWindowOverride, false, null, null, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public void Update(string? displayName, string? supportedEndpointsCsv, bool isEnabled,
        bool supportsVision, bool isFree, int? contextWindowOverride)
    {
        DisplayName = displayName;
        SupportedEndpointsCsv = string.IsNullOrWhiteSpace(supportedEndpointsCsv) ? SupportedEndpointsCsv : supportedEndpointsCsv.Trim();
        IsEnabled = isEnabled;
        SupportsVision = supportsVision;
        IsFree = isFree;
        ContextWindowOverride = contextWindowOverride;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void UpdateTestResult(TestStatus status, int latencyMs, string? sanitizedError)
    {
        LastTestStatus = status;
        LastLatencyMs = latencyMs;
        LastTestedAt = DateTimeOffset.UtcNow;
        LastTestError = sanitizedError;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void MarkSynced() => IsSynced = true;

    public void SetHidden(bool hidden)
    {
        IsHidden = hidden;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void AttachLoaded(ProviderModel loaded)
    {
        // Reserved for future hydration scenarios.
    }
}
