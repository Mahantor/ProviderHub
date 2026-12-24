namespace ProviderHub.Core.Shared;

/// <summary>
/// Guards secrets that end up in HTTP header values (Authorization: Bearer …).
/// .NET throws "New-line or NUL characters are not allowed in header values"
/// when a stored key contains CR/LF/NUL — typically a pre-fix bulk-paste blob
/// where several keys collapsed into one row. Returns null when unusable.
/// </summary>
public static class HeaderSecrets
{
    public static string? NormalizeApiKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string v = value.Trim();
        if (v.Length == 0) return null;
        foreach (char c in v)
        {
            if (c < 0x20 || c == 0x7F) return null;
        }
        return v;
    }
}
