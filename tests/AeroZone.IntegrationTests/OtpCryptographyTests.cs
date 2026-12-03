using System.Security.Cryptography;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class OtpCryptographyTests
{
    [Fact]
    public void HmacBindsEveryScopeFieldAndPreservesLeadingZero()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Otp:Enabled"] = "true", ["Otp:ActiveKeyVersion"] = "new",
            ["Otp:HmacKeys:old"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Otp:HmacKeys:new"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        }).Build();
        var crypto = new OtpCryptography(configuration);
        var item = new VerificationChallenge
        {
            UserId = 7, Destination = "fixture@example.invalid", Channel = VerificationChannel.Email,
            Purpose = VerificationPurpose.ResetPassword, KeyVersion = "old", CreatedAt = new DateTime(2026, 12, 3),
            FlowHash = OtpCryptography.Hash("flow", "fixture"), OperationHash = OtpCryptography.Hash("operation", "fixture")
        };
        const string code = "001042";
        var hash = crypto.Sign(item, code);
        Assert.NotNull(hash);
        item.CodeHash = Convert.ToHexString(hash);
        Assert.True(crypto.Matches(item, code));
        Assert.False(crypto.Matches(item, "101042"));
        Assert.Null(crypto.Matches(item, "1042"));
        Assert.Null(crypto.Matches(item, "００１０４２"));
        item.KeyVersion = "new";
        Assert.False(crypto.Matches(item, code));
        item.KeyVersion = "unknown";
        Assert.Null(crypto.Matches(item, code));
        item.KeyVersion = "old";
        item.UserId = 8;
        Assert.False(crypto.Matches(item, code));
        item.UserId = 7;
        item.Purpose = VerificationPurpose.VerifyEmail;
        Assert.False(crypto.Matches(item, code));
        item.Purpose = VerificationPurpose.ResetPassword;
        item.Channel = VerificationChannel.Sms;
        Assert.False(crypto.Matches(item, code));
        item.Channel = VerificationChannel.Email;
        item.Destination = "different@example.invalid";
        Assert.False(crypto.Matches(item, code));
        item.Destination = "fixture@example.invalid";
        item.FlowHash = OtpCryptography.Hash("flow", "changed");
        Assert.False(crypto.Matches(item, code));
        item.FlowHash = OtpCryptography.Hash("flow", "fixture");
        item.OperationHash = OtpCryptography.Hash("operation", "changed");
        Assert.False(crypto.Matches(item, code));
        item.OperationHash = OtpCryptography.Hash("operation", "fixture");
        item.CreatedAt = item.CreatedAt.AddSeconds(1);
        Assert.False(crypto.Matches(item, code));
        configuration["Otp:HmacKeys:old"] = "invalid";
        Assert.Null(crypto.Sign(item, code));
        Assert.NotEqual(OtpCryptography.Hash("ab", "c"), OtpCryptography.Hash("a", "bc"));
        Assert.True(Enumerable.Range(0, 64).All(_ => OtpCryptography.IsCode(OtpCryptography.Generate())));
    }
}
