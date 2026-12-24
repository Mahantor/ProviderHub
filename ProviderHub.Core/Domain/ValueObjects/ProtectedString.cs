using System.Runtime.InteropServices;
using System.Security;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.ValueObjects;

public sealed class ProtectedString : IDisposable
{
    private readonly SecureString _secure;
    private bool _disposed;

    private ProtectedString(SecureString secure)
    {
        _secure = secure;
    }

    public static ProtectedString FromPlaintext(string plaintext)
    {
        Guard.NotNull(plaintext, nameof(plaintext));
        SecureString ss = new();
        foreach (char c in plaintext) ss.AppendChar(c);
        ss.MakeReadOnly();
        return new ProtectedString(ss);
    }

    public static ProtectedString FromSecureString(SecureString secure)
    {
        Guard.NotNull(secure, nameof(secure));
        return new ProtectedString(secure.Copy());
    }

    public async Task<T> WithSecretAsync<T>(Func<string, Task<T>> action)
    {
        Guard.NotNull(action, nameof(action));
        CheckDisposed();
        string plain = RevealPlaintext();
        try { return await action(plain).ConfigureAwait(false); }
        finally { ZeroString(plain); }
    }

    /// <summary>
    /// Returns an owned copy of the plaintext for flows that must hand the secret
    /// out (HTTP headers, clipboard, export). The internal buffer is zeroed immediately;
    /// the caller owns the copy. WARNING: never implement this as
    /// <c>WithSecretAsync(s => s)</c> — the finally-block zeroes the very string
    /// being returned, handing the caller a buffer of NUL characters.
    /// </summary>
    public string RevealCopy()
    {
        CheckDisposed();
        string plain = RevealPlaintext();
        try { return new string(plain.AsSpan()); }
        finally { ZeroString(plain); }
    }

    public T WithSecret<T>(Func<string, T> action)
    {
        Guard.NotNull(action, nameof(action));
        CheckDisposed();
        string plain = RevealPlaintext();
        try { return action(plain); }
        finally { ZeroString(plain); }
    }

    private string RevealPlaintext()
    {
        IntPtr valuePtr = IntPtr.Zero;
        try
        {
            valuePtr = Marshal.SecureStringToGlobalAllocUnicode(_secure);
            return Marshal.PtrToStringUni(valuePtr) ?? string.Empty;
        }
        finally
        {
            if (valuePtr != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(valuePtr);
        }
    }

    private static void ZeroString(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        unsafe
        {
            fixed (char* p = s)
            {
                for (int i = 0; i < s.Length; i++) p[i] = '\0';
            }
        }
    }

    public bool IsEmpty()
    {
        CheckDisposed();
        return _secure.Length == 0;
    }

    private void CheckDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _secure.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    ~ProtectedString() => Dispose();
}
