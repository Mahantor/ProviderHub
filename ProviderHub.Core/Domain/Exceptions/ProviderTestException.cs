namespace ProviderHub.Core.Domain.Exceptions;

public class ProviderTestException : Exception
{
    public Guid? ProviderId { get; }
    public Guid? ApiKeyId { get; }

    public ProviderTestException(string sanitizedMessage, Guid? providerId = null, Guid? apiKeyId = null, Exception? inner = null)
        : base(sanitizedMessage, inner)
    {
        ProviderId = providerId;
        ApiKeyId = apiKeyId;
    }
}
