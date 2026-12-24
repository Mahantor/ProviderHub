namespace ProviderHub.Core.Domain.Enums;

public enum ExportFormat
{
    OmniRoute = 0,
    NineRouter = 1,
    OpenCode = 2,
    Json = 3,
    /// <summary>
    /// Plain human-readable text, one provider block after another:
    /// name, base URL, then one key per line, blocks separated by dots.
    /// </summary>
    Text = 4
}
