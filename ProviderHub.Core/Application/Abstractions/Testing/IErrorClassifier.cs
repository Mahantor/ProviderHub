using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.ValueObjects;

namespace ProviderHub.Core.Application.Abstractions.Testing;

/// <summary>Classifies exceptions / HTTP statuses into a small set of actionable categories.</summary>
public interface IErrorClassifier
{
    ErrorCategory Classify(Exception exception);
    ErrorCategory ClassifyHttpStatus(int statusCode);
}

/// <summary>Extracts rate-limit information from HTTP response headers.</summary>
public interface IRateLimitParser
{
    RateLimitInfo Parse(System.Net.Http.Headers.HttpResponseHeaders headers);
}
