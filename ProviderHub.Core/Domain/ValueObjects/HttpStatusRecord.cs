using System.Net;

namespace ProviderHub.Core.Domain.ValueObjects;

public readonly record struct HttpStatusRecord
{
    public int Code { get; }
    public string ReasonPhrase { get; }

    public HttpStatusRecord(int code, string? reasonPhrase = null)
    {
        if (code < 100 || code > 599)
            throw new ArgumentOutOfRangeException(nameof(code), "Invalid HTTP status code.");
        Code = code;
        ReasonPhrase = reasonPhrase ?? ((HttpStatusCode)code).ToString();
    }

    public bool IsSuccess => Code is >= 200 and < 300;
    public static implicit operator int(HttpStatusRecord s) => s.Code;
    public override string ToString() => $"{Code} {ReasonPhrase}";
}
