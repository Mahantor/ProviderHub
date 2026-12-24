using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Testing;

/// <summary>Outcome of a single connectivity/auth test against an external endpoint.</summary>
public sealed record TestOutcome
{
    public required TestType TestType { get; init; }
    public required TestStatus Status { get; init; }
    public ErrorCategory? ErrorCategory { get; init; }
    public string? SanitizedErrorMessage { get; init; }
    public LatencyMilliseconds Latency { get; init; }
    public int? HttpResponseCode { get; init; }
    public int? RateLimitRemaining { get; init; }
    public int? RateLimitResetSec { get; init; }
    public IReadOnlyList<string>? DiscoveredModels { get; init; }
    public string? PublicIp { get; init; }
    public string? Country { get; init; }
}

public interface IProviderTester
{
    Task<TestOutcome> TestProviderConnectivityAsync(Provider provider, Proxy? viaProxy, CancellationToken ct = default);
}

public interface IApiKeyTester
{
    Task<TestOutcome> TestApiKeyAsync(Provider provider, ApiKey apiKey, Proxy? viaProxy, CancellationToken ct = default);
}

public interface IProxyTester
{
    Task<TestOutcome> TestProxyAsync(Proxy proxy, CancellationToken ct = default);
}

public interface ICloudflareWorkerTester
{
    Task<TestOutcome> TestWorkerAsync(CloudflareWorker worker, CancellationToken ct = default);
}

public interface IModelDiscoveryService
{
    Task<IReadOnlyList<string>> DiscoverModelsAsync(Provider provider, ApiKey? apiKey, Proxy? viaProxy, CancellationToken ct = default);
}
