using System.Diagnostics;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>
/// Onboarding validator: probes the /models endpoint with (or without) the key,
/// classifies failures, and returns a summary used by the add-provider wizard.
/// </summary>
public sealed class ProviderValidator(
    IHttpClientFactoryService httpFactory,
    IProviderAdapterFactory adapters,
    IErrorClassifier classifier) : IProviderValidator
{
    private readonly IHttpClientFactoryService _httpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
    private readonly IProviderAdapterFactory _adapters = adapters ?? throw new ArgumentNullException(nameof(adapters));
    private readonly IErrorClassifier _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));

    public async Task<ProviderValidateResult> ValidateAsync(NormalizedUrl baseUrl, ProviderAdapterType adapterType, string? plainApiKey, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(baseUrl.NormalizedValue, UriKind.Absolute, out Uri? uri) || uri == null)
            return new ProviderValidateResult { Valid = false, Error = "Invalid base URL." };

        IProviderAdapter adapter = _adapters.For(adapterType);
        HttpClient client = _httpFactory.CreateClient(timeout: TimeSpan.FromSeconds(15));
        try
        {
            HttpRequestMessage probe = string.IsNullOrEmpty(plainApiKey)
                ? adapter.BuildConnectivityProbe(uri)
                : adapter.BuildAuthenticationProbe(uri, plainApiKey);

            Stopwatch sw = Stopwatch.StartNew();
            using HttpResponseMessage response = await client.SendAsync(probe, ct).ConfigureAwait(false);
            sw.Stop();
            int code = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                ErrorCategory category = _classifier.ClassifyHttpStatus(code);
                // 401/403 on the probe with a key often means the endpoint requires
                // a different auth scheme — keep the provider but flag it.
                if (code is 401 or 403 && !string.IsNullOrEmpty(plainApiKey))
                {
                    return new ProviderValidateResult
                    {
                        Valid = false,
                        Error = $"Authentication failed (HTTP {code}). Check the key and API type.",
                        StatusCode = code,
                        LatencyMs = (int)sw.ElapsedMilliseconds
                    };
                }
                return new ProviderValidateResult
                {
                    Valid = false,
                    Error = category switch
                    {
                        ErrorCategory.RateLimited => $"Rate limited (HTTP {code}) — the endpoint exists; try again later.",
                        ErrorCategory.ServerError => $"Server error (HTTP {code}).",
                        _ => $"Endpoint responded with HTTP {code}."
                    },
                    StatusCode = code,
                    LatencyMs = (int)sw.ElapsedMilliseconds
                };
            }

            // Count models when the payload parses.
            int modelsCount = 0;
            List<string>? sample = null;
            try
            {
                Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    using System.Text.Json.JsonDocument doc = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                    IReadOnlyList<string> models = adapter.ParseModels(doc);
                    modelsCount = models.Count;
                    sample = models.Take(5).ToList();
                }
            }
            catch
            {
                // 200 without a parseable model list is still a valid endpoint.
            }

            return new ProviderValidateResult
            {
                Valid = true,
                StatusCode = code,
                LatencyMs = (int)sw.ElapsedMilliseconds,
                ModelsCount = modelsCount,
                SampleModels = sample
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            ErrorCategory category = _classifier.Classify(ex);
            return new ProviderValidateResult
            {
                Valid = false,
                Error = category switch
                {
                    ErrorCategory.Timeout => "Connection timed out — check the base URL.",
                    ErrorCategory.DnsError => "Could not resolve the host — check the base URL.",
                    ErrorCategory.SslError => "TLS handshake failed.",
                    _ => "Network error — check the base URL and your connection."
                }
            };
        }
        finally
        {
            client.Dispose();
        }
    }
}
