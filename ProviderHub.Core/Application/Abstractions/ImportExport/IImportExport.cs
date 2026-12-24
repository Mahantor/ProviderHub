using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Application.Abstractions.ImportExport;

/// <summary>A single parsed import row, still pending duplicate detection.</summary>
public sealed record ImportRow
{
    public required string ProviderName { get; init; }
    public required string BaseUrl { get; init; }
    public required string ApiKey { get; init; }
    public string? KeyLabel { get; init; }
    public ProviderAdapterType AdapterHint { get; init; } = ProviderAdapterType.OpenAICompatible;
    /// <summary>Manual model ids from the block's models section (same for every key row of the block).</summary>
    public IReadOnlyList<string> ManualModels { get; init; } = Array.Empty<string>();
    /// <summary>Tag of the primary Base URL (block / JSON section).</summary>
    public string? PrimaryTag { get; init; }
    /// <summary>Extra tagged URLs (block / JSON section — same for every key row of the block).</summary>
    public IReadOnlyList<ImportExtraUrl> ExtraUrls { get; init; } = Array.Empty<ImportExtraUrl>();
    /// <summary>Plain-text note (block / JSON section).</summary>
    public string? NotePlainText { get; init; }
    public string? Error { get; init; }
    public bool IsValid => string.IsNullOrWhiteSpace(Error);
}

/// <summary>One extra tagged URL on an import row.</summary>
public sealed record ImportExtraUrl
{
    public required string Url { get; init; }
    public string? Tag { get; init; }
}

public sealed record ImportPreview
{
    public IReadOnlyList<ImportRow> Rows { get; init; } = Array.Empty<ImportRow>();
    public int ValidCount => Rows.Count(r => r.IsValid);
    public int InvalidCount => Rows.Count(r => !r.IsValid);
    public int NewProviderCount { get; set; }
    public int ExistingProviderCount { get; set; }
    public int DuplicateKeyCount { get; set; }
}

public interface IImportService
{
    /// <summary>Parses raw text into candidate rows (never touches the DB).</summary>
    ImportPreview Preview(string rawText, CancellationToken ct = default);

    /// <summary>Parses raw text and enriches it with duplicate detection (async, never blocks).</summary>
    Task<ImportPreview> PreviewAsync(string rawText, CancellationToken ct = default);

    /// <summary>Commits a preview: creates providers/keys that pass duplicate detection.</summary>
    Task<Result<int>> ImportAsync(ImportPreview preview, IProgress<string>? progress, CancellationToken ct = default);
}

public interface IExportService
{
    /// <summary>Exports all providers (with masked key hints) in the requested format.</summary>
    Task<string> ExportAsync(ExportFormat format, bool includeKeys, IProgress<string>? progress, CancellationToken ct = default);

    /// <summary>Exports a single provider with its keys in the requested format.</summary>
    Task<string> ExportProviderAsync(ExportFormat format, Provider provider, IReadOnlyList<ApiKey> keys, CancellationToken ct = default);
}

/// <summary>Clipboard payload builders for quick-copy actions.</summary>
public interface IClipboardFormatter
{
    string FormatBaseUrl(Provider provider);
    string FormatApiKey(ApiKey apiKey, string plainKey);
    string FormatProviderWithKey(Provider provider, string plainKey);
    /// <summary>Keys only (one per line), with no provider/base-URL header.</summary>
    string FormatAllKeys(Provider provider, IEnumerable<string> plainKeys);
    string FormatForOmniRoute(Provider provider, string plainKey);
    string FormatForNineRouter(Provider provider, string plainKey);
    string FormatForOpenCode(Provider provider, string plainKey);
}
