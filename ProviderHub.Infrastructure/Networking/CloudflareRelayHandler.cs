using System.Net;
using System.Net.Http.Headers;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Exceptions;

namespace ProviderHub.Infrastructure.Networking;

/// <summary>
/// Delegating handler that relays requests through a Cloudflare Worker:
/// rewrites the request URL to the worker URL and passes the original target
/// in the X-ProviderHub-Target header (plus auth headers when configured).
/// </summary>
public sealed class CloudflareRelayHandler : DelegatingHandler
{
    private readonly CloudflareWorker _worker;

    public CloudflareRelayHandler(CloudflareWorker worker)
    {
        _worker = worker ?? throw new ArgumentNullException(nameof(worker));
        InnerHandler = new SocketsHttpHandler
        {
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 20
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri == null)
            throw new InvalidOperationException("Request must have a URI to be relayed.");

        string originalUrl = request.RequestUri.ToString();
        if (!Uri.TryCreate(_worker.WorkerUrl, UriKind.Absolute, out Uri? workerUri) || workerUri == null)
            throw new ProxyConnectionException(_worker.Id, "Cloudflare Worker URL is not a valid absolute URL.");

        HttpRequestMessage relayed = new(request.Method, workerUri)
        {
            Version = request.Version
        };
        foreach (KeyValuePair<string, object?> opt in request.Options)
            relayed.Options.Set(new HttpRequestOptionsKey<object?>(opt.Key), opt.Value);
        relayed.Content = request.Content;

        relayed.Headers.Add("X-ProviderHub-Target", originalUrl);

        if (_worker.AuthToken != null)
        {
            string token = _worker.AuthToken.RevealCopy();
            if (!string.IsNullOrEmpty(token))
                relayed.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (_worker.WorkerSecret != null)
        {
            string secret = _worker.WorkerSecret.RevealCopy();
            if (!string.IsNullOrEmpty(secret))
                relayed.Headers.Add("X-Worker-Secret", secret);
        }

        return await base.SendAsync(relayed, ct).ConfigureAwait(false);
    }
}
