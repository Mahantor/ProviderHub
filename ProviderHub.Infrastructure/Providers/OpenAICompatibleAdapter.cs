using System.Text.Json;
using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Infrastructure.Providers;

/// <summary>OpenAI-compatible adapter: GET {base}/models with Authorization: Bearer.</summary>
public sealed class OpenAICompatibleAdapter : IProviderAdapter
{
    public HttpRequestMessage BuildConnectivityProbe(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return new HttpRequestMessage(HttpMethod.Get, Combine(baseUrl, "models"));
    }

    public HttpRequestMessage BuildAuthenticationProbe(Uri baseUrl, string plainApiKey)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(plainApiKey);
        string? safeKey = ProviderHub.Core.Shared.HeaderSecrets.NormalizeApiKey(plainApiKey);
        if (safeKey == null)
            throw new ArgumentException("The API key contains line-break or control characters and cannot be sent in an HTTP header. Re-add it via Bulk add.", nameof(plainApiKey));
        HttpRequestMessage msg = new(HttpMethod.Get, Combine(baseUrl, "models"));
        msg.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", safeKey);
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
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in root.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                    models.Add(item.GetString()!);
                else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String)
                    models.Add(id.GetString()!);
            }
        }
        models.Sort(StringComparer.Ordinal);
        return models;
    }

    internal static Uri Combine(Uri baseUrl, string relativePath)
    {
        string baseStr = baseUrl.ToString().TrimEnd('/');
        return new Uri(baseStr + "/" + relativePath.TrimStart('/'));
    }
}
