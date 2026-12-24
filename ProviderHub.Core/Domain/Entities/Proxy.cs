using System.Text;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Core.Domain.Entities;

public class Proxy
{
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public ProxyType Type { get; private set; }
    public string Host { get; private set; }
    public int Port { get; private set; }
    public ProxyAuthenticationMethod AuthMethod { get; private set; }
    public string? Username { get; private set; }
    public ProtectedString? Password { get; private set; }
    public string? StorageReference { get; private set; }
    public SecureStorageBackend PasswordStorageBackend { get; private set; }
    public Guid? CloudflareWorkerId { get; private set; }
    public string? CountryIso { get; private set; }
    public bool IsEnabled { get; private set; }
    public int Priority { get; private set; }
    public DateTimeOffset? LastTestedAt { get; private set; }
    public TestStatus? LastTestStatus { get; private set; }
    public LatencyMilliseconds? LastLatency { get; private set; }
    /// <summary>Sanitized cause of the last failed test — shown under the row. Null when never failed.</summary>
    public string? LastTestError { get; private set; }
    public long? BandwidthLimitBytesPerSec { get; private set; }
    public Fingerprint Fingerprint { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private Proxy() { }

    private Proxy(Guid id, string name, ProxyType type, string host, int port, ProxyAuthenticationMethod authMethod,
        string? username, ProtectedString? password, string? storageReference, SecureStorageBackend passwordStorageBackend,
        Guid? cloudflareWorkerId, string? countryIso, bool isEnabled, int priority,
        DateTimeOffset? lastTestedAt, TestStatus? lastTestStatus, LatencyMilliseconds? lastLatency,
        long? bandwidthLimitBytesPerSec, Fingerprint fingerprint, DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        Id = id;
        Name = name;
        Type = type;
        Host = host;
        Port = port;
        AuthMethod = authMethod;
        Username = username;
        Password = password;
        StorageReference = storageReference;
        PasswordStorageBackend = passwordStorageBackend;
        CloudflareWorkerId = cloudflareWorkerId;
        CountryIso = countryIso;
        IsEnabled = isEnabled;
        Priority = priority;
        LastTestedAt = lastTestedAt;
        LastTestStatus = lastTestStatus;
        LastLatency = lastLatency;
        BandwidthLimitBytesPerSec = bandwidthLimitBytesPerSec;
        Fingerprint = fingerprint;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public static Proxy Create(string name, ProxyType type, string host, int port,
        ProxyAuthenticationMethod authMethod = ProxyAuthenticationMethod.None,
        string? username = null, string? plainPassword = null,
        string? storageReference = null, SecureStorageBackend passwordStorageBackend = SecureStorageBackend.DpapiUser,
        Guid? cloudflareWorkerId = null, string? countryIso = null, bool isEnabled = true, int priority = 0,
        long? bandwidthLimitBytesPerSec = null)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Guard.NotNullOrWhitespace(host, nameof(host));
        Guard.InRange(port, 1, 65536, nameof(port));
        Fingerprint fp = ComputeFingerprint(type, host, port, username, cloudflareWorkerId);
        ProtectedString? pass = string.IsNullOrEmpty(plainPassword) ? null : ProtectedString.FromPlaintext(plainPassword);
        return new Proxy(Guid.NewGuid(), name, type, host.Trim().ToLowerInvariant(), port, authMethod, username,
            pass, storageReference, passwordStorageBackend, cloudflareWorkerId, countryIso,
            isEnabled, priority, null, null, null, bandwidthLimitBytesPerSec, fp,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    /// <summary>Creates a Cloudflare relay proxy linked to a deployed worker (9router-style relay pool entry).</summary>
    public static Proxy CreateCloudflareRelay(string name, Guid cloudflareWorkerId, string? countryIso = null, bool isEnabled = true)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        if (cloudflareWorkerId == Guid.Empty) throw new ArgumentException("Worker id cannot be empty.", nameof(cloudflareWorkerId));
        Fingerprint fp = ComputeFingerprint(ProxyType.Cloudflare, "relay", 443, null, cloudflareWorkerId);
        return new Proxy(Guid.NewGuid(), name.Trim(), ProxyType.Cloudflare, "relay", 443,
            ProxyAuthenticationMethod.None, null, null, null, SecureStorageBackend.DpapiUser,
            cloudflareWorkerId, countryIso, isEnabled, 0, null, null, null, bandwidthLimitBytesPerSec: null, fp,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    public static Fingerprint ComputeFingerprint(ProxyType type, string host, int port, string? username, Guid? cloudflareWorkerId)
    {
        if (type == ProxyType.Cloudflare && cloudflareWorkerId.HasValue)
            return Fingerprint.FromSha256("providerhub:v1:proxy:cf:" + cloudflareWorkerId.Value.ToString("N"));
        StringBuilder sb = new();
        sb.Append("providerhub:v1:proxy:").Append((int)type).Append(':')
            .Append(host.Trim().ToLowerInvariant()).Append(':').Append(port).Append(':').Append(username ?? string.Empty);
        return Fingerprint.FromSha256(sb.ToString());
    }

    public void UpdateBasicInfo(string name, ProxyType type, string host, int port,
        ProxyAuthenticationMethod authMethod, string? username, string? countryIso, bool isEnabled, int priority,
        long? bandwidthLimitBytesPerSec, Guid? cloudflareWorkerId)
    {
        Guard.NotNullOrWhitespace(name, nameof(name));
        Guard.NotNullOrWhitespace(host, nameof(host));
        Guard.InRange(port, 1, 65536, nameof(port));
        Name = name;
        Type = type;
        Host = host.Trim().ToLowerInvariant();
        Port = port;
        AuthMethod = authMethod;
        Username = username;
        CountryIso = countryIso;
        IsEnabled = isEnabled;
        Priority = priority;
        BandwidthLimitBytesPerSec = bandwidthLimitBytesPerSec;
        CloudflareWorkerId = cloudflareWorkerId;
        Fingerprint = ComputeFingerprint(type, host, port, username, cloudflareWorkerId);
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void UpdateTestResult(TestStatus status, LatencyMilliseconds latency, string? sanitizedError = null)
    {
        LastTestStatus = status;
        LastLatency = latency;
        LastTestError = status == TestStatus.Success ? null : sanitizedError;
        LastTestedAt = DateTimeOffset.UtcNow;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ResetTestResult()
    {
        LastTestStatus = null;
        LastLatency = null;
        LastTestError = null;
        LastTestedAt = null;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    public void ClearInMemoryPassword()
    {
        Password?.Dispose();
        Password = null;
    }

    public void AttachLoadedPassword(ProtectedString password)
    {
        Password?.Dispose();
        Password = password;
    }

    /// <summary>Attaches a secure-storage reference after the password was persisted externally.</summary>
    public void AttachStorageReference(string storageReference, SecureStorageBackend storageBackend)
    {
        StorageReference = Guard.NotNullOrWhitespace(storageReference, nameof(storageReference));
        PasswordStorageBackend = storageBackend;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
