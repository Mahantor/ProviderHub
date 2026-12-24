using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Providers;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>Anthropic-compatible adapter: GET {base}/models with x-api-key header.</summary>
public sealed class AnthropicCompatibleAdapter : IProviderAdapter
{
    private const string AnthropicVersion = "2023-06-01";

    public HttpRequestMessage BuildConnectivityProbe(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        HttpRequestMessage msg = new(HttpMethod.Get, OpenAICompatibleAdapter.Combine(baseUrl, "models"));
        msg.Headers.Add("anthropic-version", AnthropicVersion);
        return msg;
    }

    public HttpRequestMessage BuildAuthenticationProbe(Uri baseUrl, string plainApiKey)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(plainApiKey);
        string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainApiKey);
        if (safeKey == null)
            throw new ArgumentException("The API key contains line-break or control characters and cannot be sent in an HTTP header. Re-add it via Bulk add.", nameof(plainApiKey));
        HttpRequestMessage msg = new(HttpMethod.Get, OpenAICompatibleAdapter.Combine(baseUrl, "models"));
        msg.Headers.Add("x-api-key", safeKey);
        msg.Headers.Add("anthropic-version", AnthropicVersion);
        return msg;
    }

    public IReadOnlyList<string> ParseModels(JsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<string> models = new();
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in data.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String)
                    models.Add(id.GetString()!);
            }
        }
        models.Sort(StringComparer.Ordinal);
        return models;
    }
}
