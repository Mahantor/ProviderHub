using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Testing;

/// <summary>Shared plumbing for all testers: HTTP execution, latency capture, classification.</summary>
public abstract class TesterBase
{
    protected readonly IHttpClientFactoryService HttpFactory;
    protected readonly IErrorClassifier Classifier;
    protected readonly IRateLimitParser RateLimits;
    protected readonly ISecretResolver Secrets;

    protected TesterBase(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits, ISecretResolver secrets)
    {
        HttpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
        Classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        RateLimits = rateLimits ?? throw new ArgumentNullException(nameof(rateLimits));
        Secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    }

    protected static Uri BuildBaseUri(Provider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!Uri.TryCreate(provider.BaseUrl.NormalizedValue, UriKind.Absolute, out Uri? uri) || uri == null)
            throw new InvalidOperationException("Provider base URL is not a valid absolute URI.");
        return uri;
    }

    /// <summary>
    /// Builds the client for a test, resolving Cloudflare relay proxies to their
    /// worker first (async DB lookup). Plain proxies go through the sync path.
    /// </summary>
    protected async Task<HttpClient> CreateTestClientAsync(Proxy? proxy, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (proxy != null && proxy.IsEnabled && proxy.Type == ProviderHub.Core.Domain.Enums.ProxyType.Cloudflare)
            return await HttpFactory.CreateClientAsync(proxy, timeout, ct).ConfigureAwait(false);
        return HttpFactory.CreateClient(proxy, timeout);
    }

    protected async Task<TestOutcome> ExecuteAsync(
        TestType type,
        HttpClient client,
        HttpRequestMessage request,
        Func<HttpResponseMessage, Task<TestOutcome>>? onSuccess = null,
        CancellationToken ct = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sw.Stop();
            RateLimitInfo limits = RateLimits.Parse(response.Headers);

            int code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                TestOutcome outcome = onSuccess != null
                    ? await onSuccess(response).ConfigureAwait(false)
                    : new TestOutcome { TestType = type, Status = TestStatus.Success, Latency = new LatencyMilliseconds((int)sw.ElapsedMilliseconds), HttpResponseCode = code, RateLimitRemaining = (int?)limits.Remaining, RateLimitResetSec = limits.RetryAfterSeconds };
                return outcome;
            }

            ErrorCategory category = Classifier.ClassifyHttpStatus(code);
            string reason = $"HTTP {code} — {response.ReasonPhrase ?? response.StatusCode.ToString()}";
            return new TestOutcome
            {
                TestType = type,
                Status = category == ErrorCategory.RateLimited ? TestStatus.Warning : TestStatus.Failed,
                ErrorCategory = category,
                SanitizedErrorMessage = reason,
                Latency = new LatencyMilliseconds((int)sw.ElapsedMilliseconds),
                HttpResponseCode = code,
                RateLimitRemaining = (int?)limits.Remaining,
                RateLimitResetSec = limits.RetryAfterSeconds
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException or InvalidOperationException or JsonException)
        {
            sw.Stop();
            ErrorCategory category = Classifier.Classify(ex);
            return new TestOutcome
            {
                TestType = type,
                Status = TestStatus.Failed,
                ErrorCategory = category,
                SanitizedErrorMessage = category switch
                {
                    ErrorCategory.Timeout => "Connection timed out.",
                    ErrorCategory.DnsError => "Could not resolve the server address (DNS).",
                    ErrorCategory.SslError => "TLS/SSL handshake failed.",
                    ErrorCategory.ProxyError => "The proxy connection failed.",
                    _ => "Network error while reaching the endpoint."
                },
                Latency = new LatencyMilliseconds((int)sw.ElapsedMilliseconds)
            };
        }
        finally
        {
            request.Dispose();
            client.Dispose();
        }
    }

    protected static async Task<IReadOnlyList<string>?> TryParseModelsAsync(HttpResponseMessage response, IProviderAdapter adapter, CancellationToken ct)
    {
        try
        {
            Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                IReadOnlyList<string> models = adapter.ParseModels(doc);
                return models.Count > 0 ? models : null;
            }
        }
        catch
        {
            return null;
        }
    }
}
