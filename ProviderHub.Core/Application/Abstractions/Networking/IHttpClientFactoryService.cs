using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Core.Application.Abstractions.Networking;

/// <summary>
/// Builds configured HttpClient instances, applying proxy handlers
/// (HTTP/HTTPS/SOCKS4/SOCKS5/Cloudflare) when a proxy is selected.
/// </summary>
public interface IHttpClientFactoryService
{
    /// <summary>Creates a new HttpClient. When <paramref name="proxy"/> is non-null its handler chain is applied.</summary>
    HttpClient CreateClient(Proxy? proxy = null, TimeSpan? timeout = null);

    /// <summary>
    /// Async variant that also resolves Cloudflare relay proxies to their worker.
    /// Use this from all test paths so relay proxies work everywhere.
    /// </summary>
    Task<HttpClient> CreateClientAsync(Proxy? proxy = null, TimeSpan? timeout = null, CancellationToken ct = default);

    /// <summary>Creates a HttpClient that routes through the given Cloudflare Worker.</summary>
    HttpClient CreateCloudflareClient(CloudflareWorker worker, TimeSpan? timeout = null);
}
