namespace AeroZone.Application.Common;

public sealed record Error
{
    public Error(string code, string message, string? field = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        Code = code;
        Message = message;
        Field = field;
    }

    public string Code { get; }

    public string Message { get; }

    public string? Field { get; }
}
