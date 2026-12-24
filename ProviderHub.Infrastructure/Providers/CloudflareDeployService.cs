using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Providers;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>
/// Deploys the ProviderHub relay worker to Cloudflare via the REST API:
/// PUT /accounts/{accountId}/workers/scripts/{name} with multipart metadata,
/// then enables the workers.dev subdomain route.
/// </summary>
public sealed class CloudflareDeployService : ICloudflareDeployService
{
    private static readonly HttpClient Http = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    public async Task<CloudflareDeployResult> DeployRelayAsync(string accountId, string apiToken, string workerName, CancellationToken ct = default, IProgress<string>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiToken);
        string name = string.IsNullOrWhiteSpace(workerName)
            ? $"providerhub-relay-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}"
            : workerName.Trim().ToLowerInvariant().Replace(' ', '-');

        try
        {
            // 1) Upload the worker script (multipart, module syntax).
            progress?.Report("Uploading worker script…");
            Uri uploadUrl = new($"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(accountId)}/workers/scripts/{Uri.EscapeDataString(name)}");
            using MultipartFormDataContent form = new();
            StringContent scriptContent = new(CloudflareRelayWorkerCode.WorkerSource, System.Text.Encoding.UTF8, "application/javascript+module");
            scriptContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = "index.js",
                FileName = "index.js"
            };
            form.Add(scriptContent);

            string metadata = JsonSerializer.Serialize(new
            {
                main_module = "index.js",
                compatibility_date = "2024-03-20",
                observability = new { enabled = true }
            });
            StringContent metadataContent = new(metadata, System.Text.Encoding.UTF8, "application/json");
            metadataContent.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = "metadata",
                FileName = "metadata.json"
            };
            form.Add(metadataContent);

            using HttpRequestMessage uploadRequest = new(HttpMethod.Put, uploadUrl) { Content = form };
            uploadRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            using HttpResponseMessage uploadResponse = await Http.SendAsync(uploadRequest, ct).ConfigureAwait(false);
            string uploadBody = await uploadResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!uploadResponse.IsSuccessStatusCode)
                return new CloudflareDeployResult { Error = $"Worker upload failed: HTTP {(int)uploadResponse.StatusCode} — {ExtractCfError(uploadBody) ?? uploadResponse.ReasonPhrase}" };

            // 2) Enable the workers.dev subdomain route for this script.
            progress?.Report("Enabling workers.dev route…");
            Uri subdomainUrl = new($"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(accountId)}/workers/scripts/{Uri.EscapeDataString(name)}/subdomain");
            string enablePayload = JsonSerializer.Serialize(new { enabled = true });
            using HttpRequestMessage subRequest = new(HttpMethod.Post, subdomainUrl)
            {
                Content = new StringContent(enablePayload, System.Text.Encoding.UTF8, "application/json")
            };
            subRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            using HttpResponseMessage subResponse = await Http.SendAsync(subRequest, ct).ConfigureAwait(false);
            string subBody = await subResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!subResponse.IsSuccessStatusCode)
                return new CloudflareDeployResult { Error = $"Worker uploaded, but enabling the workers.dev route failed: {ExtractCfError(subBody) ?? subResponse.ReasonPhrase}" };

            // 3) Resolve the workers.dev hostname for the account.
            progress?.Report("Resolving worker address…");
            Uri domainUrl = new($"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(accountId)}/workers/subdomain");
            using HttpRequestMessage domainRequest = new(HttpMethod.Get, domainUrl);
            domainRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            using HttpResponseMessage domainResponse = await Http.SendAsync(domainRequest, ct).ConfigureAwait(false);
            string domainBody = await domainResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            string? subdomain = null;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(domainBody);
                if (doc.RootElement.TryGetProperty("result", out JsonElement result) && result.ValueKind == JsonValueKind.Object
                    && result.TryGetProperty("subdomain", out JsonElement subEl) && subEl.ValueKind == JsonValueKind.String)
                    subdomain = subEl.GetString();
            }
            catch (JsonException) { }

            string workerUrl = subdomain != null ? $"https://{name}.{subdomain}.workers.dev" : $"https://{name}.<account>.workers.dev";
            return new CloudflareDeployResult { Success = true, WorkerUrl = workerUrl };
        }
        catch (Exception ex)
        {
            return new CloudflareDeployResult { Error = ex.Message };
        }
    }

    private static string? ExtractCfError(string body)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement err in errors.EnumerateArray())
                {
                    if (err.TryGetProperty("message", out JsonElement msg) && msg.ValueKind == JsonValueKind.String)
                        return msg.GetString();
                }
            }
        }
        catch (JsonException) { }
        return null;
    }
}
