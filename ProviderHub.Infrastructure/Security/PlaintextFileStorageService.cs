using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

/// <summary>
/// Portable plaintext storage: secrets are written as UTF-8 text files next to
/// the database (no OS binding), so copying the whole data folder to another
/// Windows machine keeps every key readable. Security is reduced — anyone with
/// the data folder can read the secrets. Selected via the "Disabled" backend
/// option in Settings → Security.
/// </summary>
public sealed class PlaintextFileStorageService : ISecureStorageService
{
    private readonly string _secretsDir;

    public SecureStorageBackend Backend => SecureStorageBackend.Disabled;

    public PlaintextFileStorageService(string? customDataRootDir = null)
    {
        // NOTE: this takes the DATA ROOT (e.g. ...\AppData\Roaming\Fluent\ProviderHub), NOT the
        // secrets folder — the secrets sub-path is appended below. Passing the
        // secrets folder here would double it (secrets/secrets).
        string baseDir = customDataRootDir ?? Constants.GetDataRoot();
        _secretsDir = Path.Combine(baseDir, Constants.SecretsFolderName, "plaintext");
        Directory.CreateDirectory(_secretsDir);
    }

    public async Task<string> StoreSecretAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(entityType, nameof(entityType));
        Guard.NotNull(secret, nameof(secret));
        Guard.NotNullOrWhitespace(purpose, nameof(purpose));
        string storageRef = BuildStorageReference(entityType, entityId, purpose);
        string filePath = GetFilePath(storageRef);
        try
        {
            string plain = secret.RevealCopy();
            try
            {
                await File.WriteAllTextAsync(filePath, plain, System.Text.Encoding.UTF8, ct).ConfigureAwait(false);
            }
            finally
            {
                ClearString(plain);
            }
            return storageRef;
        }
        catch (Exception ex) when (ex is not SecureStorageException)
        {
            throw new SecureStorageException(Backend.ToString(), nameof(StoreSecretAsync), ex.Message, ex);
        }
    }

    public async Task<ProtectedString> RetrieveSecretAsync(string storageReference, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        string filePath = GetFilePath(storageReference);
        try
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Plaintext secret file not found for reference: {storageReference}", filePath);
            string plain = await File.ReadAllTextAsync(filePath, System.Text.Encoding.UTF8, ct).ConfigureAwait(false);
            try
            {
                return ProtectedString.FromPlaintext(plain);
            }
            finally
            {
                ClearString(plain);
            }
        }
        catch (SecureStorageException) { throw; }
        catch (Exception ex)
        {
            throw new SecureStorageException(Backend.ToString(), nameof(RetrieveSecretAsync), ex.Message, ex);
        }
    }

    public async Task DeleteSecretAsync(string storageReference, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        string filePath = GetFilePath(storageReference);
        try
        {
            if (!File.Exists(filePath)) return;
            File.Delete(filePath);
            await Task.CompletedTask.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not SecureStorageException)
        {
            throw new SecureStorageException(Backend.ToString(), nameof(DeleteSecretAsync), ex.Message, ex);
        }
    }

    public async Task<bool> ExistsAsync(string storageReference, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        return await Task.FromResult(File.Exists(GetFilePath(storageReference))).ConfigureAwait(false);
    }

    private static string BuildStorageReference(string entityType, Guid entityId, string purpose)
    {
        string safeType = SanitizeForPath(entityType);
        string safePurpose = SanitizeForPath(purpose);
        return $"plain:{safeType}:{entityId.ToString("N")}:{safePurpose}";
    }

    private string GetFilePath(string storageReference)
    {
        string filename = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(storageReference))
            .Replace('/', '_').Replace('+', '-').TrimEnd('=');
        return Path.Combine(_secretsDir, filename + ".txt");
    }

    private static string SanitizeForPath(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "default";
        char[] arr = input.ToCharArray();
        for (int i = 0; i < arr.Length; i++)
        {
            char c = arr[i];
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') arr[i] = '_';
        }
        return new string(arr);
    }

    private static unsafe void ClearString(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        fixed (char* p = s)
        {
            for (int i = 0; i < s.Length; i++) p[i] = '\0';
        }
    }
}
