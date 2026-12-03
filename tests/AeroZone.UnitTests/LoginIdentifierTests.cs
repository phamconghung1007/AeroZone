using AeroZone.Application.Abstractions;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class LoginIdentifierTests
{
    [Theory]
    [InlineData(" Ad.Min+Alt@BÜCHER.de ", "ad.min+alt@bücher.de", "ad.min+alt@xn--bcher-kva.de", null)]
    [InlineData(" +84900000001 ", "+84900000001", null, "0900000001")]
    [InlineData("84900000001", "84900000001", null, "0900000001")]
    [InlineData("0900000001", "0900000001", null, "0900000001")]
    [InlineData("  ADMIN ", "admin", null, null)]
    [InlineData("a@invalid domain", "a@invalid domain", null, null)]
    [InlineData("a@b@c", "a@b@c", null, null)]
    [InlineData("٠٩٠٠٠٠٠٠٠١", "٠٩٠٠٠٠٠٠٠١", null, null)]
    [InlineData("", null, null, null)]
    [InlineData(null, null, null, null)]
    public void NormalizesSeparateNamespaces(string? raw, string? username, string? email, string? phone)
    {
        var result = LoginIdentifier.Parse(raw);
        Assert.Equal(new LoginIdentifier(username, email, phone), result);
        Assert.Equal("LoginIdentifier", result.ToString());
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("ab\0cd", false)]
    public void ValidatesPasswordInput(string? input, bool expected) =>
        Assert.Equal(expected, LoginIdentifier.IsSupportedPassword(input));

    [Fact]
    public void CountsBytesRatherThanCharacters()
    {
        Assert.True(LoginIdentifier.IsSupportedPassword(new string('á', 36)));
        Assert.False(LoginIdentifier.IsSupportedPassword(new string('á', 37)));
        Assert.False(LoginIdentifier.IsSupportedPassword(new string('a', 73)));
        Assert.Null(LoginIdentifier.Parse(new string('a', 255)).Username);
    }
}
