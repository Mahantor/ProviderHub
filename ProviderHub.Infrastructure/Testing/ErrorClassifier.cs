using System.Net;
using System.Net.Sockets;
using ProviderHub.Core.Application.Abstractions.Testing;
using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Infrastructure.Testing;

/// <summary>
/// Classifies transport exceptions and HTTP status codes into actionable categories.
/// Never inspects or includes secret material in messages.
/// </summary>
public sealed class ErrorClassifier : IErrorClassifier
{
    public ErrorCategory Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            TaskCanceledException => ErrorCategory.Timeout,
            TimeoutException => ErrorCategory.Timeout,
            OperationCanceledException => ErrorCategory.Timeout,
            System.Security.Authentication.AuthenticationException => ErrorCategory.SslError,
            HttpRequestException hre => ClassifyHttpRequestException(hre),
            SocketException se => ClassifySocketException(se),
            _ => ErrorCategory.NetworkError
        };
    }

    public ErrorCategory ClassifyHttpStatus(int statusCode)
    {
        return statusCode switch
        {
            401 => ErrorCategory.Unauthorized,
            403 => ErrorCategory.Forbidden,
            404 => ErrorCategory.NotFound,
            408 => ErrorCategory.Timeout,
            429 => ErrorCategory.RateLimited,
            >= 500 => ErrorCategory.ServerError,
            _ => ErrorCategory.NetworkError
        };
    }

    private static ErrorCategory ClassifyHttpRequestException(HttpRequestException hre)
    {
        if (hre.StatusCode.HasValue)
            return MapStatusCode(hre.StatusCode.Value);
        return hre.InnerException switch
        {
            SocketException se => ClassifySocketException(se),
            System.Security.Authentication.AuthenticationException => ErrorCategory.SslError,
            _ => ErrorCategory.NetworkError
        };
    }

    private static ErrorCategory ClassifySocketException(SocketException se)
    {
        return se.SocketErrorCode switch
        {
            SocketError.HostNotFound or SocketError.HostUnreachable or SocketError.NoData => ErrorCategory.DnsError,
            SocketError.ConnectionRefused or SocketError.ConnectionReset or SocketError.ConnectionAborted
                or SocketError.TimedOut or SocketError.TooManyOpenSockets => ErrorCategory.ProxyError,
            _ => ErrorCategory.NetworkError
        };
    }

    private static ErrorCategory MapStatusCode(HttpStatusCode statusCode)
    {
        int code = (int)statusCode;
        return code switch
        {
            401 => ErrorCategory.Unauthorized,
            403 => ErrorCategory.Forbidden,
            404 => ErrorCategory.NotFound,
            408 => ErrorCategory.Timeout,
            429 => ErrorCategory.RateLimited,
            >= 500 => ErrorCategory.ServerError,
            _ => ErrorCategory.NetworkError
        };
    }
}
