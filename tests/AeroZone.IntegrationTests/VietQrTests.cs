using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using AeroZone.Web.Controllers;
using Xunit;
using ZXing;

namespace AeroZone.IntegrationTests;

public sealed class VietQrTests
{
    [Theory]
    [InlineData("970436", "001234567890", 150000, "AZ01234567",
        "00020101021238560010A0000007270126000697043601120012345678900208QRIBFTTA530370454061500005802VN62140810AZ012345676304651C")]
    [InlineData("000000", "5", 1, "AZZZZZZZZZ",
        "00020101021238450010A00000072701150006000000010150208QRIBFTTA5303704540115802VN62140810AZZZZZZZZZ630402B1")]
    public void MatchesIndependentPayloadVectors(string bin, string number, int amount, string reference, string expected)
    {
        var payload = VietQrPayload.Create(bin, number, amount, reference);
        Assert.Equal(expected, payload);
        AssertPayload(payload!, bin, number, amount, reference);
    }

    [Fact]
    public void RejectsAmbiguousFieldsAndAmounts()
    {
        Assert.Null(VietQrPayload.Create("１２３４５６", "1", 1, "AZ01234567"));
        Assert.Null(VietQrPayload.Create("970436", "1 2", 1, "AZ01234567"));
        Assert.Null(VietQrPayload.Create("970436", "1é", 1, "AZ01234567"));
        Assert.Null(VietQrPayload.Create("970436", "1", 1, "AZ0123IO67"));
        Assert.Null(VietQrPayload.Create("970436", "1", 0, "AZ01234567"));
        Assert.Null(VietQrPayload.Create("970436", "1", 0.5m, "AZ01234567"));
    }

    internal static void AssertPayload(string payload, string bin, string number, decimal amount, string reference)
    {
        var fields = ReadTags(payload);
        Assert.Equal(new[] { "00", "01", "38", "53", "54", "58", "62", "63" }, fields.Keys);
        Assert.Equal("01", fields["00"]);
        Assert.Equal("12", fields["01"]);
        Assert.Equal("704", fields["53"]);
        Assert.Equal(amount.ToString("0", CultureInfo.InvariantCulture), fields["54"]);
        Assert.Equal("VN", fields["58"]);
        var merchant = ReadTags(fields["38"]);
        Assert.Equal(new[] { "00", "01", "02" }, merchant.Keys);
        Assert.Equal("A000000727", merchant["00"]);
        Assert.Equal("QRIBFTTA", merchant["02"]);
        var recipient = ReadTags(merchant["01"]);
        Assert.Equal(new[] { "00", "01" }, recipient.Keys);
        Assert.Equal(bin, recipient["00"]);
        Assert.Equal(number, recipient["01"]);
        var additional = ReadTags(fields["62"]);
        Assert.Equal(reference, Assert.Single(additional).Value);
        Assert.Equal("08", Assert.Single(additional).Key);

        // Running the reflected polynomial over reversed bits is independent of the encoder's loop.
        var register = 0xffff;
        foreach (var octet in Encoding.ASCII.GetBytes(payload[..^4]))
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                var different = ((register ^ (octet >> bit)) & 1) != 0;
                register = (register >> 1) ^ (different ? 0x8408 : 0);
            }
        }
        var expected = 0;
        for (var bit = 0; bit < 16; bit++)
            expected = (expected << 1) | ((register >> bit) & 1);
        Assert.Equal(expected.ToString("X4", CultureInfo.InvariantCulture), fields["63"]);
    }

    private static Dictionary<string, string> ReadTags(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < text.Length;)
        {
            Assert.True(index + 4 <= text.Length);
            var tag = text.Substring(index, 2);
            var length = int.Parse(text.AsSpan(index + 2, 2), NumberStyles.None, CultureInfo.InvariantCulture);
            index += 4;
            Assert.InRange(length, 1, text.Length - index);
            Assert.True(result.TryAdd(tag, text.Substring(index, length)));
            index += length;
        }
        return result;
    }

    internal static string DecodePng(byte[] png)
    {
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        using var compressed = new MemoryStream();
        var width = 0;
        var height = 0;
        for (var offset = 8; offset + 12 <= png.Length;)
        {
            var size = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            Assert.InRange(size, 0, png.Length - offset - 12);
            var tag = Encoding.ASCII.GetString(png, offset + 4, 4);
            var data = png.AsSpan(offset + 8, size);
            switch (tag)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    Assert.Equal((byte)1, data[8]);
                    Assert.Equal((byte)0, data[9]);
                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
            }
            offset += size + 12;
        }

        Assert.InRange(width, 50, 1024);
        Assert.Equal(width, height);
        compressed.Position = 0;
        using var deflate = new ZLibStream(compressed, CompressionMode.Decompress);
        var pixels = new byte[width * height];
        var row = new byte[1 + (width + 7) / 8];
        for (var y = 0; y < height; y++)
        {
            deflate.ReadExactly(row);
            Assert.Equal(0, row[0]);
            for (var x = 0; x < width; x++)
                pixels[y * width + x] = (byte)(((row[1 + x / 8] >> (7 - x % 8)) & 1) * 255);
        }
        Assert.Equal(-1, deflate.ReadByte());
        var source = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        var result = new BarcodeReaderGeneric().Decode(source);
        Assert.NotNull(result);
        Assert.Equal(BarcodeFormat.QR_CODE, result.BarcodeFormat);
        return result.Text;
    }
}
