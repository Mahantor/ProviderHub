using System.Text.Json;
using System.Text.Json.Serialization;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Shared;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.ImportExport;

/// <summary>
/// Exports providers/keys in JSON, plain text, or tool-specific formats.
/// When includeKeys is true, secrets are resolved from secure storage
/// (the caller shows a security warning first).
/// </summary>
public sealed class ExportService(
    IUnitOfWork db,
    IExportKeyProvider keyProvider,
    Microsoft.Extensions.Logging.ILogger<ExportService> log) : IExportService
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IExportKeyProvider _keyProvider = keyProvider ?? throw new ArgumentNullException(nameof(keyProvider));
    private readonly ILogger<ExportService> _log = log ?? throw new ArgumentNullException(nameof(log));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public async Task<string> ExportAsync(ExportFormat format, bool includeKeys, IProgress<string>? progress, CancellationToken ct = default)
    {
        // NOTE: GetPagedAsync clamps page size to 500 — loop pages so large libraries are never truncated.
        List<Provider> allProviders = new();
        int pageNumber = 1;
        while (true)
        {
            PagedResult<Provider> page = await _db.Providers.GetPagedAsync(pageNumber, 500, ct: ct).ConfigureAwait(false);
            allProviders.AddRange(page.Items);
            if (page.Items.Count < 500 || allProviders.Count >= page.TotalCount) break;
            pageNumber++;
        }
        List<ExportEntry> entries = new();
        int i = 0;
        foreach (Provider provider in allProviders)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Collecting {provider.DisplayName} ({++i}/{allProviders.Count})");
            IReadOnlyList<ApiKey> keys = await _db.ApiKeys.GetAllByProviderAsync(provider.Id, ct: ct).ConfigureAwait(false);
            List<ExportKey> exportKeys = new();
            foreach (ApiKey key in keys)
            {
                string? plain = includeKeys ? await _keyProvider.RevealForExportAsync(key, ct).ConfigureAwait(false) : Mask(key);
                exportKeys.Add(new ExportKey { Label = key.Label, Secret = plain, Status = key.Status.ToString(), LastTestStatus = key.LastTestStatus?.ToString() });
            }
            List<string> manuals = await CollectManualModelsAsync(provider.Id, ct).ConfigureAwait(false);
            List<ExportBaseUrl> extras = await CollectExtraBaseUrlsAsync(provider.Id, ct).ConfigureAwait(false);
            string? note = await CollectNotePlainTextAsync(provider.Id, ct).ConfigureAwait(false);
            entries.Add(new ExportEntry
            {
                Name = provider.Name,
                DisplayName = provider.DisplayName,
                BaseUrl = provider.BaseUrl.OriginalValue,
                PrimaryTag = string.IsNullOrWhiteSpace(provider.PrimaryBaseUrlTag) ? null : provider.PrimaryBaseUrlTag,
                ExtraBaseUrls = extras,
                AdapterType = provider.AdapterType.ToString(),
                Description = provider.Description,
                Enabled = provider.IsEnabled,
                Keys = exportKeys,
                ManualModels = manuals,
                Note = note
            });
        }

        return format switch
        {
            ExportFormat.Json => JsonSerializer.Serialize(entries, JsonOptions),
            ExportFormat.OmniRoute => BuildOmniRoute(entries),
            ExportFormat.NineRouter => BuildNineRouter(entries),
            ExportFormat.OpenCode => BuildOpenCode(entries),
            ExportFormat.Text => BuildText(entries),
            _ => JsonSerializer.Serialize(entries, JsonOptions)
        };
    }

    public async Task<string> ExportProviderAsync(ExportFormat format, Provider provider, IReadOnlyList<ApiKey> keys, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(keys);

        List<ExportKey> exportKeys = new();
        foreach (ApiKey key in keys)
        {
            string? plain = await _keyProvider.RevealForExportAsync(key, ct).ConfigureAwait(false);
            exportKeys.Add(new ExportKey { Label = key.Label, Secret = plain, Status = key.Status.ToString(), LastTestStatus = key.LastTestStatus?.ToString() });
        }
        // NOTE: single-provider export always includes real keys — and manual
        // models for the text layout (other formats ignore the list).
        List<string> manuals = format == ExportFormat.Text
            ? await CollectManualModelsAsync(provider.Id, ct).ConfigureAwait(false)
            : new();
        List<ExportBaseUrl> extras = await CollectExtraBaseUrlsAsync(provider.Id, ct).ConfigureAwait(false);
        string? note = await CollectNotePlainTextAsync(provider.Id, ct).ConfigureAwait(false);
        ExportEntry entry = new()
        {
            Name = provider.Name,
            DisplayName = provider.DisplayName,
            BaseUrl = provider.BaseUrl.OriginalValue,
            PrimaryTag = string.IsNullOrWhiteSpace(provider.PrimaryBaseUrlTag) ? null : provider.PrimaryBaseUrlTag,
            ExtraBaseUrls = extras,
            AdapterType = provider.AdapterType.ToString(),
            Description = provider.Description,
            Enabled = provider.IsEnabled,
            Keys = exportKeys,
            ManualModels = manuals,
            Note = note
        };
        List<ExportEntry> list = new() { entry };

        return format switch
        {
            ExportFormat.Json => JsonSerializer.Serialize(list, JsonOptions),
            ExportFormat.OmniRoute => BuildOmniRoute(list),
            ExportFormat.NineRouter => BuildNineRouter(list),
            ExportFormat.OpenCode => BuildOpenCode(list),
            ExportFormat.Text => BuildText(list),
            _ => JsonSerializer.Serialize(list, JsonOptions)
        };
    }

    /// <summary>
    /// Manual model ids for the text layout (IsSynced=false only — synced
    /// rows are re-discoverable via /models and never stored in text).
    /// </summary>
    private async Task<List<string>> CollectManualModelsAsync(Guid providerId, CancellationToken ct)
    {
        IReadOnlyList<ProviderModel> models = await _db.Models.GetAllByProviderAsync(providerId, ct: ct).ConfigureAwait(false);
        return models
            .Where(m => !m.IsSynced && !string.IsNullOrWhiteSpace(m.ModelId))
            .Select(m => m.ModelId.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();
    }

    private async Task<List<ExportBaseUrl>> CollectExtraBaseUrlsAsync(Guid providerId, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ProviderBaseUrl> rows = await _db.BaseUrls.GetAllByProviderAsync(providerId, ct).ConfigureAwait(false);
            return rows
                .Where(b => !string.IsNullOrWhiteSpace(b.Url.OriginalValue))
                .Select(b => new ExportBaseUrl
                {
                    Url = b.Url.OriginalValue.Trim(),
                    Tag = string.IsNullOrWhiteSpace(b.Tag) ? null : b.Tag!.Trim()
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Extra Base URLs unavailable for export.");
            return new();
        }
    }

    /// <summary>Plain text of the provider note (RTF stripped to text) — null when none.</summary>
    public static async Task<string?> CollectNotePlainTextAsync(IUnitOfWork db, Guid providerId, CancellationToken ct)
    {
        try
        {
            ProviderNote? note = await db.Notes.GetByProviderAsync(providerId, ct).ConfigureAwait(false);
            string? rtf = note?.RtfContent;
            if (string.IsNullOrWhiteSpace(rtf)) return null;
            string plain = StripRtfToPlainText(rtf);
            return string.IsNullOrWhiteSpace(plain) ? null : plain.Trim();
        }
        catch
        {
            return null;
        }
    }

    private Task<string?> CollectNotePlainTextAsync(Guid providerId, CancellationToken ct)
        => CollectNotePlainTextAsync(_db, providerId, ct);

    /// <summary>Best-effort RTF → plain text (pictures/object blobs dropped, line breaks kept).</summary>
    public static string StripRtfToPlainText(string rtf)
    {
        try
        {
            // Drop \pict…} blobs entirely (they are huge hex dumps, never text).
            string s = System.Text.RegularExpressions.Regex.Replace(rtf,
                @"\{\\pict[^{}]*(?:\{[^{}]*\}[^{}]*)*\}", string.Empty,
                System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = s.Replace(@"\par", "\n").Replace(@"\line", "\n").Replace(@"\tab", "\t");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\\'[0-9a-fA-F]{2}", string.Empty);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\\[a-zA-Z]+\d* ?", string.Empty);
            s = s.Replace("{", string.Empty).Replace("}", string.Empty).Replace("\\", string.Empty);
            string[] lines = s.Split('\n').Select(l => l.TrimEnd()).ToArray();
            int a = 0, b = lines.Length - 1;
            while (a <= b && lines[a].Length == 0) a++;
            while (b >= a && lines[b].Length == 0) b--;
            return a > b ? string.Empty : string.Join("\n", lines, a, b - a + 1);
        }
        catch { return string.Empty; }
    }

    private static string Mask(ApiKey key) => Core.Application.Services.ProviderTxtFormat.MaskedKeyPlaceholder;

    private static string BuildOmniRoute(IReadOnlyList<ExportEntry> entries)
    {
        List<Dictionary<string, object>> result = new();
        foreach (ExportEntry e in entries)
        {
            foreach (ExportKey k in e.Keys)
            {
                result.Add(new Dictionary<string, object>
                {
                    ["name"] = string.IsNullOrWhiteSpace(k.Label) ? e.Name : $"{e.Name} — {k.Label}",
                    ["baseUrl"] = e.BaseUrl,
                    ["apiKey"] = k.Secret ?? string.Empty,
                    ["apiType"] = "openai"
                });
            }
        }
        return JsonSerializer.Serialize(result, JsonOptions);
    }

    private static string BuildNineRouter(IReadOnlyList<ExportEntry> entries)
    {
        List<Dictionary<string, object>> result = new();
        foreach (ExportEntry e in entries)
        {
            foreach (ExportKey k in e.Keys)
            {
                result.Add(new Dictionary<string, object>
                {
                    ["provider"] = e.Name,
                    ["url"] = e.BaseUrl,
                    ["key"] = k.Secret ?? string.Empty
                });
            }
        }
        return JsonSerializer.Serialize(result, JsonOptions);
    }

    private static string BuildOpenCode(IReadOnlyList<ExportEntry> entries)
    {
        Dictionary<string, Dictionary<string, Dictionary<string, object>>> providers = new();
        foreach (ExportEntry e in entries)
        {
            foreach (ExportKey k in e.Keys)
            {
                providers[$"{e.Name}-{k.Label}".Replace(' ', '-').ToLowerInvariant()] = new Dictionary<string, Dictionary<string, object>>
                {
                    ["npm"] = new Dictionary<string, object> { ["value"] = "@ai-sdk/openai-compatible" },
                    ["options"] = new Dictionary<string, object>
                    {
                        ["baseURL"] = e.BaseUrl,
                        ["apiKey"] = k.Secret ?? string.Empty
                    }
                };
            }
        }
        Dictionary<string, object> root = new() { ["provider"] = providers };
        return JsonSerializer.Serialize(root, JsonOptions);
    }

    /// <summary>
    /// Text export — the EXACT portable block layout (see
    /// <see cref="Core.Application.Services.ProviderTxtFormat"/>): leading blank
    /// line, name, blank, URL, blank, one key per line, then (only when manual
    /// models exist) a blank line + one model id per line, then the optional
    /// new-sections area (primary tag / extra URLs / note) + the 45-dash
    /// separator. When includeKeys is false the placeholder (***) keeps the
    /// same line structure.
    /// NOTE: OmniRoute / 9Router / OpenCode are external tool formats (fixed
    /// schema: one baseUrl per entry) — new sections ship in our own JSON +
    /// Text formats only.
    /// </summary>
    private static string BuildText(IReadOnlyList<ExportEntry> entries)
    {
        System.Text.StringBuilder sb = new();
        for (int i = 0; i < entries.Count; i++)
        {
            ExportEntry e = entries[i];
            string name = string.IsNullOrWhiteSpace(e.DisplayName) ? e.Name : e.DisplayName;
            List<string> secrets = new();
            foreach (ExportKey k in e.Keys)
            {
                string s = (k.Secret ?? string.Empty).Trim();
                if (s.Length > 0) secrets.Add(s);
            }
            sb.AppendLine();
            sb.Append(Core.Application.Services.ProviderTxtFormat.BuildFileBodyFull(
                name, e.BaseUrl, secrets, e.ManualModels, e.PrimaryTag,
                e.ExtraBaseUrls.Select(x => (x.Url, x.Tag)), e.Note));
            sb.AppendLine(Core.Application.Services.ProviderTxtFormat.SeparatorLine);
            if (i < entries.Count - 1)
            {
                sb.AppendLine();
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }
}

/// <summary>Abstraction so export code never depends on secure storage directly (testable).</summary>
public interface IExportKeyProvider
{
    Task<string?> RevealForExportAsync(ApiKey apiKey, CancellationToken ct = default);
}
