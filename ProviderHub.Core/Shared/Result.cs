using ProviderHub.Core.Domain.Enums;

namespace ProviderHub.Core.Shared;

public readonly struct Result
{
    public bool IsSuccess { get; }
    public ErrorCategory? ErrorCategory { get; }
    public string SanitizedErrorMessage { get; }

    private Result(bool success, ErrorCategory? error, string msg)
    {
        IsSuccess = success;
        ErrorCategory = error;
        SanitizedErrorMessage = msg ?? string.Empty;
    }

    public static Result Ok() => new(true, null, string.Empty);
    public static Result Fail(ErrorCategory category, string sanitizedMessage) => new(false, category, sanitizedMessage);
    public static Result<T> Ok<T>(T value) => Result<T>.Ok(value);
    public static Result<T> Fail<T>(ErrorCategory category, string sanitizedMessage) => Result<T>.Fail(category, sanitizedMessage);
}

public readonly struct Result<T>
{
    public bool IsSuccess { get; }
    public T? Value { get; }
    public ErrorCategory? ErrorCategory { get; }
    public string SanitizedErrorMessage { get; }

    internal Result(bool success, T? value, ErrorCategory? error, string msg)
    {
        IsSuccess = success;
        Value = value;
        ErrorCategory = error;
        SanitizedErrorMessage = msg ?? string.Empty;
    }

    public static Result<T> Ok(T value) => new(true, value, null, string.Empty);
    public static Result<T> Fail(ErrorCategory category, string sanitizedMessage) => new(false, default, category, sanitizedMessage);
}
