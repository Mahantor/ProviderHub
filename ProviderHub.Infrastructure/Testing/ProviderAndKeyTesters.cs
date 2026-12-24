using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Infrastructure.Testing;

public sealed class ProviderTester : TesterBase, IProviderTester
{
    private readonly IProviderAdapterFactory _adapters;

    public ProviderTester(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits,
        ISecretResolver secrets, IProviderAdapterFactory adapters)
        : base(httpFactory, classifier, rateLimits, secrets)
    {
        _adapters = adapters ?? throw new ArgumentNullException(nameof(adapters));
    }

    public async Task<TestOutcome> TestProviderConnectivityAsync(Provider provider, Proxy? viaProxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        HttpClient client = await CreateTestClientAsync(viaProxy, ct: ct).ConfigureAwait(false);
        HttpRequestMessage probe = _adapters.For(provider.AdapterType).BuildConnectivityProbe(BuildBaseUri(provider));
        return await ExecuteAsync(TestType.Provider, client, probe, ct: ct).ConfigureAwait(false);
    }
}

public sealed class ApiKeyTester : TesterBase, IApiKeyTester
{
    private readonly IProviderAdapterFactory _adapters;

    public ApiKeyTester(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits,
        ISecretResolver secrets, IProviderAdapterFactory adapters)
        : base(httpFactory, classifier, rateLimits, secrets)
    {
        _adapters = adapters ?? throw new ArgumentNullException(nameof(adapters));
    }

    public async Task<TestOutcome> TestApiKeyAsync(Provider provider, ApiKey apiKey, Proxy? viaProxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(apiKey);

        string? plainKey = await Secrets.RevealApiKeySecretAsync(apiKey, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(plainKey))
        {
            return new TestOutcome
            {
                TestType = TestType.ApiKey,
                Status = TestStatus.Skipped,
                ErrorCategory = ErrorCategory.Unauthorized,
                SanitizedErrorMessage = "No stored secret found for this API key.",
                Latency = new LatencyMilliseconds(0)
            };
        }
        string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainKey);
        if (safeKey == null)
        {
            return new TestOutcome
            {
                TestType = TestType.ApiKey,
                Status = TestStatus.Failed,
                ErrorCategory = ErrorCategory.Unauthorized,
                SanitizedErrorMessage = "This key contains line-break characters and cannot be sent — re-add it via Bulk add.",
                Latency = new LatencyMilliseconds(0)
            };
        }

        IProviderAdapter adapter = _adapters.For(provider.AdapterType);
        HttpClient client = await CreateTestClientAsync(viaProxy, ct: ct).ConfigureAwait(false);
        HttpRequestMessage probe = adapter.BuildAuthenticationProbe(BuildBaseUri(provider), safeKey);
        return await ExecuteAsync(TestType.ApiKey, client, probe,
            async response =>
            {
                IReadOnlyList<string>? models = await TryParseModelsAsync(response, adapter, ct).ConfigureAwait(false);
                return new TestOutcome
                {
                    TestType = TestType.ApiKey,
                    Status = TestStatus.Success,
                    Latency = new LatencyMilliseconds(0),
                    HttpResponseCode = (int)response.StatusCode,
                    DiscoveredModels = models
                };
            }, ct).ConfigureAwait(false);
    }
}

public sealed class ModelDiscoveryService : TesterBase, IModelDiscoveryService
{
    private readonly IProviderAdapterFactory _adapters;

    public ModelDiscoveryService(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits,
        ISecretResolver secrets, IProviderAdapterFactory adapters)
        : base(httpFactory, classifier, rateLimits, secrets)
    {
        _adapters = adapters ?? throw new ArgumentNullException(nameof(adapters));
    }

    public async Task<IReadOnlyList<string>> DiscoverModelsAsync(Provider provider, ApiKey? apiKey, Proxy? viaProxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        IProviderAdapter adapter = _adapters.For(provider.AdapterType);
        HttpClient client = await CreateTestClientAsync(viaProxy, ct: ct).ConfigureAwait(false);

        HttpRequestMessage probe;
        if (apiKey != null)
        {
            string? plainKey = await Secrets.RevealApiKeySecretAsync(apiKey, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(plainKey))
                throw new InvalidOperationException("No stored secret found for this API key.");
            string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainKey);
            if (safeKey == null)
                throw new InvalidOperationException("This key contains line-break characters and cannot be sent — re-add it via Bulk add.");
            probe = adapter.BuildAuthenticationProbe(BuildBaseUri(provider), safeKey);
        }
        else
        {
            probe = adapter.BuildConnectivityProbe(BuildBaseUri(provider));
        }

        TestOutcome outcome = await ExecuteAsync(TestType.ModelDiscovery, client, probe,
            async response =>
            {
                IReadOnlyList<string>? models = await TryParseModelsAsync(response, adapter, ct).ConfigureAwait(false);
                return new TestOutcome
                {
                    TestType = TestType.ModelDiscovery,
                    Status = models != null && models.Count > 0 ? TestStatus.Success : TestStatus.Warning,
                    Latency = new LatencyMilliseconds(0),
                    HttpResponseCode = (int)response.StatusCode,
                    DiscoveredModels = models ?? Array.Empty<string>()
                };
            }, ct).ConfigureAwait(false);

        return outcome.DiscoveredModels ?? Array.Empty<string>();
    }
}
