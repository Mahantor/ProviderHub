using System.Text.Json;
using System.Text.RegularExpressions;
using ProviderHub.Core.Application.Abstractions.Data;
using ProviderHub.Core.Application.Abstractions.ImportExport;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;
using Microsoft.Extensions.Logging;

namespace ProviderHub.Infrastructure.ImportExport;

/// <summary>
/// Parses raw text (pipe-separated / CSV / JSON lines) into import rows,
/// detects duplicates, and commits new providers + keys atomically per row.
/// </summary>
public sealed class ImportService(
    IUnitOfWork db,
    IFingerprintService fingerprints,
    ISecretResolver secrets,
    IMultiBackendSecureStorageService storage,
    Microsoft.Extensions.Logging.ILogger<ImportService> log) : IImportService
{
    private readonly IUnitOfWork _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IFingerprintService _fingerprints = fingerprints ?? throw new ArgumentNullException(nameof(fingerprints));
    private readonly ISecretResolver _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    private readonly IMultiBackendSecureStorageService _storage = storage ?? throw new ArgumentNullException(nameof(storage));
    private readonly ILogger<ImportService> _log = log ?? throw new ArgumentNullException(nameof(log));

    public async Task<ImportPreview> PreviewAsync(string rawText, CancellationToken ct = default)
    {
        ImportPreview preview = Preview(rawText, ct);
        foreach (ImportRow row in preview.Rows.Where(r => r.IsValid))
        {
            NormalizedUrl url;
            try { url = NormalizedUrl.Parse(row.BaseUrl); }
            catch { continue; }
            Provider? existing = await _db.Providers.FindByNormalizedUrlAsync(url, ct).ConfigureAwait(false);
            if (existing != null)
            {
                preview.ExistingProviderCount++;
                Fingerprint fp = _fingerprints.ComputeApiKeyFingerprint(row.ApiKey);
                if (await _db.ApiKeys.ExistsByFingerprintAsync(existing.Id, fp, ct).ConfigureAwait(false))
                    preview.DuplicateKeyCount++;
            }
            else
            {
                preview.NewProviderCount++;
            }
        }
        return preview;
    }

    public ImportPreview Preview(string rawText, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawText);

        List<ImportRow> rows = new();

        // First: portable block format (name / blank / url / blank / keys...,
        // blocks split by the 45-dash separator). A block yields one row PER KEY
        // so the normal commit path (duplicate detection, secure storage) applies.
        bool sawBlock = false;
        foreach (Core.Application.Services.ProviderTxtBlock block in Core.Application.Services.ProviderTxtFormat.SplitBlocks(rawText))
        {
            if (!block.HasNameOrUrl) continue;
            // A block only counts when it looks like the portable layout: a URL as
            // the second meaningful line. Otherwise fall through to legacy parsing.
            if (block.BaseUrl.Length == 0) continue;
            if (!Uri.TryCreate(block.BaseUrl, UriKind.Absolute, out Uri? buri) || buri == null
                || (buri.Scheme != "http" && buri.Scheme != "https"))
                continue;
            if (block.Name.Length == 0) continue;
            sawBlock = true;
            if (block.Keys.Count == 0)
            {
                rows.Add(new ImportRow { ProviderName = block.Name, BaseUrl = block.BaseUrl, ApiKey = string.Empty, Error = "Block has no API keys." });
                continue;
            }
            // Manual models ride along on every key row of the block (commit
            // dedups by ModelId, so repetition is harmless). Same for the new
            // sections (primary tag / extra URLs / note).
            IReadOnlyList<string> blockModels = block.Models
                .Select(m => m.Trim())
                .Where(m => m.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            IReadOnlyList<ImportExtraUrl> blockExtras = block.ExtraUrls
                .Where(x => !string.IsNullOrWhiteSpace(x.Url))
                .Select(x => new ImportExtraUrl { Url = x.Url.Trim(), Tag = string.IsNullOrWhiteSpace(x.Tag) ? null : x.Tag!.Trim() })
                .Distinct()
                .ToList();
            string blockTag = block.PrimaryTag?.Trim() ?? string.Empty;
            string blockNote = block.NotePlainText?.Trim() ?? string.Empty;
            foreach (string key in block.Keys)
            {
                string k = key.Trim();
                if (k.Length == 0) continue;
                // Placeholder from a masked export is not a real key.
                if (string.Equals(k, Core.Application.Services.ProviderTxtFormat.MaskedKeyPlaceholder, StringComparison.Ordinal))
                {
                    rows.Add(new ImportRow { ProviderName = block.Name, BaseUrl = block.BaseUrl, ApiKey = string.Empty, Error = "Masked placeholder is not a real key — export with real keys instead." });
                    continue;
                }
                rows.Add(new ImportRow
                {
                    ProviderName = block.Name, BaseUrl = block.BaseUrl, ApiKey = k, ManualModels = blockModels,
                    PrimaryTag = blockTag.Length > 0 ? blockTag : null,
                    ExtraUrls = blockExtras,
                    NotePlainText = blockNote.Length > 0 ? blockNote : null
                });
            }
        }
        if (sawBlock)
        {
            ImportPreview blockPreview = new() { Rows = rows };
            return blockPreview;
        }

        // Legacy shapes: one provider+key per line (pipe/CSV/JSON).
        // PLUS: whole-file JSON arrays/objects from our own Export (Json,
        // OmniRoute, 9Router, OpenCode formats) — so Export As File round-trips
        // through Import From File for all 5 formats.
        // Note: WinUI TextBox separates lines with '\r' — split on all newline shapes.
        string trimmed = rawText.Trim();
        if (trimmed.StartsWith('[') || (trimmed.StartsWith('{') && !trimmed.Contains('\n') && LooksLikeExportArray(trimmed)))
        {
            List<ImportRow> jsonRows = ParseJsonDocument(trimmed);
            if (jsonRows.Count > 0)
                return new ImportPreview { Rows = jsonRows };
            // Fall through to line parsing when the document is not ours.
        }
        string[] lines = rawText.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
            // Skip stray separators in legacy pastes (never a key).
            if (Core.Application.Services.ProviderTxtFormat.IsSeparatorLine(line)) continue;

            if (line.StartsWith('{'))
            {
                rows.Add(ParseJsonLine(line));
                continue;
            }

            string[] parts = line.Split('|', ',', '\t');
            if (parts.Length < 2)
            {
                rows.Add(new ImportRow { ProviderName = line, BaseUrl = string.Empty, ApiKey = string.Empty, Error = "Line must contain at least: Name | BaseUrl | Key" });
                continue;
            }

            string name = parts[0].Trim();
            string baseUrl = parts[1].Trim();
            string apiKey = parts.Length > 2 ? parts[2].Trim() : string.Empty;
            string? label = parts.Length > 3 ? parts[3].Trim() : null;

            ImportRow row = new() { ProviderName = name, BaseUrl = baseUrl, ApiKey = apiKey, KeyLabel = label };
            if (string.IsNullOrWhiteSpace(name))
                row = row with { Error = "Provider name is empty." };
            else if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri) || uri == null || (uri.Scheme != "http" && uri.Scheme != "https"))
                row = row with { Error = $"Invalid base URL: '{baseUrl}'" };
            else if (string.IsNullOrWhiteSpace(apiKey))
                row = row with { Error = "API key is empty." };
            rows.Add(row);
        }

        ImportPreview preview = new() { Rows = rows };
        return preview;
    }

    private static ImportRow ParseJsonLine(string line)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            return ParseJsonElement(doc.RootElement);
        }
        catch (JsonException ex)
        {
            return new ImportRow { ProviderName = string.Empty, BaseUrl = string.Empty, ApiKey = string.Empty, Error = $"Invalid JSON: {ex.Message}" };
        }
    }

    /// <summary>
    /// True when a single-line {...} looks like one of our own export docs
    /// (Json entry array element, OmniRoute/9Router row, OpenCode root) rather
    /// than a one-line legacy key record — drives the whole-document path.
    /// </summary>
    private static bool LooksLikeExportArray(string trimmed)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array) return true;
            if (root.ValueKind != JsonValueKind.Object) return false;
            // OpenCode root: {"provider": {...}} — legacy one-liners never nest that.
            if (root.TryGetProperty("provider", out JsonElement prov) && prov.ValueKind == JsonValueKind.Object)
                return true;
            // Json-format entry: has DisplayName + Keys array.
            if (root.TryGetProperty("Keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Array)
                return true;
            return false;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// Parses a whole export document (any of the 5 formats) into import rows:
    /// Json array (entries with Keys[]), OmniRoute/9Router arrays (one row per
    /// key), OpenCode {"provider":{...}} map, or a single entry object.
    /// All keys of one provider share one row set; commit dedups as usual.
    /// </summary>
    private static List<ImportRow> ParseJsonDocument(string trimmed)
    {
        List<ImportRow> rows = new();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in root.EnumerateArray())
                    AddJsonElementRows(el, rows);
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                // OpenCode root?
                if (root.TryGetProperty("provider", out JsonElement prov) && prov.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty p in prov.EnumerateObject())
                    {
                        JsonElement entry = p.Value;
                        string? baseUrl = null, apiKey = null;
                        if (entry.TryGetProperty("options", out JsonElement opts) && opts.ValueKind == JsonValueKind.Object)
                        {
                            baseUrl = GetString(opts, "baseURL", "baseUrl", "url");
                            apiKey = GetString(opts, "apiKey", "api_key", "key");
                        }
                        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey)) continue;
                        string name = p.Name.Replace('-', ' ');
                        rows.Add(new ImportRow { ProviderName = name, BaseUrl = baseUrl!, ApiKey = apiKey! });
                    }
                }
                else
                {
                    AddJsonElementRows(root, rows);
                }
            }
        }
        catch (JsonException) { }
        return rows.Where(r => r.IsValid).ToList();
    }

    /// <summary>
    /// One export array element → rows: Json entry (Keys[] with Secret), or a
    /// flat OmniRoute/9Router row (single apiKey/key). Unknown shapes are ignored.
    /// Our own JSON entries may also carry PrimaryTag / ExtraBaseUrls / Note.
    /// </summary>
    private static void AddJsonElementRows(JsonElement el, List<ImportRow> rows)
    {
        if (el.ValueKind != JsonValueKind.Object) return;
        // Json format entry: {Name, DisplayName, BaseUrl, Keys:[{Secret}]}.
        if (el.TryGetProperty("Keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Array)
        {
            string? name = GetString(el, "DisplayName", "Name", "name", "provider");
            string? baseUrl = GetString(el, "BaseUrl", "baseUrl", "base_url", "url", "baseURL");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(baseUrl)) return;
            string? primaryTag = GetString(el, "PrimaryTag", "primaryTag", "primary_tag", "tag");
            IReadOnlyList<ImportExtraUrl> extras = ParseJsonExtras(el);
            string? note = GetString(el, "Note", "note", "notes");
            foreach (JsonElement k in keys.EnumerateArray())
            {
                if (k.ValueKind != JsonValueKind.Object) continue;
                string? secret = GetString(k, "Secret", "secret", "apiKey", "api_key", "key");
                if (string.IsNullOrWhiteSpace(secret)) continue;
                if (string.Equals(secret, Core.Application.Services.ProviderTxtFormat.MaskedKeyPlaceholder, StringComparison.Ordinal)) continue;
                string? label = GetString(k, "Label", "label", "keyLabel");
                rows.Add(new ImportRow
                {
                    ProviderName = name!, BaseUrl = baseUrl!, ApiKey = secret!, KeyLabel = label,
                    PrimaryTag = string.IsNullOrWhiteSpace(primaryTag) ? null : primaryTag!.Trim(),
                    ExtraUrls = extras,
                    NotePlainText = string.IsNullOrWhiteSpace(note) ? null : note!.Trim()
                });
            }
            return;
        }
        // Flat row (OmniRoute: name/baseUrl/apiKey · 9Router: provider/url/key).
        string? flatName = GetString(el, "name", "provider", "providerName");
        string? flatUrl = GetString(el, "baseUrl", "base_url", "url", "baseURL");
        string? flatKey = GetString(el, "apiKey", "api_key", "key");
        if (!string.IsNullOrWhiteSpace(flatName) && !string.IsNullOrWhiteSpace(flatUrl) && !string.IsNullOrWhiteSpace(flatKey))
            rows.Add(new ImportRow { ProviderName = flatName!, BaseUrl = flatUrl!, ApiKey = flatKey! });
    }

    private static IReadOnlyList<ImportExtraUrl> ParseJsonExtras(JsonElement el)
    {
        List<ImportExtraUrl> extras = new();
        if (!el.TryGetProperty("ExtraBaseUrls", out JsonElement arr)
            && !el.TryGetProperty("extraBaseUrls", out arr)
            && !el.TryGetProperty("extraUrls", out arr))
            return extras;
        if (arr.ValueKind != JsonValueKind.Array) return extras;
        foreach (JsonElement x in arr.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.Object) continue;
            string? url = GetString(x, "Url", "url", "baseUrl", "baseURL");
            if (string.IsNullOrWhiteSpace(url)) continue;
            if (!Uri.TryCreate(url!.Trim(), UriKind.Absolute, out Uri? u) || u == null
                || (u.Scheme != "http" && u.Scheme != "https")) continue;
            string? tag = GetString(x, "Tag", "tag", "label");
            extras.Add(new ImportExtraUrl
            {
                Url = url!.Trim(),
                Tag = string.IsNullOrWhiteSpace(tag) ? null : tag!.Trim()
            });
        }
        return extras.Distinct().ToList();
    }
    private static ImportRow ParseJsonElement(JsonElement root)
    {
        string? name = GetString(root, "name", "provider", "providerName");
        string? baseUrl = GetString(root, "baseUrl", "base_url", "url", "baseURL");
        string? apiKey = GetString(root, "apiKey", "api_key", "key");
        string? label = GetString(root, "label", "keyLabel");

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
            return new ImportRow { ProviderName = name ?? string.Empty, BaseUrl = baseUrl ?? string.Empty, ApiKey = apiKey ?? string.Empty, Error = "JSON line is missing name/baseUrl/apiKey." };

        return new ImportRow { ProviderName = name!, BaseUrl = baseUrl!, ApiKey = apiKey!, KeyLabel = label };
    }

    private static string? GetString(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String)
            {
                string? s = value.GetString();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        return null;
    }

    public async Task<Result<int>> ImportAsync(ImportPreview preview, IProgress<string>? progress, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preview);

        int imported = 0;
        // NOTE: block-format imports carry manual models on each key row
        // (Preview attaches the block's Models list to every row). They are
        // committed in a second pass per provider URL (dedup by ModelId), so
        // repetition across rows of the same block is harmless. Same for the
        // new sections (primary tag / extra URLs / note).
        HashSet<string> modelUrls = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> sectionUrls = new(StringComparer.OrdinalIgnoreCase);
        foreach (ImportRow row in preview.Rows.Where(r => r.IsValid))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                NormalizedUrl url = NormalizedUrl.Parse(row.BaseUrl);
                Provider? provider = await _db.Providers.FindByNormalizedUrlAsync(url, ct).ConfigureAwait(false);
                if (provider == null)
                {
                    provider = Provider.Create(row.ProviderName, row.ProviderName, url, row.AdapterHint);
                    if (!string.IsNullOrWhiteSpace(row.PrimaryTag))
                        provider.SetPrimaryBaseUrlTag(row.PrimaryTag);
                    await _db.Providers.AddAsync(provider, ct).ConfigureAwait(false);
                    progress?.Report($"Added provider {provider.DisplayName}");
                }
                else if (!string.IsNullOrWhiteSpace(row.PrimaryTag)
                    && string.IsNullOrWhiteSpace(provider.PrimaryBaseUrlTag))
                {
                    // Fill an empty primary tag on existing providers; never
                    // overwrite a tag the user already set.
                    provider.SetPrimaryBaseUrlTag(row.PrimaryTag);
                    await _db.Providers.UpdateAsync(provider, ct).ConfigureAwait(false);
                }

                Fingerprint keyFp = _fingerprints.ComputeApiKeyFingerprint(row.ApiKey);
                if (await _db.ApiKeys.ExistsByFingerprintAsync(provider.Id, keyFp, ct).ConfigureAwait(false))
                {
                    progress?.Report($"Skipped duplicate key for {provider.DisplayName}");
                    continue;
                }

                ApiKey key = ApiKey.Create(provider.Id, row.KeyLabel ?? $"Key {DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}", row.ApiKey, keyFp);
                await _db.ApiKeys.AddAsync(key, ct).ConfigureAwait(false);
                try
                {
                    // Persist the plaintext to secure storage — otherwise copy/test/sync
                    // cannot recover it after a reload.
                    AppSettings settings = await _db.LoadOrCreateSettingsAsync(ct).ConfigureAwait(false);
                    using ProtectedString ps = ProtectedString.FromPlaintext(row.ApiKey);
                    (string storageRef, ProviderHub.Core.Domain.Enums.SecureStorageBackend actualBackend) = await _storage.StoreDefaultWithBackendAsync(
                        "ApiKey", key.Id, "secret", ps, settings.DefaultStorageBackend, ct).ConfigureAwait(false);
                    key.AttachStorageReference(storageRef, actualBackend);
                    await _db.ApiKeys.UpdateAsync(key, ct).ConfigureAwait(false);
                }
                catch (Exception storeEx)
                {
                    _log.LogWarning(storeEx, "Key saved but secret storage failed for provider {Provider}.", provider.DisplayName);
                }
                imported++;
                progress?.Report($"Added key to {provider.DisplayName}");
                if (row.ManualModels.Count > 0)
                    modelUrls.Add(url.OriginalValue.Trim());
                if (row.ExtraUrls.Count > 0 || !string.IsNullOrWhiteSpace(row.NotePlainText))
                    sectionUrls.Add(url.OriginalValue.Trim());
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Import failed for row {Row}.", row.ProviderName);
                progress?.Report($"Failed: {row.ProviderName}");
            }
        }
        // Second pass: attach manual models from block imports (dedup by ModelId).
        foreach (string modelUrl in modelUrls)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                NormalizedUrl url = NormalizedUrl.Parse(modelUrl);
                Provider? provider = await _db.Providers.FindByNormalizedUrlAsync(url, ct).ConfigureAwait(false);
                if (provider == null) continue;
                IEnumerable<string> ids = preview.Rows
                    .Where(r => r.IsValid && string.Equals(r.BaseUrl.Trim(), modelUrl.Trim(), StringComparison.OrdinalIgnoreCase))
                    .SelectMany(r => r.ManualModels)
                    .Select(m => m.Trim())
                    .Where(m => m.Length > 0)
                    .Distinct(StringComparer.Ordinal);
                foreach (string modelId in ids)
                {
                    try
                    {
                        if (await _db.Models.ExistsAsync(provider.Id, modelId, ct).ConfigureAwait(false)) continue;
                        ProviderModel model = ProviderModel.CreateManual(provider.Id, modelId, null, "chat", false, false, null);
                        await _db.Models.AddAsync(model, ct).ConfigureAwait(false);
                        imported++;
                        progress?.Report($"Added model {modelId} to {provider.DisplayName}");
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "Import failed for model {Model}.", modelId);
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Import failed for model block {Url}.", modelUrl);
            }
        }
        // Second pass: extra URLs + notes from block/JSON imports (dedup by URL).
        foreach (string sectionUrl in sectionUrls)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                NormalizedUrl url = NormalizedUrl.Parse(sectionUrl);
                Provider? provider = await _db.Providers.FindByNormalizedUrlAsync(url, ct).ConfigureAwait(false);
                if (provider == null) continue;
                IEnumerable<ImportExtraUrl> extras = preview.Rows
                    .Where(r => r.IsValid && string.Equals(r.BaseUrl.Trim(), sectionUrl.Trim(), StringComparison.OrdinalIgnoreCase))
                    .SelectMany(r => r.ExtraUrls)
                    .GroupBy(x => x.Url.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();
                foreach (ImportExtraUrl x in extras)
                {
                    try
                    {
                        if (!NormalizedUrl.TryParse(x.Url.Trim(), out NormalizedUrl nu)) continue;
                        ProviderBaseUrl? dupe = await _db.BaseUrls.FindByUrlAsync(provider.Id, nu, ct).ConfigureAwait(false);
                        if (dupe != null) continue;
                        ProviderBaseUrl entry = ProviderBaseUrl.Create(provider.Id, nu.OriginalValue, x.Tag);
                        await _db.BaseUrls.AddAsync(entry, ct).ConfigureAwait(false);
                        imported++;
                        progress?.Report($"Added Base URL to {provider.DisplayName}");
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "Import failed for Base URL of {Provider}.", provider.DisplayName);
                    }
                }
                string? note = preview.Rows
                    .Where(r => r.IsValid && string.Equals(r.BaseUrl.Trim(), sectionUrl.Trim(), StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(r.NotePlainText))
                    .Select(r => r.NotePlainText!.Trim())
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(note))
                {
                    try
                    {
                        ProviderNote? existing = await _db.Notes.GetByProviderAsync(provider.Id, ct).ConfigureAwait(false);
                        if (existing == null || string.IsNullOrWhiteSpace(existing.RtfContent))
                        {
                            // Store as minimal RTF so the RichEditBox loads it natively.
                            string rtf = PlainTextToRtf(note!);
                            await _db.Notes.UpsertAsync(provider.Id, rtf, ct).ConfigureAwait(false);
                            imported++;
                            progress?.Report($"Added note to {provider.DisplayName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "Import failed for note of {Provider}.", provider.DisplayName);
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Import failed for extra sections of {Url}.", sectionUrl);
            }
        }
        return Result.Ok(imported);
    }

    /// <summary>Wraps plain text lines in minimal RTF (CRLF paragraphs, escaped).</summary>
    public static string PlainTextToRtf(string plain)
    {
        System.Text.StringBuilder sb = new(@"{\rtf1\ansi\deff0");
        sb.Append(@"{\fonttbl{\f0 Segoe UI;}}");
        sb.Append(@"\f0\fs22 ");
        bool first = true;
        foreach (string raw in (plain ?? string.Empty).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            if (!first) sb.Append(@"\par ");
            first = false;
            foreach (char c in raw)
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\');
                sb.Append(c < 128 ? c.ToString() : $"\\u{(int)c}?");
            }
            sb.Append(' ');
        }
        sb.Append('}');
        return sb.ToString();
    }
}
