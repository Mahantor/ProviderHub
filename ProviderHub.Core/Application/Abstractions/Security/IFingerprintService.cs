using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Security;

public interface IFingerprintService
{
    Fingerprint ComputeProviderFingerprint(Provider provider);
    Fingerprint ComputeProviderFingerprint(string normalizedBaseUrl);
    Fingerprint ComputeApiKeyFingerprint(string plainSecret);
    Fingerprint ComputeProxyFingerprint(Proxy proxy);
}
