using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Testing;

/// <summary>
/// Tests model availability by sending a minimal chat-completion request
/// (max_tokens=1) to the provider and classifying the response:
/// 200 → available; 404 → unknown model; 401/403 → auth; 429 → rate limited; etc.
/// </summary>
public sealed class ModelTester(
    IHttpClientFactoryService httpFactory,
    IErrorClassifier classifier,
    IRateLimitParser rateLimits,
    ISecretResolver secrets) : TesterBase(httpFactory, classifier, rateLimits, secrets), IModelTester
{
    private readonly IHttpClientFactoryService _httpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
    private readonly IErrorClassifier _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
    private readonly ISecretResolver _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));

    public async Task<TestOutcome> TestModelAsync(Provider provider, ApiKey? apiKey, string modelId, Proxy? viaProxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        if (!Uri.TryCreate(provider.BaseUrl.NormalizedValue, UriKind.Absolute, out Uri? baseUri) || baseUri == null)
            return Failed(TestType.ModelDiscovery, ErrorCategory.NetworkError, "Provider base URL is invalid.", 0);

        string? plainKey = apiKey != null ? await _secrets.RevealApiKeySecretAsync(apiKey, ct).ConfigureAwait(false) : null;
        string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainKey);
        if (apiKey != null && safeKey == null)
            return Failed(TestType.ModelDiscovery, ErrorCategory.Unauthorized,
                "This key contains line-break characters and cannot be sent — re-add it via Bulk add.", 0);
        Uri chatUri = new(baseUri.ToString().TrimEnd('/') + "/chat/completions");

        HttpClient client = await CreateTestClientAsync(viaProxy, timeout: TimeSpan.FromSeconds(30), ct: ct).ConfigureAwait(false);
        try
        {
            string payload = $$"""{"model":{{JsonEncode(modelId)}},"messages":[{"role":"user","content":"hi"}],"max_tokens":1,"stream":false}""";
            using HttpRequestMessage request = new(HttpMethod.Post, chatUri)
            {
                Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrEmpty(safeKey))
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", safeKey);

            Stopwatch sw = Stopwatch.StartNew();
            using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
            sw.Stop();
            int latency = (int)sw.ElapsedMilliseconds;
            int code = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                return new TestOutcome
                {
                    TestType = TestType.ModelDiscovery,
                    Status = TestStatus.Success,
                    Latency = new LatencyMilliseconds(latency),
                    HttpResponseCode = code
                };
            }

            ErrorCategory category = _classifier.ClassifyHttpStatus(code);
            return new TestOutcome
            {
                TestType = TestType.ModelDiscovery,
                Status = code == 429 ? TestStatus.Warning : TestStatus.Failed,
                ErrorCategory = category,
                SanitizedErrorMessage = code switch
                {
                    404 => $"Model '{modelId}' not found on this provider.",
                    401 => "Authentication failed for this key.",
                    403 => "This key is not allowed to use this model.",
                    429 => "Rate limited — model may exist but is throttled.",
                    _ => $"HTTP {code} — {response.ReasonPhrase}"
                },
                Latency = new LatencyMilliseconds(latency),
                HttpResponseCode = code
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException)
        {
            ErrorCategory category = _classifier.Classify(ex);
            return Failed(TestType.ModelDiscovery, category, category switch
            {
                ErrorCategory.Timeout => "Request timed out.",
                ErrorCategory.DnsError => "Could not resolve the provider host.",
                ErrorCategory.SslError => "TLS handshake failed.",
                _ => "Network error while testing the model."
            }, 0);
        }
        finally
        {
            client.Dispose();
        }
    }

    private static TestOutcome Failed(TestType type, ErrorCategory category, string message, int latency) => new()
    {
        TestType = type,
        Status = TestStatus.Failed,
        ErrorCategory = category,
        SanitizedErrorMessage = message,
        Latency = new LatencyMilliseconds(latency)
    };

    private static string JsonEncode(string value) => System.Text.Json.JsonSerializer.Serialize(value);
}
