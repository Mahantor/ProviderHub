using System.Security.Cryptography;
using System.Text;
using ProviderHub.Core.Application.Abstractions.Security;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Security;

public sealed class FingerprintService : IFingerprintService
{
    public Fingerprint ComputeProviderFingerprint(Provider provider)
    {
        Guard.NotNull(provider, nameof(provider));
        return ComputeProviderFingerprint(provider.BaseUrl.NormalizedValue);
    }

    public Fingerprint ComputeProviderFingerprint(string normalizedBaseUrl)
    {
        Guard.NotNullOrWhitespace(normalizedBaseUrl, nameof(normalizedBaseUrl));
        return Fingerprint.FromSha256("providerhub:v1:provider:" + normalizedBaseUrl);
    }

    public Fingerprint ComputeApiKeyFingerprint(string plainSecret)
    {
        Guard.NotNullOrEmpty(plainSecret, nameof(plainSecret));
        return Fingerprint.CreateForSecret(plainSecret);
    }

    public Fingerprint ComputeProxyFingerprint(Proxy proxy)
    {
        Guard.NotNull(proxy, nameof(proxy));
        return Proxy.ComputeFingerprint(proxy.Type, proxy.Host, proxy.Port, proxy.Username, proxy.CloudflareWorkerId);
    }
}
