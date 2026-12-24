using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Testing;

    public sealed class ProxyTester : TesterBase, IProxyTester
{
    private const string PublicIpProbeUrl = "https://api.ipify.org?format=json";
    private const string RelayProbeTarget = "https://httpbin.org";
    private const string RelayProbePath = "/get";

    // NOTE: same captive root-scoped UoW pattern as HttpClientFactoryService/ProxySelector —
    // only used to resolve the linked Cloudflare worker URL for relay rows (Host = "relay").
    private readonly ProviderHub.Core.Application.Abstractions.Data.IUnitOfWork _db;

    public ProxyTester(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits,
        ISecretResolver secrets, ProviderHub.Core.Application.Abstractions.Data.IUnitOfWork db)
        : base(httpFactory, classifier, rateLimits, secrets)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task<TestOutcome> TestProxyAsync(Proxy proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proxy);

        if (proxy.Type == ProxyType.Cloudflare)
        {
            // Relay test, same idea as 9router's testVercelRelay: GET the worker URL
            // with x-relay-target pointing at a tiny public endpoint. The worker
            // forwards and mirrors the upstream status back to us.
            return await TestCloudflareRelayAsync(proxy, ct).ConfigureAwait(false);
        }

        // NOTE: passwords only live in memory right after creation — hydrate from
        // secure storage so proxy auth survives an app restart.
        if (proxy.Password == null && !string.IsNullOrEmpty(proxy.StorageReference))
        {
            try
            {
                string? plain = await Secrets.RevealProxyPasswordAsync(proxy, ct).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(plain))
                    proxy.AttachLoadedPassword(ProtectedString.FromPlaintext(plain));
            }
            catch
            {
                // Best effort — test proceeds without auth.
            }
        }

        HttpClient client;
        try
        {
            client = await CreateTestClientAsync(proxy, timeout: TimeSpan.FromSeconds(20), ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ProxyConnectionException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            // Misconfigured proxy (e.g. relay without a linked worker) — fail fast with the reason.
            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Failed,
                ErrorCategory = ErrorCategory.ProxyError,
                SanitizedErrorMessage = ex is ProxyConnectionException pce ? pce.ProxyDetail : ex.Message,
                Latency = new LatencyMilliseconds(0)
            };
        }
        try
        {
            Stopwatch sw = Stopwatch.StartNew();
            using HttpResponseMessage response = await client.GetAsync(PublicIpProbeUrl, ct).ConfigureAwait(false);
            sw.Stop();
            int latency = (int)sw.ElapsedMilliseconds;

            if (!response.IsSuccessStatusCode)
            {
                ErrorCategory category = Classifier.ClassifyHttpStatus((int)response.StatusCode);
                return new TestOutcome
                {
                    TestType = TestType.Proxy,
                    Status = TestStatus.Failed,
                    ErrorCategory = category,
                    SanitizedErrorMessage = $"Probe endpoint returned HTTP {(int)response.StatusCode}.",
                    Latency = new LatencyMilliseconds(latency),
                    HttpResponseCode = (int)response.StatusCode
                };
            }

            string? publicIp = null;
            string? country = proxy.CountryIso;
            try
            {
                Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                if (doc.RootElement.TryGetProperty("ip", out JsonElement ipEl) && ipEl.ValueKind == JsonValueKind.String)
                    publicIp = ipEl.GetString();
            }
            catch (JsonException)
            {
                // Non-JSON response: still a working proxy, just no IP info.
            }

            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Success,
                Latency = new LatencyMilliseconds(latency),
                HttpResponseCode = (int)response.StatusCode,
                PublicIp = publicIp,
                Country = country
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException or ProxyConnectionException)
        {
            ErrorCategory category = Classifier.Classify(ex is ProxyConnectionException pce && pce.InnerException != null ? pce.InnerException : ex);
            string detail = DescribeProxyFailure(proxy, ex, category);
            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Failed,
                ErrorCategory = category,
                SanitizedErrorMessage = detail,
                Latency = new LatencyMilliseconds(0)
            };
        }
        finally
        {
            client.Dispose();
        }
    }

    /// <summary>
    /// Builds a user-facing cause for a failed proxy probe. Never includes
    /// secret material — only host/port, the SOCKS step, and the transport reason.
    /// </summary>
    private static string DescribeProxyFailure(Proxy proxy, Exception ex, ErrorCategory category)
    {
        string where = proxy.Type == ProxyType.Cloudflare
            ? "Cloudflare relay"
            : $"{proxy.Type} {proxy.Host}:{proxy.Port}";
        // SOCKS handshake errors already name the exact step (greeting/auth/CONNECT).
        if (ex is ProxyConnectionException pce)
            return $"{where} — {pce.ProxyDetail}";
        if (ex.InnerException is ProxyConnectionException innerPce)
            return $"{where} — {innerPce.ProxyDetail}";
        return category switch
        {
            ErrorCategory.Timeout => $"{where} — connection timed out (server not answering within 20s).",
            ErrorCategory.DnsError => $"{where} — could not resolve the proxy host (DNS).",
            ErrorCategory.SslError => $"{where} — TLS handshake with the proxy failed.",
            ErrorCategory.ProxyError => $"{where} — the proxy refused or reset the connection (wrong host/port, or auth required).",
            _ => $"{where} — could not reach the internet through this proxy."
        };
    }

    /// <summary>
    /// Relay liveness probe (9router's testVercelRelay pattern): GET the worker URL
    /// with x-providerhub-target / x-providerhub-path headers (our worker speaks the
    /// x-providerhub-* dialect) and expect the upstream status mirrored back.
    /// The worker record is resolved via the linked CloudflareWorkerId when the
    /// proxy row only carries a placeholder host (older relays stored "relay").
    /// </summary>
    private async Task<TestOutcome> TestCloudflareRelayAsync(Proxy proxy, CancellationToken ct)
    {
        string workerUrl = ResolveRelayWorkerUrl(proxy);
        if (string.IsNullOrWhiteSpace(workerUrl))
        {
            CloudflareWorker? linked = await TryResolveLinkedWorkerAsync(proxy, ct).ConfigureAwait(false);
            if (linked != null && !string.IsNullOrWhiteSpace(linked.WorkerUrl))
                workerUrl = linked.WorkerUrl;
        }
        if (!Uri.TryCreate(workerUrl, UriKind.Absolute, out Uri? workerUri) || workerUri == null)
        {
            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Failed,
                ErrorCategory = ErrorCategory.ProxyError,
                SanitizedErrorMessage = "Relay worker URL is not a valid absolute URL.",
                Latency = new LatencyMilliseconds(0)
            };
        }

        using HttpClient client = new(new SocketsHttpHandler
        {
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15)
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        try
        {
            Stopwatch sw = Stopwatch.StartNew();
            using HttpRequestMessage probe = new(HttpMethod.Get, workerUri);
            probe.Headers.Add("x-providerhub-target", RelayProbeTarget);
            probe.Headers.Add("x-providerhub-path", RelayProbePath);
            using HttpResponseMessage response = await client.SendAsync(probe, ct).ConfigureAwait(false);
            sw.Stop();
            int latency = (int)sw.ElapsedMilliseconds;
            if (response.IsSuccessStatusCode)
            {
                return new TestOutcome
                {
                    TestType = TestType.Proxy,
                    Status = TestStatus.Success,
                    Latency = new LatencyMilliseconds(latency),
                    HttpResponseCode = (int)response.StatusCode
                };
            }
            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Failed,
                ErrorCategory = Classifier.ClassifyHttpStatus((int)response.StatusCode),
                SanitizedErrorMessage = $"Relay returned HTTP {(int)response.StatusCode}.",
                Latency = new LatencyMilliseconds(latency),
                HttpResponseCode = (int)response.StatusCode
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException)
        {
            ErrorCategory category = Classifier.Classify(ex);
            return new TestOutcome
            {
                TestType = TestType.Proxy,
                Status = TestStatus.Failed,
                ErrorCategory = category,
                SanitizedErrorMessage = "Relay is unreachable — check the worker URL and deployment.",
                Latency = new LatencyMilliseconds(0)
            };
        }
    }

    /// <summary>Best-effort worker URL from the proxy row itself (full URL or bare host).</summary>
    private static string ResolveRelayWorkerUrl(Proxy proxy)
    {
        string host = (proxy.Host ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(host) || string.Equals(host, "relay", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return host.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? host : $"https://{host}";
    }

    /// <summary>Resolves the linked CloudflareWorkers row for relay proxies (CreateCloudflareRelay stores Host = "relay").</summary>
    private async Task<CloudflareWorker?> TryResolveLinkedWorkerAsync(Proxy proxy, CancellationToken ct)
    {
        try
        {
            if (!proxy.CloudflareWorkerId.HasValue) return null;
            return await _db.CloudflareWorkers.GetByIdAsync(proxy.CloudflareWorkerId.Value, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}

public sealed class CloudflareWorkerTester : TesterBase, ICloudflareWorkerTester
{
    public CloudflareWorkerTester(IHttpClientFactoryService httpFactory, IErrorClassifier classifier, IRateLimitParser rateLimits,
        ISecretResolver secrets)
        : base(httpFactory, classifier, rateLimits, secrets)
    {
    }

    public Task<TestOutcome> TestWorkerAsync(CloudflareWorker worker, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(worker);
        HttpClient client = HttpFactory.CreateCloudflareClient(worker, timeout: TimeSpan.FromSeconds(20));
        HttpRequestMessage probe = new(HttpMethod.Get, new Uri(worker.WorkerUrl, UriKind.Absolute));
        return ExecuteAsync(TestType.CloudflareWorker, client, probe, ct: ct);
    }
}
