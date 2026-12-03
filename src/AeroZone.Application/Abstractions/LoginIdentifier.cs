using System.Globalization;
using System.Text;

namespace AeroZone.Application.Abstractions;

public sealed record LoginIdentifier(string? Username, string? Email, string? Phone)
{
    public static LoginIdentifier Parse(string? input)
    {
        var value = input?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(value) || value.Length > 254
            ? new(null, null, null)
            : new(value.Length <= 30 ? value : null, NormalizeEmail(value), NormalizePhone(value));
    }

    public override string ToString() => nameof(LoginIdentifier);

    private static string? NormalizeEmail(string value)
    {
        var at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1 || value.IndexOf('@') != at ||
            value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
            return null;
        try
        {
            var domain = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(value[(at + 1)..]).ToLowerInvariant();
            var normalized = value[..(at + 1)] + domain;
            return normalized.Length <= 254 ? normalized : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? NormalizePhone(string value)
    {
        if (value.StartsWith("+84", StringComparison.Ordinal))
            value = "0" + value[3..];
        else if (value.StartsWith("84", StringComparison.Ordinal))
            value = "0" + value[2..];
        return value.Length == 10 && value[0] == '0' && value.All(char.IsAsciiDigit) ? value : null;
    }

    public static bool IsSupportedPassword(string? password) =>
        !string.IsNullOrEmpty(password) && password.Length <= 72 &&
        !password.Contains('\0') && Encoding.UTF8.GetByteCount(password) <= 72;
}
