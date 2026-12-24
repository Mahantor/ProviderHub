using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Infrastructure.ImportExport;

/// <summary>Quick-copy formatters for provider/key data.</summary>
public sealed class ClipboardFormatter : IClipboardFormatter
{
    public string FormatBaseUrl(Provider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.BaseUrl.OriginalValue;
    }

    public string FormatApiKey(ApiKey apiKey, string plainKey)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return plainKey;
    }

    public string FormatProviderWithKey(Provider provider, string plainKey)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return $"Base URL:\n{provider.BaseUrl.OriginalValue}\n\nAPI Key:\n{plainKey}";
    }

    /// <summary>
    /// Keys only, one per line, and nothing else: the payload is pasted straight into a client,
    /// so a "Provider:"/"Base URL:"/"Keys:" header would have to be deleted by hand every time.
    /// </summary>
    public string FormatAllKeys(Provider provider, IEnumerable<string> plainKeys)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(plainKeys);
        return string.Join(Environment.NewLine, plainKeys.Where(k => !string.IsNullOrWhiteSpace(k)));
    }

    public string FormatForOmniRoute(Provider provider, string plainKey)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{{\n  \"name\": \"{Escape(provider.Name)}\",\n  \"baseUrl\": \"{Escape(provider.BaseUrl.OriginalValue)}\",\n  \"apiKey\": \"{Escape(plainKey)}\",\n  \"apiType\": \"openai\"\n}}");
    }

    public string FormatForNineRouter(Provider provider, string plainKey)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{{\n  \"provider\": \"{Escape(provider.Name)}\",\n  \"url\": \"{Escape(provider.BaseUrl.OriginalValue)}\",\n  \"key\": \"{Escape(plainKey)}\"\n}}");
    }

    public string FormatForOpenCode(Provider provider, string plainKey)
    {
        ArgumentNullException.ThrowIfNull(provider);
        string model = provider.DefaultModelId ?? "gpt-4o-mini";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{{\n  \"$schema\": \"https://opencode.ai/config.json\",\n  \"provider\": {{\n    \"openai\": {{\n      \"npm\": \"@ai-sdk/openai-compatible\",\n      \"options\": {{\n        \"baseURL\": \"{Escape(provider.BaseUrl.OriginalValue)}\",\n        \"apiKey\": \"{Escape(plainKey)}\"\n      }},\n      \"models\": [{{ \"id\": \"{Escape(model)}\" }}]\n    }}\n  }}\n}}");
    }

    private static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace("\"", "\\\"")
        .Replace("\n", "\\n")
        .Replace("\r", "\\r")
        .Replace("\t", "\\t");
}
