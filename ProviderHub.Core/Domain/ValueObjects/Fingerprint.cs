using System.Security.Cryptography;
using System.Text;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.ValueObjects;

public readonly record struct Fingerprint
{
    public string Value { get; }

    private Fingerprint(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Fingerprint value cannot be null or whitespace.", nameof(value));
        if (value.Length != 64)
            throw new ArgumentException("Fingerprint must be exactly 64 hex characters (SHA256).", nameof(value));
        Value = value;
    }

    public static Fingerprint FromSha256(string input)
    {
        if (string.IsNullOrEmpty(input))
            throw new ArgumentException("Input cannot be null or empty.", nameof(input));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        StringBuilder sb = new(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return new Fingerprint(sb.ToString());
    }

    public static Fingerprint FromHex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            throw new ArgumentException("Hex value cannot be null or whitespace.", nameof(hex));
        return new Fingerprint(hex.ToLowerInvariant());
    }

    public static Fingerprint CreateForSecret(string secret)
    {
        Guard.NotNullOrEmpty(secret, nameof(secret));
        return FromSha256("providerhub:v1:keysalt:" + secret);
    }

    public static Fingerprint CreateForProxy(byte[] proxyKeyComponents)
    {
        Guard.NotNull(proxyKeyComponents, nameof(proxyKeyComponents));
        byte[] hash = SHA256.HashData(proxyKeyComponents);
        StringBuilder sb = new(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return new Fingerprint(sb.ToString());
    }

    public static implicit operator string(Fingerprint fp) => fp.Value;
    public override string ToString() => Value;
}
