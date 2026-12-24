using System.Security.Cryptography;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

public sealed class DpapiSecureStorageService : ISecureStorageService
{
    private readonly DataProtectionScope _scope;
    private readonly string _secretsDir;
    private readonly byte[] _optionalEntropy;

    public SecureStorageBackend Backend =>
        _scope == DataProtectionScope.CurrentUser ? SecureStorageBackend.DpapiUser : SecureStorageBackend.DpapiUser;

    public DpapiSecureStorageService(DataProtectionScope scope = DataProtectionScope.CurrentUser, string? customDataRootDir = null, byte[]? optionalEntropy = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI secure storage is only supported on Windows.");
        _scope = scope;
        // NOTE: this takes the DATA ROOT (e.g. ...\AppData\Roaming\Fluent\ProviderHub), NOT the
        // secrets folder — the secrets sub-path is appended below. Passing the
        // secrets folder here would double it (secrets/secrets).
        string baseDir = customDataRootDir ?? Constants.GetDataRoot();
        _secretsDir = Path.Combine(baseDir, Constants.SecretsFolderName,
            scope == DataProtectionScope.CurrentUser ? "dpapi-user" : "dpapi-machine");
        Directory.CreateDirectory(_secretsDir);
        _optionalEntropy = optionalEntropy ?? new byte[] { 0x50, 0x72, 0x6F, 0x76, 0x69, 0x64, 0x65, 0x72, 0x48, 0x75, 0x62, 0x53, 0x61, 0x6C, 0x74 };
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
            await secret.WithSecretAsync(async plain =>
            {
                byte[] plainBytes = System.Text.Encoding.UTF8.GetBytes(plain);
                byte[] encrypted = ProtectedData.Protect(plainBytes, _optionalEntropy, _scope);
                await File.WriteAllBytesAsync(filePath, encrypted, ct).ConfigureAwait(false);
                Array.Clear(plainBytes, 0, plainBytes.Length);
                return true;
            }).ConfigureAwait(false);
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
                throw new FileNotFoundException($"DPAPI secret file not found for reference: {storageReference}", filePath);
            byte[] encrypted = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
            byte[] plainBytes = ProtectedData.Unprotect(encrypted, _optionalEntropy, _scope);
            try
            {
                string plain = System.Text.Encoding.UTF8.GetString(plainBytes);
                try
                {
                    return ProtectedString.FromPlaintext(plain);
                }
                finally
                {
                    if (plain.Length > 0)
                    {
                        unsafe
                        {
                            fixed (char* p = plain)
                            {
                                for (int i = 0; i < plain.Length; i++) p[i] = '\0';
                            }
                        }
                    }
                }
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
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
        string filePath = GetFilePath(storageReference);
        bool exists = File.Exists(filePath);
        return await Task.FromResult(exists).ConfigureAwait(false);
    }

    private string BuildStorageReference(string entityType, Guid entityId, string purpose)
    {
        string safeType = SanitizeForPath(entityType);
        string safePurpose = SanitizeForPath(purpose);
        return $"dpapi:{safeType}:{entityId.ToString("N")}:{safePurpose}";
    }

    private string GetFilePath(string storageReference)
    {
        string filename = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(storageReference))
            .Replace('/', '_').Replace('+', '-').TrimEnd('=');
        return Path.Combine(_secretsDir, filename + ".bin");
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
}
