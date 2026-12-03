using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class AccountLifecyclePolicyTests
{
    [Theory]
    [InlineData("DemoPass8", "DemoPass8", "customer_test", true)]
    [InlineData("DemoPass8", "DemoPass8", "DEMOPASS8", false)]
    [InlineData("DemoPass8", "other", null, false)]
    [InlineData("Short1", "Short1", null, false)]
    [InlineData("123456789", "123456789", null, false)]
    [InlineData("abcdefghi", "abcdefghi", null, false)]
    [InlineData("Demo\0Pass8", "Demo\0Pass8", null, false)]
    public void EnforcesNewPasswordPolicy(string password, string confirmation, string? username, bool accepts) =>
        Assert.Equal(accepts, NewPasswordPolicy.Accepts(password, confirmation, username));

    [Fact]
    public void RejectsPasswordBeyondBCryptByteLimit()
    {
        var exact = new string('ă', 35) + "A2";
        Assert.True(NewPasswordPolicy.Accepts(exact, exact));
        Assert.False(NewPasswordPolicy.Accepts(exact + "3", exact + "3"));
    }

    [Theory]
    [InlineData("Somebody@GMAIL.COM", "true", null, "somebody@gmail.com")]
    [InlineData("staff@example.invalid", "true", "EXAMPLE.INVALID", "staff@example.invalid")]
    [InlineData("staff@example.invalid", "true", null, null)]
    [InlineData("staff@example.invalid.evil", "true", "example.invalid", null)]
    [InlineData("staff@gmail.com", "false", null, null)]
    [InlineData(null, "true", null, null)]
    public void GoogleEmailRequiresVerificationAndAuthority(string? email, string? verified, string? domain, string? expected) =>
        Assert.Equal(expected, GoogleRegistration.GetTrustedEmail(email, verified, domain));

    [Theory]
    [InlineData("GoogleOpaqueSubject", true)]
    [InlineData("Subject ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Subject\nOther", false)]
    public void GoogleSubjectIsOpaqueButCannotContainControlOrTrailingSpace(string? subject, bool valid) =>
        Assert.Equal(valid, GoogleRegistration.ValidSubject(subject));

    [Fact]
    public void VerificationUsesLoginNormalizationAndRedactsScope()
    {
        var email = VerificationScope.Create(null, "  Person@BÜCHER.DE  ", VerificationPurpose.Register, "browser", "operation");
        Assert.NotNull(email);
        Assert.Equal("person@xn--bcher-kva.de", email.Destination);
        Assert.Equal(VerificationChannel.Email, email.Channel);
        Assert.Equal("VerificationScope", email.ToString());
        var phone = VerificationScope.Create(42, "+84900000001", VerificationPurpose.ResetPassword, "browser", "operation");
        Assert.NotNull(phone);
        Assert.Equal("0900000001", phone.Destination);
        Assert.Equal(VerificationChannel.Sms, phone.Channel);
        Assert.Null(VerificationScope.Create(null, "invalid", VerificationPurpose.Register, "browser", "operation"));
        Assert.Equal("AccountOwner", new AccountOwner(42, "sensitive").ToString());
        Assert.Equal("GoogleRegistration", new GoogleRegistration("opaque", "example@gmail.com").ToString());
    }
}
