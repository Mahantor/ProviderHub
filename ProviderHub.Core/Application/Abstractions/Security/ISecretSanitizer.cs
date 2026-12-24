namespace ProviderHub.Core.Application.Abstractions.Security;

public interface ISecretSanitizer
{
    string Sanitize(string? input);
    string SanitizeHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers);
    Exception SanitizeException(Exception ex);
    void RegisterSecretFingerprints(IEnumerable<string> knownPrefixPatterns);
}
