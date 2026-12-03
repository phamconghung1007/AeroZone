using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AeroZone.Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace AeroZone.Infrastructure.Security;

internal sealed class OtpCryptography(IConfiguration configuration)
{
    internal string? ActiveVersion => configuration["Otp:ActiveKeyVersion"];
    internal bool Enabled => bool.TryParse(configuration["Otp:Enabled"], out var enabled) && enabled;

    internal static string Generate() => RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    internal static bool IsCode(string? code) => code is { Length: 6 } && code.All(char.IsAsciiDigit);

    internal static string Hash(params string[] parts) => Convert.ToHexString(SHA256.HashData(Encode(parts)));

    private static byte[] Encode(params string[] parts)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        foreach (var part in parts)
            writer.Write(part);
        writer.Flush();
        return stream.ToArray();
    }

    internal byte[]? Sign(VerificationChallenge challenge, string code)
    {
        if (!Enabled || !IsCode(code) || challenge.KeyVersion is not { Length: >= 1 and <= 32 } version ||
            version.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            return null;
        var encoded = configuration[$"Otp:HmacKeys:{version}"];
        if (encoded is null)
            return null;
        Span<byte> key = stackalloc byte[128];
        try
        {
            if (!Convert.TryFromBase64String(encoded, key, out var length) || length < 32)
                return null;
            return HMACSHA256.HashData(key[..length], Encode("AeroZone.Otp.v1", version,
                challenge.UserId?.ToString(CultureInfo.InvariantCulture) ?? "", challenge.Destination,
                challenge.Channel.ToString(), challenge.Purpose.ToString(), challenge.FlowHash, challenge.OperationHash,
                challenge.CreatedAt.Ticks.ToString(CultureInfo.InvariantCulture), code));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    internal bool? Matches(VerificationChallenge challenge, string code)
    {
        var hash = Sign(challenge, code);
        return hash is null ? null : CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(challenge.CodeHash));
    }
}
