namespace ProviderHub.Core.Application.Services;

/// <summary>A single parsed bulk key entry.</summary>
public sealed record BulkKeyEntry
{
    public required string Label { get; init; }
    public required string ApiKey { get; init; }
    public int LineNumber { get; init; }
}

public sealed record BulkKeyParseResult
{
    public IReadOnlyList<BulkKeyEntry> Entries { get; init; } = Array.Empty<BulkKeyEntry>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Parses pasted input for bulk API key creation.
/// Tolerates EVERY common separator so a multi-key paste can never collapse
/// into a single key:
///   - newlines (\n or \r\n)        → one key per line
///   - commas / semicolons          → within a line
///   - tabs / multiple spaces        → within a line
/// Supported line shapes:
///   - "label|apiKey"  (only the FIRST '|' separates; keys may contain '|')
///   - "apiKey"        (auto-named by the caller-provided starting index)
///   - "# comment" / blank → skipped
/// </summary>
public static class BulkKeyParser
{
    public const int MaxLines = 500;

    public static BulkKeyParseResult Parse(string text, int autoNumberStart = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        List<BulkKeyEntry> entries = new();
        List<string> warnings = new();
        int autoIndex = Math.Max(1, autoNumberStart);

        string[] lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        int bound = Math.Min(lines.Length, MaxLines);
        if (lines.Length > MaxLines)
            warnings.Add($"Input has {lines.Length} lines; only the first {MaxLines} will be processed.");

        for (int i = 0; i < bound; i++)
        {
            // Note: WinUI TextBox separates lines with '\r' (not '\n'), so we split
            // on all newline shapes above. Trim() also strips any stray '\r'.
            string raw = lines[i].Trim();
            if (raw.Length == 0) continue;
            if (raw.StartsWith('#')) continue;

            foreach (string segment in TokenizeLine(raw))
            {
                if (segment.Length == 0) continue;

                int pipeIdx = segment.IndexOf('|');
                string label;
                string apiKey;
                if (pipeIdx < 0)
                {
                    label = $"Key {autoIndex++}";
                    apiKey = segment;
                }
                else
                {
                    string labelPart = segment[..pipeIdx].Trim();
                    apiKey = segment[(pipeIdx + 1)..].Trim();
                    label = labelPart.Length > 0 ? labelPart : $"Key {autoIndex++}";
                }

                if (apiKey.Length == 0)
                {
                    warnings.Add($"Line {i + 1}: empty API key, skipped");
                    continue;
                }

                // Reject keys with embedded control characters (CR/LF/NUL) — these are
                // always paste corruption (several keys collapsed into one) and .NET refuses
                // to send them in HTTP headers ("New-line ... not allowed in header values").
                string cleaned = apiKey.Trim();
                bool hasControl = false;
                foreach (char c in cleaned)
                {
                    if (c < 0x20 || c == 0x7F) { hasControl = true; break; }
                }
                if (hasControl)
                {
                    warnings.Add($"Line {i + 1}: key contains line-break/control characters — paste was corrupted, entry skipped");
                    continue;
                }

                entries.Add(new BulkKeyEntry { Label = label, ApiKey = cleaned, LineNumber = i + 1 });
            }
        }

        return new BulkKeyParseResult { Entries = entries, Warnings = warnings };
    }

    /// <summary>Splits one line into key tokens on commas, semicolons, tabs and multi-space runs.</summary>
    private static IEnumerable<string> TokenizeLine(string line)
    {
        // Fast path: separators present only at line ends (the common paste shape) —
        // the whole line is a single key.
        bool hasComma = line.Contains(',');
        bool hasSemicolon = line.Contains(';');
        bool hasTab = line.Contains('\t');
        bool hasMultiSpace = System.Text.RegularExpressions.Regex.IsMatch(line, @"\S {2,}\S");

        if (!hasComma && !hasSemicolon && !hasTab && !hasMultiSpace)
        {
            yield return line.Trim();
            yield break;
        }

        string[] parts = line.Split(new[] { ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            // Multi-space separated keys inside a chunk (e.g. "sk-a   sk-b").
            string[] words = part.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string word in words)
                yield return word;
        }
    }
}
