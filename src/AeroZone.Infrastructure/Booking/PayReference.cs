using System.Security.Cryptography;

namespace AeroZone.Infrastructure.Bookings;

internal static class PayReference
{
    internal const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    internal static string Create()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        Span<char> value = stackalloc char[10];
        value[0] = 'A';
        value[1] = 'Z';
        for (var i = 0; i < bytes.Length; i++)
            value[i + 2] = Alphabet[bytes[i] & 31];
        return new string(value);
    }
}
