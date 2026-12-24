namespace ProviderHub.Core.Domain.Enums;

public enum ErrorCategory
{
    Unauthorized = 0,
    Forbidden = 1,
    NotFound = 2,
    Timeout = 3,
    RateLimited = 4,
    ServerError = 5,
    DnsError = 6,
    SslError = 7,
    ProxyError = 8,
    NetworkError = 9
}
