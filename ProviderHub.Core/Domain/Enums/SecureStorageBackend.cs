namespace ProviderHub.Core.Domain.Enums;

public enum SecureStorageBackend
{
    /// <summary>
    /// No OS encryption: secrets are stored as plain text files next to the
    /// database. Portable across machines, but anyone with the data folder
    /// can read them. Numeric value 0 = also the default for new installs.
    /// </summary>
    Disabled = 0,
    DpapiUser = 1,
    CredentialManager = 2
}
