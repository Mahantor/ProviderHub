using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Core.Application.Abstractions.Providers;

/// <summary>
/// Normalized interface every provider API adapter implements.
/// Adapters translate between our internal test requests and the
/// provider-specific wire format (OpenAI-compatible, Anthropic, custom REST).
/// </summary>
public interface IProviderAdapter
{
    /// <summary>Builds the request that validates connectivity WITHOUT a key (e.g. GET /v1/models without auth or with harmless auth).</summary>
    HttpRequestMessage BuildConnectivityProbe(Uri baseUrl);

    /// <summary>Builds the request that validates an API key (e.g. GET /v1/models with Bearer).</summary>
    HttpRequestMessage BuildAuthenticationProbe(Uri baseUrl, string plainApiKey);

    /// <summary>Extracts the model list from a successful models response.</summary>
    IReadOnlyList<string> ParseModels(System.Text.Json.JsonDocument document);
}
