using System.Net;
using System.Net.Sockets;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.Networking;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Networking;

/// <summary>
/// Central HttpClient factory. Creates clients with the correct proxy handler chain:
/// HTTP(S) via WebProxy, SOCKS4/5 via SocketsHttpHandler ConnectCallback (SocksTunnel,
/// TLS is layered automatically on the returned plain stream),
/// Cloudflare relays via a delegating handler that rewrites request URLs through the worker.
/// </summary>
public sealed class HttpClientFactoryService : IHttpClientFactoryService
{
    // NOTE: Singleton holding the root-scoped UoW — same captive pattern as ProxySelector.
    // Only used for Cloudflare worker lookups (no state is cached here).
    private readonly IUnitOfWork _db;

    public HttpClientFactoryService(IUnitOfWork db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public HttpClient CreateClient(Proxy? proxy = null, TimeSpan? timeout = null)
    {
        SocketsHttpHandler handler = new()
        {
            UseProxy = false,
            ConnectTimeout = timeout ?? TimeSpan.FromSeconds(Constants.DefaultTestTimeoutSeconds),
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 20
        };

        if (proxy != null && proxy.IsEnabled)
        {
            switch (proxy.Type)
            {
                case ProxyType.Http or ProxyType.Https:
                    WebProxy webProxy = new(proxy.Type == ProxyType.Https ? $"https://{proxy.Host}:{proxy.Port}" : $"http://{proxy.Host}:{proxy.Port}", BypassOnLocal: false);
                    if (proxy.AuthMethod == ProxyAuthenticationMethod.Basic && !string.IsNullOrEmpty(proxy.Username) && proxy.Password != null)
                    {
                        string password = proxy.Password.RevealCopy();
                        webProxy.Credentials = new NetworkCredential(proxy.Username, password);
                    }
                    handler.UseProxy = true;
                    handler.Proxy = webProxy;
                    break;

                case ProxyType.Socks4 or ProxyType.Socks5:
                    Proxy captured = proxy;
                    handler.ConnectCallback = async (context, ct) =>
                        await SocksTunnel.ConnectAsync(captured, context.DnsEndPoint.Host, context.DnsEndPoint.Port, ct).ConfigureAwait(false);
                    break;

                case ProxyType.Cloudflare:
                    throw new ProxyConnectionException(proxy.Id,
                        "Cloudflare relay proxies need their worker resolved first — the test engine does this automatically. " +
                        "If you see this error, report it as a bug.");

                default:
                    throw new ArgumentOutOfRangeException(nameof(proxy), proxy.Type, "Unsupported proxy type.");
            }
        }

        return new HttpClient(handler)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(Constants.DefaultTestTimeoutSeconds)
        };
    }

    public async Task<HttpClient> CreateClientAsync(Proxy? proxy = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (proxy != null && proxy.IsEnabled && proxy.Type == ProxyType.Cloudflare)
        {
            if (!proxy.CloudflareWorkerId.HasValue)
                throw new ProxyConnectionException(proxy.Id, "Cloudflare relay proxy has no linked worker. Redeploy the relay from the Proxies page.");
            CloudflareWorker? worker = await _db.CloudflareWorkers.GetByIdAsync(proxy.CloudflareWorkerId.Value, ct).ConfigureAwait(false);
            if (worker == null || !worker.IsEnabled)
                throw new ProxyConnectionException(proxy.Id, "Linked Cloudflare worker is missing or disabled. Redeploy the relay from the Proxies page.");
            return CreateCloudflareClient(worker, timeout);
        }
        return CreateClient(proxy, timeout);
    }

    public HttpClient CreateCloudflareClient(CloudflareWorker worker, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(worker);
        CloudflareRelayHandler relay = new(worker);
        return new HttpClient(relay)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(Constants.DefaultTestTimeoutSeconds)
        };
    }
}
