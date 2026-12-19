using System.Globalization;

namespace AeroZone.Web.Controllers;

internal static class VietQrPayload
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    internal static string? Create(string bin, string account, decimal amount, string payRef)
    {
        if (bin.Length != 6 || !bin.All(char.IsAsciiDigit) || account.Length is < 1 or > 30 ||
            !account.All(char.IsAsciiDigit) || amount <= 0 || amount != decimal.Truncate(amount) ||
            payRef.Length != 10 || !payRef.StartsWith("AZ", StringComparison.Ordinal) ||
            !payRef[2..].All(Alphabet.Contains))
            return null;

        var value = amount.ToString("0", CultureInfo.InvariantCulture);
        if (value.Length > 13) return null;

        var recipient = Tag("00", bin) + Tag("01", account);
        var merchant = Tag("00", "A000000727") + Tag("01", recipient) + Tag("02", "QRIBFTTA");
        var payload = Tag("00", "01") + Tag("01", "12") + Tag("38", merchant) + Tag("53", "704") +
            Tag("54", value) + Tag("58", "VN") + Tag("62", Tag("08", payRef)) + "6304";
        return payload + Crc(payload).ToString("X4", CultureInfo.InvariantCulture);
    }

    private static string Tag(string id, string data) =>
        id + data.Length.ToString("D2", CultureInfo.InvariantCulture) + data;

    private static ushort Crc(string payload)
    {
        ushort crc = 0xffff;
        foreach (var c in payload)
        {
            crc ^= (ushort)(c << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return crc;
    }
}
