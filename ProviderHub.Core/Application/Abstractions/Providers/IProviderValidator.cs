using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Providers;

public sealed record ProviderValidateResult
{
    public bool Valid { get; init; }
    public string? Error { get; init; }
    public string? Warning { get; init; }
    public int? StatusCode { get; init; }
    public int LatencyMs { get; init; }
    public int ModelsCount { get; init; }
    public IReadOnlyList<string>? SampleModels { get; init; }
}

public interface IProviderValidator
{
    /// <summary>
    /// "Validate, save and test"-style probe (OmniRoute onboarding): validates the base URL
    /// and optionally the API key, counts discoverable models, and never throws.
    /// </summary>
    Task<ProviderValidateResult> ValidateAsync(NormalizedUrl baseUrl, ProviderAdapterType adapterType, string? plainApiKey, CancellationToken ct = default);
}
