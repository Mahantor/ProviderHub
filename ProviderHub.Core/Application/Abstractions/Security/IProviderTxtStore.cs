namespace ProviderHub.Core.Application.Abstractions.Security;

/// <summary>
/// Portable per-provider text store used when the default backend is Disabled:
/// one &lt;name&gt;.txt per provider under %APPDATA%\Fluent\ProviderHub\providers\,
/// written via <see cref="Services.ProviderTxtFormat"/>. On load the files are
/// read back and reconciled into the database (provider + keys).
/// </summary>
public interface IProviderTxtStore
{
    /// <summary>Writes (or rewrites) the txt file for a provider and its keys.</summary>
    Task<string> WriteProviderFileAsync(Guid providerId, CancellationToken ct = default);

    /// <summary>Deletes the txt file(s) of a deleted provider.</summary>
    Task DeleteProviderFilesAsync(Guid providerId, string providerName, string baseUrl, CancellationToken ct = default);

    /// <summary>Rewrites txt files for every provider (startup repair).</summary>
    Task<int> WriteAllAsync(CancellationToken ct = default);

    /// <summary>Loads every txt file into the database (providers + keys).</summary>
    Task<int> LoadAllAsync(CancellationToken ct = default);
}
