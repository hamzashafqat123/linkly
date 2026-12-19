namespace Linkly.Core.Services;

public enum ErrorKind
{
    None,
    Validation,
    NotFound,
    Conflict,
    Unavailable,
}

/// <summary>Outcome of a service call. The API layer maps <see cref="ErrorKind"/> to ProblemDetails.</summary>
public sealed class OperationResult<T>
{
    private OperationResult(T? value, ErrorKind error, string? message, IReadOnlyDictionary<string, string[]>? errors)
    {
        Value = value;
        Error = error;
        Message = message;
        ValidationErrors = errors;
    }

    public T? Value { get; }
    public ErrorKind Error { get; }
    public string? Message { get; }
    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; }
    public bool Succeeded => Error == ErrorKind.None;

    public static OperationResult<T> Ok(T value) => new(value, ErrorKind.None, null, null);

    public static OperationResult<T> Invalid(IReadOnlyDictionary<string, string[]> errors) =>
        new(default, ErrorKind.Validation, "One or more validation errors occurred.", errors);

    public static OperationResult<T> Fail(ErrorKind error, string message) => new(default, error, message, null);
}

public enum RedirectStatus
{
    Found,
    NotFound,
    Expired,
}

public sealed record RedirectResult(RedirectStatus Status, string? TargetUrl);
