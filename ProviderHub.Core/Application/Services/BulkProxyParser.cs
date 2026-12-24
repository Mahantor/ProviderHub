using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Application.Services;

public sealed record BulkProxyEntry
{
    public required string Name { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public ProxyType Type { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }
    public int LineNumber { get; init; }
    public string? Error { get; init; }
    public bool IsValid => string.IsNullOrWhiteSpace(Error);
}

public sealed record BulkProxyParseResult
{
    public IReadOnlyList<BulkProxyEntry> Entries { get; init; } = Array.Empty<BulkProxyEntry>();
    public int ValidCount => Entries.Count(e => e.IsValid);
    public int InvalidCount => Entries.Count(e => !e.IsValid);
    public int Created { get; set; }
    public int Skipped { get; set; }
}

/// <summary>
/// Parses pasted proxy lines (9router-style). Supported formats (one per line):
///   - "http://user:pass@host:port"       (scheme + auth)
///   - "socks5://host:port"
///   - "host:port"                          (defaults to HTTP)
///   - "host:port:user:pass"                (9router 4-field format)
///   - "# comment" / blank lines            (skipped)
/// </summary>
public static class BulkProxyParser
{
    public static BulkProxyParseResult Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        List<BulkProxyEntry> entries = new();
        // Note: WinUI TextBox separates lines with '\r' — split on all newline shapes.
        string[] lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();
            if (raw.Length == 0 || raw.StartsWith('#')) continue;
            entries.Add(ParseLine(raw, i + 1));
        }
        return new BulkProxyParseResult { Entries = entries };
    }

    private static BulkProxyEntry ParseLine(string raw, int lineNumber)
    {
        try
        {
            if (raw.Contains("://"))
            {
                if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri) || uri == null || uri.Host.Length == 0)
                    return Invalid(raw, lineNumber, "Invalid proxy URL.");
                ProxyType type = uri.Scheme.ToLowerInvariant() switch
                {
                    "socks5" or "socks5h" => ProxyType.Socks5,
                    "socks4" => ProxyType.Socks4,
                    "https" => ProxyType.Https,
                    "http" => ProxyType.Http,
                    _ => ProxyType.Http
                };
                string username = uri.UserInfo.Contains(':') ? uri.UserInfo.Split(':')[0] : (uri.UserInfo.Length > 0 ? uri.UserInfo : null);
                string? password = uri.UserInfo.Contains(':') ? string.Join(":", uri.UserInfo.Split(':')[1..]) : null;
                return new BulkProxyEntry
                {
                    Name = $"Imported {uri.Host}:{uri.Port}",
                    Host = uri.Host,
                    Port = uri.Port,
                    Type = type,
                    Username = username,
                    Password = password,
                    LineNumber = lineNumber
                };
            }

            string[] parts = raw.Split(':');
            if (parts.Length == 4)
            {
                string host = parts[0].Trim();
                if (!int.TryParse(parts[1].Trim(), out int port) || !IsValidHost(host))
                    return Invalid(raw, lineNumber, "Invalid host:port:user:pass format.");
                return new BulkProxyEntry
                {
                    Name = $"Imported {host}:{port}",
                    Host = host,
                    Port = port,
                    Type = ProxyType.Http,
                    Username = parts[2].Trim(),
                    Password = parts[3].Trim(),
                    LineNumber = lineNumber
                };
            }

            if (parts.Length == 2)
            {
                string host = parts[0].Trim();
                if (!int.TryParse(parts[1].Trim(), out int port) || !IsValidHost(host))
                    return Invalid(raw, lineNumber, "Invalid host:port format.");
                return new BulkProxyEntry
                {
                    Name = $"Imported {host}:{port}",
                    Host = host,
                    Port = port,
                    Type = ProxyType.Http,
                    LineNumber = lineNumber
                };
            }

            return Invalid(raw, lineNumber, "Unsupported format. Use host:port, host:port:user:pass, or scheme://user:pass@host:port");
        }
        catch (Exception ex)
        {
            return Invalid(raw, lineNumber, ex.Message);
        }
    }

    private static bool IsValidHost(string host) =>
        host.Length > 0 && (host.Contains('.') || host.All(c => char.IsDigit(c) || c == '.') || host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    private static BulkProxyEntry Invalid(string raw, int lineNumber, string error) => new()
    {
        Name = raw,
        Host = string.Empty,
        Port = 0,
        LineNumber = lineNumber,
        Error = error
    };
}
