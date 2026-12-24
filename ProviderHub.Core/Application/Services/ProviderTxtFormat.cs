using System.Text;

namespace ProviderHub.Core.Application.Services;
/// <summary>
/// Single source of truth for the portable per-provider text format used by:
/// - the Disabled-backend internal store (one &lt;name&gt;.txt per provider),
/// - Export (Text format),
/// - Import (block parsing).
///
/// Internal file layout (exactly):
///   line 1: provider name (DisplayName)
///   line 2: (blank)
///   line 3: base URL
///   line 4: (blank)
///   line 5+: one API key per line, no blanks between them
///   (blank line — ONLY when manual models exist)
///   manual models: one model id per line, no blanks between them
///   (only user-added manual models, IsSynced=false — synced models are
///   re-discoverable via /models and are never stored here)
///   (blank line — ONLY when extra sections exist)
///   optional sections (each preceded by its marker line, order fixed):
///     # tag: &lt;primary-tag&gt;                    — tag of the primary Base URL
///     # extra-urls:                                  — one "tag|url" or "url" per line
///     # note:                                        — note lines (plain text), to end of block
///   (only user-added manual models, IsSynced=false — synced models are
///   re-discoverable via /models and are never stored here)
///
/// Export layout = internal layout wrapped per provider as:
///   (leading blank line) + internal block + separator line.
/// The separator is 45 dashes: "---------------------------------------------".
/// Backward compatibility: files WITHOUT the new markers parse exactly like
/// before (tag empty, no extras, no note).
/// </summary>
public static class ProviderTxtFormat
{
    public const string SeparatorLine = "---------------------------------------------";

    public const string MaskedKeyPlaceholder = "***";

    public const string TagMarker = "# tag:";
    public const string ExtraUrlsMarker = "# extra-urls:";
    public const string NoteMarker = "# note:";

    /// <summary>Builds the exact internal file body for one provider.</summary>
    public static string BuildFileBody(string providerName, string baseUrl, IEnumerable<string> keys)
        => BuildFileBody(providerName, baseUrl, keys, Enumerable.Empty<string>());

    /// <summary>
    /// Builds the exact internal file body for one provider, including the
    /// optional manual-models section (one model id per line after a single
    /// blank line following the keys). When no manual models exist the output
    /// is byte-identical to the keys-only layout (backward compatible).
    /// </summary>
    public static string BuildFileBody(string providerName, string baseUrl, IEnumerable<string> keys, IEnumerable<string> manualModels)
        => BuildFileBodyFull(providerName, baseUrl, keys, manualModels, null, null, null);

    /// <summary>
    /// Full body builder: keys + manual models + optional primary tag, extra
    /// tagged URLs and a plain-text note. Sections are omitted when empty, so
    /// output stays byte-identical to older layouts when nothing new exists.
    /// </summary>
    public static string BuildFileBodyFull(string providerName, string baseUrl, IEnumerable<string> keys,
        IEnumerable<string>? manualModels = null, string? primaryTag = null,
        IEnumerable<(string Url, string? Tag)>? extraUrls = null, string? notePlainText = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        ArgumentNullException.ThrowIfNull(keys);
        System.Text.StringBuilder sb = new();
        sb.AppendLine(providerName.Trim());
        sb.AppendLine();
        sb.AppendLine(baseUrl.Trim());
        sb.AppendLine();
        foreach (string key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            sb.AppendLine(key.Trim());
        }
        List<string> models = (manualModels ?? Enumerable.Empty<string>())
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();
        if (models.Count > 0)
        {
            sb.AppendLine();
            foreach (string model in models)
                sb.AppendLine(model);
        }
        string tag = (primaryTag ?? string.Empty).Trim();
        List<(string Url, string? Tag)> extras = (extraUrls ?? Enumerable.Empty<(string, string?)>())
            .Where(x => !string.IsNullOrWhiteSpace(x.Url))
            .Select(x => (x.Url.Trim(), string.IsNullOrWhiteSpace(x.Tag) ? null : x.Tag.Trim()))
            .Distinct()
            .ToList();
        List<string> noteLines = (notePlainText ?? string.Empty)
            .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
            .Select(l => l.TrimEnd())
            .ToList();
        while (noteLines.Count > 0 && noteLines[0].Length == 0) noteLines.RemoveAt(0);
        while (noteLines.Count > 0 && noteLines[^1].Length == 0) noteLines.RemoveAt(noteLines.Count - 1);
        bool hasExtras = tag.Length > 0 || extras.Count > 0 || noteLines.Count > 0;
        if (hasExtras)
        {
            sb.AppendLine();
            if (tag.Length > 0)
                sb.AppendLine(TagMarker + " " + tag);
            if (extras.Count > 0)
            {
                sb.AppendLine(ExtraUrlsMarker);
                foreach ((string u, string? t) in extras)
                    sb.AppendLine(t != null ? t + "|" + u : u);
            }
            if (noteLines.Count > 0)
            {
                sb.AppendLine(NoteMarker);
                foreach (string nl in noteLines)
                    sb.AppendLine(nl);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Derives the txt file name for a provider: strips a leading http(s)://
    /// scheme when present, otherwise sanitizes Windows-illegal filename chars
    /// (\ / : * ? " &lt; &gt; |) out of a custom name. The remainder is ALWAYS
    /// sanitized (a URL-style name can still contain '/' after the scheme).
    /// </summary>
    public static string BuildFileName(string providerName, string baseUrl)
    {
        string candidate = !string.IsNullOrWhiteSpace(providerName) ? providerName.Trim() : string.Empty;
        if (candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            candidate = candidate["http://".Length..];
        else if (candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            candidate = candidate["https://".Length..];
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder sb = new(candidate.Length);
        foreach (char c in candidate)
        {
            if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
        }
        candidate = sb.ToString().Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(candidate) ? "provider.txt" : candidate + ".txt";
    }

    /// <summary>
    /// Splits pasted/exported text into provider blocks on separator lines.
    /// Also works for single-provider files (no separator → one block).
    /// </summary>
    public static IReadOnlyList<ProviderTxtBlock> SplitBlocks(string text)
    {
        List<ProviderTxtBlock> blocks = new();
        List<string> current = new();
        foreach (string rawLine in (text ?? string.Empty).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            string line = rawLine.Trim();
            if (line.Length > 0 && IsSeparatorLine(line))
            {
                if (current.Count > 0) { blocks.Add(ParseBlock(current)); current.Clear(); }
                continue;
            }
            current.Add(rawLine);
        }
        if (current.Count > 0) blocks.Add(ParseBlock(current));
        // Drop fully-empty trailing blocks (e.g. from a trailing newline after
        // the last separator) so callers never see a nameless/urlless block.
        blocks.RemoveAll(b => !b.HasNameOrUrl);
        return blocks;
    }

    public static bool IsSeparatorLine(string trimmedLine)
    {
        if (string.IsNullOrWhiteSpace(trimmedLine)) return false;
        string t = trimmedLine.Trim();
        return t.Length >= 10 && t.All(c => c == '-');
    }

    private static ProviderTxtBlock ParseBlock(List<string> rawLines)
    {
        // Layout: name / blank(s) / url / blank(s) / keys... [/ blank(s) / manual-models...]
        //   [/ blank(s) / # tag: t / # extra-urls: (tag|url...) / # note: (lines...)]
        // First two non-empty lines are name + url (surrounding blanks are
        // structural and ignored). Within the TAIL, the LAST blank line is the
        // keys/models boundary (trailing blanks trimmed first): lines before it
        // are keys, lines after it are manual model ids — UNLESS a section
        // marker (# tag: / # extra-urls: / # note:) appears, which starts the
        // new-sections area. No blank in the tail → every tail line is a key
        // (legacy files parse exactly like before — fully backward compatible).
        // NOTE: the blank right after the URL is STRUCTURAL (header/keys
        // separator), never a boundary — a null is recorded only after at
        // least one tail content line, so keys-only bodies parse as keys.
        string name = string.Empty, url = string.Empty;
        int found = 0;
        List<string?> segs = new(); // tail content lines + null per blank line
        foreach (string raw in rawLines)
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                if (found == 2 && segs.Count > 0 && segs[^1] is not null) segs.Add(null);
                continue;
            }
            if (IsSeparatorLine(line)) continue;
            if (found == 0) { name = line; found = 1; }
            else if (found == 1) { url = line; found = 2; }
            else segs.Add(line);
        }
        while (segs.Count > 0 && segs[^1] is null) segs.RemoveAt(segs.Count - 1);
        // Cut the tail at the FIRST section marker: everything from there on
        // belongs to the new sections, never to keys/models.
        int markerAt = segs.FindIndex(s => s is string t && IsSectionMarker(t));
        List<string?> keyModelSegs = markerAt < 0 ? segs : segs.GetRange(0, markerAt);
        while (keyModelSegs.Count > 0 && keyModelSegs[^1] is null) keyModelSegs.RemoveAt(keyModelSegs.Count - 1);
        List<string?> sectionSegs = markerAt < 0 ? new() : segs.GetRange(markerAt, segs.Count - markerAt);
        int split = keyModelSegs.FindLastIndex(s => s is null);
        List<string> keys = new(), models = new();
        for (int i = 0; i < keyModelSegs.Count; i++)
        {
            if (keyModelSegs[i] is not string s) continue;
            if (split < 0 || i < split) keys.Add(s);
            else models.Add(s);
        }
        (string primaryTag, List<ProviderTxtExtraUrl> extras, string note) = ParseSections(sectionSegs);
        return new ProviderTxtBlock
        {
            Name = name, BaseUrl = url, Keys = keys, Models = models,
            PrimaryTag = primaryTag, ExtraUrls = extras, NotePlainText = note
        };
    }

    private static bool IsSectionMarker(string line)
    {
        string t = line.Trim();
        return t.StartsWith(TagMarker, StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(ExtraUrlsMarker, StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(NoteMarker, StringComparison.OrdinalIgnoreCase);
    }

    private static (string PrimaryTag, List<ProviderTxtExtraUrl> Extras, string Note) ParseSections(List<string?> lines)
    {
        string tag = string.Empty;
        List<ProviderTxtExtraUrl> extras = new();
        List<string> note = new();
        string mode = string.Empty;
        foreach (string? seg in lines)
        {
            // Blank line inside the sections area: meaningful only in notes.
            if (seg is null)
            {
                if (mode == "note") note.Add(string.Empty);
                continue;
            }
            string line = seg.Trim();
            // Once inside the note, EVERYTHING is literal (even marker-like lines).
            if (mode == "note")
            {
                note.Add(seg.TrimEnd());
                continue;
            }
            if (line.StartsWith(TagMarker, StringComparison.OrdinalIgnoreCase))
            {
                tag = line[TagMarker.Length..].Trim();
                mode = string.Empty; // single-line section
                continue;
            }
            if (line.StartsWith(ExtraUrlsMarker, StringComparison.OrdinalIgnoreCase))
            {
                mode = "extras";
                string rest = line[ExtraUrlsMarker.Length..].Trim();
                if (rest.Length > 0) AddExtraUrl(extras, rest);
                continue;
            }
            if (line.StartsWith(NoteMarker, StringComparison.OrdinalIgnoreCase))
            {
                mode = "note";
                string rest = line[NoteMarker.Length..].Trim();
                if (rest.Length > 0) note.Add(rest);
                continue;
            }
            if (mode == "extras") AddExtraUrl(extras, line);
        }
        while (note.Count > 0 && note[0].Length == 0) note.RemoveAt(0);
        while (note.Count > 0 && note[^1].Length == 0) note.RemoveAt(note.Count - 1);
        return (tag, extras, string.Join("\n", note));
    }

    private static void AddExtraUrl(List<ProviderTxtExtraUrl> extras, string line)
    {
        string t = line.Trim();
        if (t.Length == 0 || IsSeparatorLine(t) || IsSectionMarker(t)) return;
        int pipe = t.IndexOf('|');
        if (pipe < 0)
        {
            if (IsHttpUrl(t)) extras.Add(new ProviderTxtExtraUrl { Url = t });
            return;
        }
        string first = t[..pipe].Trim();
        string second = t[(pipe + 1)..].Trim();
        // Shape is tag|url — but tolerate url|tag order too.
        if (IsHttpUrl(second))
            extras.Add(new ProviderTxtExtraUrl { Url = second, Tag = first.Length > 0 ? first : null });
        else if (IsHttpUrl(first))
            extras.Add(new ProviderTxtExtraUrl { Url = first, Tag = second.Length > 0 ? second : null });
    }

    private static bool IsHttpUrl(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out Uri? u) && u != null
        && (u.Scheme == "http" || u.Scheme == "https");
}

/// <summary>One extra (tagged) URL inside a portable text block.</summary>
public sealed record ProviderTxtExtraUrl
{
    public string Url { get; init; } = string.Empty;
    public string? Tag { get; init; }
}

/// <summary>One parsed provider block: name + base URL + key lines + manual model ids.</summary>
public sealed record ProviderTxtBlock
{
    public string Name { get; init; } = string.Empty;
    public string BaseUrl { get; init; } = string.Empty;
    public IReadOnlyList<string> Keys { get; init; } = Array.Empty<string>();
    /// <summary>User-added manual model ids (IsSynced=false) — never synced models.</summary>
    public IReadOnlyList<string> Models { get; init; } = Array.Empty<string>();
    /// <summary>Tag of the primary Base URL (empty when none).</summary>
    public string PrimaryTag { get; init; } = string.Empty;
    /// <summary>Extra tagged Base URLs.</summary>
    public IReadOnlyList<ProviderTxtExtraUrl> ExtraUrls { get; init; } = Array.Empty<ProviderTxtExtraUrl>();
    /// <summary>Plain-text note lines joined by \n (empty when none).</summary>
    public string NotePlainText { get; init; } = string.Empty;
    public bool HasNameOrUrl => Name.Length > 0 || BaseUrl.Length > 0;
}
