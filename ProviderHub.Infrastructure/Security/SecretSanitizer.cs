using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

public sealed class SecretSanitizer : ISecretSanitizer
{
    private readonly ConcurrentBag<string> _knownPrefixPatterns = new();
    private readonly char[] _maskChars = new char[] { '*', '-', '_' };

    public SecretSanitizer()
    {
        _knownPrefixPatterns.Add("sk-");
        _knownPrefixPatterns.Add("pk-");
        _knownPrefixPatterns.Add("Bearer ");
        _knownPrefixPatterns.Add("token ");
        _knownPrefixPatterns.Add("Basic ");
        _knownPrefixPatterns.Add("x-api-key:");
        _knownPrefixPatterns.Add("Authorization:");
        _knownPrefixPatterns.Add("api_key=");
        _knownPrefixPatterns.Add("api-key=");
        _knownPrefixPatterns.Add("key=");
    }

    public string Sanitize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string result = input;
        foreach (string pattern in _knownPrefixPatterns)
        {
            result = ReplaceWithMask(result, pattern);
        }
        result = Regex.Replace(result, @"(?i)bearer\s+[A-Za-z0-9\-._~+/]+=*", m => MaskMatch(m, "Bearer "));
        result = Regex.Replace(result, @"(?i)(?:api[_-]?key|secret|token|password|passwd|pwd)\s*[:=]\s*[^\s;&""'\r\n]+", m => MaskKeyValue(m));
        result = Regex.Replace(result, @"sk-[A-Za-z0-9\-_]{20,}", m => new string('*', Math.Min(8, m.Length)) + "..." + MaskSuffix(m));
        result = Regex.Replace(result, @"eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.?[A-Za-z0-9_-]*", m => "***REDACTED_JWT***");
        return result;
    }

    public string SanitizeHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        Guard.NotNull(headers, nameof(headers));
        StringBuilder sb = new();
        HashSet<string> sensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Authorization", "X-API-Key", "X-Auth-Token", "X-Auth-Secret",
            "Proxy-Authorization", "Cookie", "Set-Cookie", "Api-Key",
            "CF-Access-Client-Id", "CF-Access-Client-Secret", "X-Secret"
        };
        foreach (var (name, values) in headers)
        {
            sb.Append(name).Append(": ");
            bool isSensitive = sensitiveHeaders.Contains(name);
            if (isSensitive)
            {
                foreach (var v in values)
                {
                    sb.Append(MaskString(v)).Append(';');
                }
            }
            else
            {
                foreach (var v in values)
                {
                    sb.Append(Sanitize(v)).Append(';');
                }
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public Exception SanitizeException(Exception ex)
    {
        Guard.NotNull(ex, nameof(ex));
        string sanitizedMessage = Sanitize(ex.Message);
        Exception sanitizedInner = ex.InnerException != null ? SanitizeException(ex.InnerException) : null!;
        Exception result;
        if (ReferenceEquals(ex.InnerException, sanitizedInner) && sanitizedMessage == ex.Message)
        {
            return ex;
        }
        ConstructorInfo? ctor = ex.GetType().GetConstructor(new[] { typeof(string), typeof(Exception) });
        if (ctor != null)
        {
            try
            {
                result = (Exception)ctor.Invoke(new object?[] { sanitizedMessage, sanitizedInner });
                CopyExceptionData(ex, result);
                return result;
            }
            catch
            {
            }
        }
        ctor = ex.GetType().GetConstructor(new[] { typeof(string) });
        if (ctor != null)
        {
            try
            {
                result = (Exception)ctor.Invoke(new object[] { sanitizedMessage });
                CopyExceptionData(ex, result);
                return result;
            }
            catch
            {
            }
        }
        result = new ApplicationException(sanitizedMessage, sanitizedInner);
        CopyExceptionData(ex, result);
        return result;
    }

    public void RegisterSecretFingerprints(IEnumerable<string> knownPrefixPatterns)
    {
        Guard.NotNull(knownPrefixPatterns, nameof(knownPrefixPatterns));
        foreach (string pattern in knownPrefixPatterns)
        {
            if (!string.IsNullOrWhiteSpace(pattern))
                _knownPrefixPatterns.Add(pattern);
        }
    }

    private static void CopyExceptionData(Exception source, Exception dest)
    {
        foreach (var key in source.Data.Keys)
        {
            try
            {
                object? value = source.Data[key];
                if (value is string s) value = new SecretSanitizer().Sanitize(s);
                dest.Data[key] = value;
            }
            catch { }
        }
    }

    private static string ReplaceWithMask(string input, string prefix)
    {
        int idx = 0;
        StringBuilder sb = new(input.Length);
        while ((idx = input.IndexOf(prefix, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            sb.Append(input, 0, idx);
            sb.Append(prefix);
            int start = idx + prefix.Length;
            int end = start;
            while (end < input.Length && !char.IsWhiteSpace(input[end]) && input[end] != '"' && input[end] != '\'' && input[end] != ';' && input[end] != '&' && input[end] != ',' && input[end] != '\r' && input[end] != '\n')
            {
                end++;
            }
            int len = end - start;
            sb.Append(MaskString(input.Substring(start, len)));
            idx = end;
        }
        if (sb.Length == 0) return input;
        if (idx < input.Length) sb.Append(input, idx, input.Length - idx);
        return sb.ToString();
    }

    private static string MaskKeyValue(Match match)
    {
        string val = match.Value;
        int sepIdx = val.IndexOfAny(new[] { ':', '=' });
        if (sepIdx < 0) return new string('*', Math.Min(12, val.Length));
        string keyPart = val.Substring(0, sepIdx + 1);
        string valuePart = val.Substring(sepIdx + 1);
        int ws = 0;
        while (ws < valuePart.Length && char.IsWhiteSpace(valuePart[ws])) ws++;
        string wsStr = valuePart.Substring(0, ws);
        string realVal = valuePart.Substring(ws);
        return keyPart + wsStr + MaskString(realVal);
    }

    private static string MaskMatch(Match match, string prefix)
    {
        if (match.Value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return prefix + new string('*', 8) + "...";
        }
        return new string('*', Math.Min(8, match.Length)) + "...";
    }

    private static string MaskSuffix(Capture m)
    {
        if (m.Length <= 4) return new string('*', m.Length);
        return m.Value.Substring(m.Length - 4, 4);
    }

    private static string MaskString(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Length <= 4) return new string('*', value.Length);
        if (value.Length <= 8) return value[0] + new string('*', value.Length - 2) + value[^1];
        return value.Substring(0, 3) + new string('*', value.Length - 6) + value.Substring(value.Length - 3, 3);
    }
}
