namespace ProviderHub.Core.Domain.Exceptions;

public class ProxyConnectionException : Exception
{
    public Guid? ProxyId { get; }
    public string ProxyDetail { get; }

    public ProxyConnectionException(Guid? proxyId, string detail, Exception? inner = null)
        : base($"Proxy connection failed: {detail}", inner)
    {
        ProxyId = proxyId;
        ProxyDetail = detail;
    }
}
