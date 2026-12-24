using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

public sealed class CredentialManagerStorage : ISecureStorageService
{
    private const int CRED_TYPE_GENERIC = 1;
    private const int CRED_PERSIST_LOCAL_MACHINE = 2;
    private const int CRED_PERSIST_ENTERPRISE = 3;
    private const uint ERROR_NOT_FOUND = 0x490;
    private const uint ERROR_NO_SUCH_LOGON_SESSION = 0x520;
    private const int CRED_MAX_USERNAME_LENGTH = 513;
    private const int CRED_MAX_GENERIC_TARGET_NAME_LENGTH = 32767;
    private const int CRED_MAX_STRING_LENGTH = 256;
    private const int CRED_MAX_CREDENTIAL_BLOB_SIZE = 512 * 512;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public int Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWrite([In] ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string targetName, int type, int reservedFlag, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredDelete(string targetName, int type, int reservedFlag);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredEnumerate(string? filter, int flag, out int count, out IntPtr pCredentials);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    private readonly string _targetPrefix;

    public SecureStorageBackend Backend => SecureStorageBackend.CredentialManager;

    public CredentialManagerStorage(string targetPrefix = "ProviderHub/")
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows Credential Manager storage is only supported on Windows.");
        _targetPrefix = targetPrefix ?? "ProviderHub/";
    }

    public async Task<string> StoreSecretAsync(string entityType, Guid entityId, string purpose, ProtectedString secret, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(entityType, nameof(entityType));
        Guard.NotNull(secret, nameof(secret));
        Guard.NotNullOrWhitespace(purpose, nameof(purpose));
        string targetName = BuildTargetName(entityType, entityId, purpose);
        try
        {
            await secret.WithSecretAsync(plain =>
            {
                WriteCredential(targetName, $"{entityType}:{purpose}", entityId.ToString("N"), plain);
                return Task.FromResult(true);
            }).ConfigureAwait(false);
            return targetName;
        }
        catch (SecureStorageException) { throw; }
        catch (Exception ex)
        {
            throw new SecureStorageException(Backend.ToString(), nameof(StoreSecretAsync), ex.Message, ex);
        }
    }

    public async Task<ProtectedString> RetrieveSecretAsync(string storageReference, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        try
        {
            string plain = ReadCredential(storageReference);
            ProtectedString result = ProtectedString.FromPlaintext(plain);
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
            await Task.CompletedTask.ConfigureAwait(false);
            return result;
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
        try
        {
            DeleteCredential(storageReference);
            await Task.CompletedTask.ConfigureAwait(false);
        }
        catch (SecureStorageException) { throw; }
        catch (Exception ex)
        {
            throw new SecureStorageException(Backend.ToString(), nameof(DeleteSecretAsync), ex.Message, ex);
        }
    }

    public async Task<bool> ExistsAsync(string storageReference, CancellationToken ct = default)
    {
        Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        bool exists = ExistsCredential(storageReference);
        return await Task.FromResult(exists).ConfigureAwait(false);
    }

    private string BuildTargetName(string entityType, Guid entityId, string purpose)
    {
        string safeType = SanitizeTargetNameComponent(entityType);
        string safePurpose = SanitizeTargetNameComponent(purpose);
        return $"{_targetPrefix}{safeType}/{entityId.ToString("N")}/{safePurpose}";
    }

    private static string SanitizeTargetNameComponent(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "default";
        StringBuilder sb = new(input.Length);
        foreach (char c in input)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') sb.Append(c);
            else sb.Append('_');
        }
        return sb.ToString();
    }

    private void WriteCredential(string targetName, string comment, string userName, string secret)
    {
        if (targetName.Length > CRED_MAX_GENERIC_TARGET_NAME_LENGTH)
            throw new ArgumentException($"Target name exceeds max length of {CRED_MAX_GENERIC_TARGET_NAME_LENGTH} characters.");
        if (userName.Length > CRED_MAX_USERNAME_LENGTH)
            throw new ArgumentException($"User name exceeds max length of {CRED_MAX_USERNAME_LENGTH} characters.");
        if (comment.Length > CRED_MAX_STRING_LENGTH)
            throw new ArgumentException($"Comment exceeds max length of {CRED_MAX_STRING_LENGTH} characters.");

        byte[] secretBytes = Encoding.Unicode.GetBytes(secret);
        if (secretBytes.Length > CRED_MAX_CREDENTIAL_BLOB_SIZE)
            throw new ArgumentException($"Secret exceeds max blob size of {CRED_MAX_CREDENTIAL_BLOB_SIZE} bytes.");

        IntPtr targetPtr = Marshal.StringToCoTaskMemUni(targetName);
        IntPtr commentPtr = Marshal.StringToCoTaskMemUni(comment);
        IntPtr userPtr = Marshal.StringToCoTaskMemUni(userName);
        IntPtr blobPtr = Marshal.AllocCoTaskMem(secretBytes.Length);
        try
        {
            Marshal.Copy(secretBytes, 0, blobPtr, secretBytes.Length);
            CREDENTIAL cred = new()
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = targetPtr,
                Comment = commentPtr,
                CredentialBlobSize = secretBytes.Length,
                CredentialBlob = blobPtr,
                Persist = CRED_PERSIST_LOCAL_MACHINE,
                UserName = userPtr,
                AttributeCount = 0,
                Flags = 0
            };
            if (!CredWrite(ref cred, 0))
            {
                int err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"CredWrite failed with error code 0x{err:X8}.");
            }
        }
        finally
        {
            Array.Clear(secretBytes, 0, secretBytes.Length);
            if (targetPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(targetPtr);
            if (commentPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(commentPtr);
            if (userPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(userPtr);
            if (blobPtr != IntPtr.Zero)
            {
                for (int i = 0; i < secretBytes.Length; i++) Marshal.WriteByte(blobPtr, i, 0);
                Marshal.FreeCoTaskMem(blobPtr);
            }
        }
    }

    private string ReadCredential(string targetName)
    {
        if (!CredRead(targetName, CRED_TYPE_GENERIC, 0, out IntPtr credPtr))
        {
            int err = Marshal.GetLastWin32Error();
            if ((uint)err == ERROR_NOT_FOUND || (uint)err == ERROR_NO_SUCH_LOGON_SESSION)
                throw new FileNotFoundException($"Credential Manager entry not found for target: {targetName}");
            throw new InvalidOperationException($"CredRead failed with error code 0x{err:X8}.");
        }
        try
        {
            CREDENTIAL cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize <= 0)
                return string.Empty;
            byte[] blobBytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, blobBytes, 0, cred.CredentialBlobSize);
            try
            {
                return Encoding.Unicode.GetString(blobBytes);
            }
            finally
            {
                Array.Clear(blobBytes, 0, blobBytes.Length);
            }
        }
        finally
        {
            if (credPtr != IntPtr.Zero) CredFree(credPtr);
        }
    }

    private void DeleteCredential(string targetName)
    {
        if (!CredDelete(targetName, CRED_TYPE_GENERIC, 0))
        {
            int err = Marshal.GetLastWin32Error();
            if ((uint)err == ERROR_NOT_FOUND || (uint)err == ERROR_NO_SUCH_LOGON_SESSION) return;
            throw new InvalidOperationException($"CredDelete failed with error code 0x{err:X8}.");
        }
    }

    private bool ExistsCredential(string targetName)
    {
        if (CredRead(targetName, CRED_TYPE_GENERIC, 0, out IntPtr credPtr))
        {
            if (credPtr != IntPtr.Zero) CredFree(credPtr);
            return true;
        }
        int err = Marshal.GetLastWin32Error();
        return (uint)err != ERROR_NOT_FOUND && (uint)err != ERROR_NO_SUCH_LOGON_SESSION ? throw new InvalidOperationException($"CredRead failed with error code 0x{err:X8}.") : false;
    }
}
