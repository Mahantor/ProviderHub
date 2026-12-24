using System.Net.Http.Headers;
using System.Text.Json;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.Providers;

public sealed record CloudflareDeployResult
{
    public bool Success { get; init; }
    public string? WorkerUrl { get; init; }
    public string? Error { get; init; }
}

public interface ICloudflareDeployService
{
    /// <summary>
    /// Deploys the relay worker to a Cloudflare account via the REST API
    /// (PUT /accounts/{id}/workers/scripts/{name}) and returns the resulting
    /// workers.dev URL. The token is used once for deployment and never stored.
    /// Progress reports staged status text (upload → route → hostname) so the
    /// caller can show a loading indicator while the relay is being created.
    /// </summary>
    Task<CloudflareDeployResult> DeployRelayAsync(string accountId, string apiToken, string workerName, CancellationToken ct = default, IProgress<string>? progress = null);
}

public sealed class CloudflareRelayWorkerCode
{
    /// <summary>The relay worker source (x-relay-target / x-relay-path header spec, same as 9router).</summary>
    public const string WorkerSource = """
export default {
  async fetch(request, env, ctx) {
    const target = request.headers.get("x-providerhub-target");
    const relayPath = request.headers.get("x-providerhub-path") || "/";
    if (!target) {
      return new Response(JSON.stringify({ error: "Missing x-providerhub-target header" }), {
        status: 400,
        headers: { "content-type": "application/json" },
      });
    }
    const targetUrl = target.replace(/\/$/, "") + relayPath;
    const newRequestInit = {
      method: request.method,
      headers: new Headers(request.headers),
    };
    if (request.method !== "GET" && request.method !== "HEAD") {
      newRequestInit.body = request.body;
      newRequestInit.duplex = "half";
    }
    newRequestInit.headers.delete("x-providerhub-target");
    newRequestInit.headers.delete("x-providerhub-path");
    newRequestInit.headers.delete("host");
    try {
      const response = await fetch(targetUrl, newRequestInit);
      return new Response(response.body, {
        status: response.status,
        headers: response.headers,
      });
    } catch (error) {
      return new Response(JSON.stringify({ error: error.message }), {
        status: 502,
        headers: { "content-type": "application/json" },
      });
    }
  },
};
""";
}
