using ProviderHub.Core.Application.Abstractions.Providers;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Infrastructure.Providers;

public sealed class ProviderAdapterFactory : IProviderAdapterFactory
{
    private static readonly OpenAICompatibleAdapter OpenAI = new();
    private static readonly AnthropicCompatibleAdapter Anthropic = new();
    private static readonly CustomRestAdapter Custom = new();

    public IProviderAdapter For(ProviderAdapterType type) => type switch
    {
        ProviderAdapterType.OpenAICompatible => OpenAI,
        ProviderAdapterType.AnthropicCompatible => Anthropic,
        ProviderAdapterType.CustomRest => Custom,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown provider adapter type.")
    };
}
