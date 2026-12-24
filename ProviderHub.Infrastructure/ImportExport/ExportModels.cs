using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;

namespace ProviderHub.Infrastructure.ImportExport;

public sealed class SecretResolverKeyProvider : IExportKeyProvider
{
    private readonly ISecretResolver _secrets;

    public SecretResolverKeyProvider(ISecretResolver secrets)
    {
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    }

    public Task<string?> RevealForExportAsync(ApiKey apiKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return _secrets.RevealApiKeySecretAsync(apiKey, ct);
    }
}

internal sealed record ExportEntry
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    /// <summary>Tag of the primary Base URL (null when none).</summary>
    public string? PrimaryTag { get; init; }
    /// <summary>Extra tagged Base URLs.</summary>
    public List<ExportBaseUrl> ExtraBaseUrls { get; init; } = new();
    public string AdapterType { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool Enabled { get; init; }
    public List<ExportKey> Keys { get; init; } = new();
    /// <summary>User-added manual model ids (IsSynced=false) for the text layout.</summary>
    public List<string> ManualModels { get; init; } = new();
    /// <summary>Plain-text note (null when none).</summary>
    public string? Note { get; init; }
}

internal sealed record ExportBaseUrl
{
    public string Url { get; init; } = string.Empty;
    public string? Tag { get; init; }
}

internal sealed record ExportKey
{
    public string Label { get; init; } = string.Empty;
    public string? Secret { get; init; }
    public string Status { get; init; } = string.Empty;
    public string? LastTestStatus { get; init; }
}
