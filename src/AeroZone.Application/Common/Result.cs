using System.Diagnostics.CodeAnalysis;

namespace AeroZone.Application.Common;

public sealed class Result<T>
{
    private Result(T? data, Error? error)
    {
        Data = data;
        Error = error;
    }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public T? Data { get; }

    public Error? Error { get; }

    public static Result<T> Ok(T data) => new(data, null);

    public static Result<T> Fail(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error);
    }
}
