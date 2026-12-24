using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Providers;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>
/// Custom REST adapter: probes {base}/models without auth-specific headers
/// and tolerates several model-list JSON shapes.
/// </summary>
public sealed class CustomRestAdapter : IProviderAdapter
{
    public HttpRequestMessage BuildConnectivityProbe(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return new HttpRequestMessage(HttpMethod.Get, OpenAICompatibleAdapter.Combine(baseUrl, "models"));
    }

    public HttpRequestMessage BuildAuthenticationProbe(Uri baseUrl, string plainApiKey)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(plainApiKey);
        string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainApiKey);
        if (safeKey == null)
            throw new ArgumentException("The API key contains line-break or control characters and cannot be sent in an HTTP header. Re-add it via Bulk add.", nameof(plainApiKey));
        HttpRequestMessage msg = new(HttpMethod.Get, OpenAICompatibleAdapter.Combine(baseUrl, "models"));
        msg.Headers.Add("X-API-Key", safeKey);
        return msg;
    }

    public IReadOnlyList<string> ParseModels(JsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<string> models = new();
        void ExtractFrom(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement child in element.EnumerateArray()) ExtractFrom(child);
            }
            else if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    if (prop.NameEquals("id") && prop.Value.ValueKind == JsonValueKind.String)
                        models.Add(prop.Value.GetString()!);
                    else if (prop.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                        ExtractFrom(prop.Value);
                }
            }
        }
        ExtractFrom(document.RootElement);
        models.Sort(StringComparer.Ordinal);
        return models;
    }
}
