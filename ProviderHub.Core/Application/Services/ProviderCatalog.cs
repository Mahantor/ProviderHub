using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Application.Services;

/// <summary>
/// Built-in provider catalog entry (OmniRoute-style): preset providers with
/// display metadata, base URLs, API-key URLs, free-tier notes, and hints.
/// </summary>
public sealed record ProviderCatalogEntry
{
    /// <summary>Stable id used internally (e.g. "openai").</summary>
    public required string Id { get; init; }
    /// <summary>Human-friendly display name.</summary>
    public required string Name { get; init; }
    /// <summary>Two-letter fallback icon (when no icon font glyph).</summary>
    public string TextIcon { get; init; } = "";
    /// <summary>Brand color (hex) used for the icon background.</summary>
    public string Color { get; init; } = "#0078D4";
    /// <summary>Provider logo file under Assets/Providers (e.g. "openai.png"). Null = monogram fallback.</summary>
    public string? IconFile { get; init; }
    /// <summary>Default base URL for the OpenAI/Anthropic-compatible API.</summary>
    public string? BaseUrl { get; init; }
    /// <summary>Wire protocol of the default base URL.</summary>
    public ProviderAdapterType AdapterType { get; init; } = ProviderAdapterType.OpenAICompatible;
    /// <summary>Where the user creates an API key (opened in browser).</summary>
    public string? ApiKeyUrl { get; init; }
    /// <summary>Provider website.</summary>
    public string? Website { get; init; }
    /// <summary>Whether the provider offers a free tier.</summary>
    public bool HasFree { get; init; }
    /// <summary>Short note about the free tier (shown as a green badge tooltip).</summary>
    public string? FreeNote { get; init; }
    /// <summary>Setup hint shown in the add-provider dialog.</summary>
    public string? ApiHint { get; init; }
    /// <summary>Short description shown on the catalog card.</summary>
    public string? Description { get; init; }

    /// <summary>True when a logo file ships for this entry.</summary>
    public bool HasIcon => !string.IsNullOrWhiteSpace(IconFile);

    /// <summary>True for the two "bring your own endpoint" rows (drives the CUSTOM badge).</summary>
    public bool IsCustom => Id != null && Id.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);

    /// <summary>ms-appx URI of the logo (null when none).</summary>
    public string? IconPath => HasIcon ? $"ms-appx:///Assets/Providers/{IconFile}" : null;

    /// <summary>
    /// Tile fill for the picker row: plain white behind real logos (so
    /// white-background PNGs blend in), brand color behind the text monogram
    /// fallback (so dark letters stay readable).
    /// </summary>
    public string TileBackground => HasIcon ? "#FFFFFF" : Color;
}

public static class ProviderCatalog
{
    /// <summary>All built-in presets, ordered by popularity (most-used first).</summary>
    public static readonly IReadOnlyList<ProviderCatalogEntry> All = new[]
    {
        new ProviderCatalogEntry
        {
            Id = "openai", IconFile = "openai.png", Name = "OpenAI", TextIcon = "AI", Color = "#10A37F",
            BaseUrl = "https://api.openai.com/v1",
            ApiKeyUrl = "https://platform.openai.com/api-keys",
            Website = "https://openai.com",
            HasFree = false,
            Description = "GPT models via the official OpenAI API."
        },
        new ProviderCatalogEntry
        {
            Id = "anthropic", IconFile = "anthropic.png", Name = "Anthropic", TextIcon = "AN", Color = "#D97757",
            BaseUrl = "https://api.anthropic.com/v1", AdapterType = ProviderAdapterType.AnthropicCompatible,
            ApiKeyUrl = "https://console.anthropic.com/settings/keys",
            Website = "https://anthropic.com",
            HasFree = false,
            Description = "Claude models via the official Anthropic API."
        },
        new ProviderCatalogEntry
        {
            Id = "openrouter", IconFile = "openrouter.png", Name = "OpenRouter", TextIcon = "OR", Color = "#6467F2",
            BaseUrl = "https://openrouter.ai/api/v1",
            ApiKeyUrl = "https://openrouter.ai/settings/keys",
            Website = "https://openrouter.ai",
            HasFree = true,
            FreeNote = "Free models available (marked :free) — some need a small credit balance to prevent abuse.",
            Description = "Unified gateway to hundreds of models from many providers."
        },
        new ProviderCatalogEntry
        {
            Id = "groq", IconFile = "groq.png", Name = "Groq", TextIcon = "GQ", Color = "#F55036",
            BaseUrl = "https://api.groq.com/openai/v1",
            ApiKeyUrl = "https://console.groq.com/keys",
            Website = "https://groq.com",
            HasFree = true,
            FreeNote = "Generous free tier — fast LPU inference on open models.",
            Description = "Ultra-fast inference for Llama, Mixtral and more."
        },
        new ProviderCatalogEntry
        {
            Id = "google-ai", IconFile = "google-ai.png", Name = "Google AI Studio", TextIcon = "GG", Color = "#4285F4",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
            ApiKeyUrl = "https://aistudio.google.com/app/apikey",
            Website = "https://ai.google.dev",
            HasFree = true,
            FreeNote = "Free tier with Gemini Flash models.",
            Description = "Gemini models with an OpenAI-compatible endpoint."
        },
        new ProviderCatalogEntry
        {
            Id = "mistral", IconFile = "mistral.png", Name = "Mistral AI", TextIcon = "MI", Color = "#FF7000",
            BaseUrl = "https://api.mistral.ai/v1",
            ApiKeyUrl = "https://console.mistral.ai/api-keys",
            Website = "https://mistral.ai",
            HasFree = true,
            FreeNote = "Free tier available with the La Plateforme experiment plan.",
            Description = "Mistral models via the official API."
        },
        new ProviderCatalogEntry
        {
            Id = "cerebras", IconFile = "cerebras.png", Name = "Cerebras", TextIcon = "CB", Color = "#F97316",
            BaseUrl = "https://api.cerebras.ai/v1",
            ApiKeyUrl = "https://cloud.cerebras.ai",
            Website = "https://cerebras.ai",
            HasFree = true,
            FreeNote = "Free tier — extremely fast inference.",
            Description = "Wafer-scale fast inference for open models."
        },
        new ProviderCatalogEntry
        {
            Id = "together", IconFile = "together.png", Name = "Together AI", TextIcon = "TG", Color = "#0F6FFF",
            BaseUrl = "https://api.together.xyz/v1",
            ApiKeyUrl = "https://api.together.ai/settings/api-keys",
            Website = "https://together.ai",
            HasFree = false,
            ApiHint = "Prepaid — requires a minimum $5 credit purchase before API calls work.",
            Description = "Serverless inference for 200+ open models."
        },
        new ProviderCatalogEntry
        {
            Id = "deepinfra", IconFile = "deepinfra.png", Name = "DeepInfra", TextIcon = "DI", Color = "#2563EB",
            BaseUrl = "https://api.deepinfra.com/v1/openai",
            ApiKeyUrl = "https://deepinfra.com/dashboard/tokens",
            Website = "https://deepinfra.com",
            HasFree = true,
            FreeNote = "Some free models available.",
            Description = "Cheap serverless hosting of open models."
        },
        new ProviderCatalogEntry
        {
            Id = "fireworks", IconFile = "fireworks.png", Name = "Fireworks AI", TextIcon = "FW", Color = "#7B2EF2",
            BaseUrl = "https://api.fireworks.ai/inference/v1",
            ApiKeyUrl = "https://fireworks.ai/account/api-keys",
            Website = "https://fireworks.ai",
            HasFree = true,
            FreeNote = "$1 free starter credits on signup.",
            Description = "Fast fine-tuned model inference."
        },
        new ProviderCatalogEntry
        {
            Id = "github-models", IconFile = "github-models.png", Name = "GitHub Models", TextIcon = "GH", Color = "#181717",
            BaseUrl = "https://models.github.ai/inference",
            ApiKeyUrl = "https://github.com/settings/tokens",
            Website = "https://github.com/marketplace/models",
            HasFree = true,
            FreeNote = "Free tier for GitHub users with rate limits.",
            Description = "Experiment with hosted models through your GitHub account."
        },
        new ProviderCatalogEntry
        {
            Id = "nvidia", IconFile = "nvidia.png", Name = "NVIDIA NIM", TextIcon = "NV", Color = "#76B900",
            BaseUrl = "https://integrate.api.nvidia.com/v1",
            ApiKeyUrl = "https://build.nvidia.com",
            Website = "https://nvidia.com",
            HasFree = true,
            FreeNote = "Free credits on signup (1000 requests).",
            Description = "NVIDIA-hosted open models with a build.nvidia.com key."
        },
        new ProviderCatalogEntry
        {
            Id = "ollama", IconFile = "ollama.png", Name = "Ollama (Local)", TextIcon = "OL", Color = "#61666B",
            BaseUrl = "http://localhost:11434/v1",
            ApiKeyUrl = "https://ollama.com",
            Website = "https://ollama.com",
            HasFree = true,
            FreeNote = "Runs entirely on your machine — no key required (leave it empty).",
            ApiHint = "No API key needed for local Ollama. Start it with: ollama serve",
            Description = "Local models on your own machine."
        },
        new ProviderCatalogEntry
        {
            Id = "lmstudio", IconFile = "lmstudio.png", Name = "LM Studio (Local)", TextIcon = "LM", Color = "#5B9D3F",
            BaseUrl = "http://localhost:1234/v1",
            ApiKeyUrl = "https://lmstudio.ai",
            Website = "https://lmstudio.ai",
            HasFree = true,
            FreeNote = "Runs locally — any non-empty key works.",
            Description = "Local GGUF models with an OpenAI-compatible server."
        },
        new ProviderCatalogEntry
        {
            // NOTE: distinct "plug/gear" PNG artwork (NOT the OpenAI brand logo)
            // so the Custom row is never confused with the OpenAI preset. PNG is
            // used deliberately: the add-provider dialog renders icons with a
            // plain Image (Source binding), which cannot rasterize SVG files.
            Id = "custom-openai", IconFile = "custom-openai.png", Name = "Custom OpenAI-Compatible", TextIcon = "CO", Color = "#0078D4",
            BaseUrl = null,
            ApiHint = "Any endpoint that speaks the OpenAI protocol (e.g. vLLM, LiteLLM, one-api).",
            Description = "Bring your own base URL — anything OpenAI-compatible."
        },
        new ProviderCatalogEntry
        {
            // NOTE: distinct "plug/gear" PNG artwork (NOT the Anthropic brand logo)
            // so the Custom row is never confused with the Anthropic preset. PNG is
            // used deliberately: the add-provider dialog renders icons with a
            // plain Image (Source binding), which cannot rasterize SVG files.
            Id = "custom-anthropic", IconFile = "custom-anthropic.png", Name = "Custom Anthropic-Compatible", TextIcon = "CA", Color = "#D97757",
            BaseUrl = null, AdapterType = ProviderAdapterType.AnthropicCompatible,
            ApiHint = "Any endpoint that speaks the Anthropic protocol.",
            Description = "Bring your own base URL — anything Anthropic-compatible."
        },
    };

    public static ProviderCatalogEntry? Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The two generic "bring your own endpoint" rows shown FIRST in the picker,
    /// then the brand presets.
    /// </summary>
    public static IReadOnlyList<ProviderCatalogEntry> PickerOrder { get; } = new[]
    {
        All.First(p => p.Id == "custom-openai"),
        All.First(p => p.Id == "custom-anthropic"),
    }.Concat(All.Where(p => p.Id != "custom-openai" && p.Id != "custom-anthropic")).ToList();

    public static IEnumerable<ProviderCatalogEntry> Search(string query)
    {
        IReadOnlyList<ProviderCatalogEntry> ordered = PickerOrder;
        if (string.IsNullOrWhiteSpace(query)) return ordered;
        string q = query.Trim().ToLowerInvariant();
        return ordered.Where(p =>
            (p.Id + " " + p.Name + " " + (p.Description ?? string.Empty) + " " + (p.BaseUrl ?? string.Empty))
            .ToLowerInvariant().Contains(q));
    }
}
