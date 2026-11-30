using System.Collections.Concurrent;
using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Messaging;
using AeroZone.Web.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class DeliveryTests
{
    [Theory]
    [InlineData(DeliveryStatus.Accepted, true)]
    [InlineData(DeliveryStatus.Rejected, false)]
    [InlineData(DeliveryStatus.Uncertain, false)]
    public async Task FakesReportOutcomeAndOnlyCaptureAcceptedMessages(DeliveryStatus status, bool captured)
    {
        var emails = new ConcurrentQueue<EmailMessage>();
        var texts = new ConcurrentQueue<SmsMessage>();
        var email = new FakeEmailSender(status, emails.Enqueue);
        var sms = new FakeSmsSender(status, texts.Enqueue);
        await Parallel.ForEachAsync(Enumerable.Range(0, 32), async (index, cancellationToken) =>
        {
            Assert.Equal(status, await email.SendAsync(new EmailMessage("fixture@example.invalid", "Test", index.ToString()), cancellationToken));
            Assert.Equal(status, await sms.SendAsync(new SmsMessage("0900000000", index.ToString()), cancellationToken));
        });

        Assert.Equal(captured ? 32 : 0, emails.Select(message => message.Body).Distinct().Count());
        Assert.Equal(captured ? 32 : 0, texts.Select(message => message.Body).Distinct().Count());
        Assert.Equal("EmailMessage", new EmailMessage("fixture@example.invalid", "Test", "test body").ToString());
        Assert.Equal("SmsMessage", new SmsMessage("0900000000", "test body").ToString());
    }

    [Fact]
    public async Task CancelledDeliveryIsNotCaptured()
    {
        var emails = new ConcurrentQueue<EmailMessage>();
        var texts = new ConcurrentQueue<SmsMessage>();
        var email = new FakeEmailSender(capture: emails.Enqueue);
        var sms = new FakeSmsSender(capture: texts.Enqueue);
        var cancelled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => email.SendAsync(new("fixture@example.invalid", "Test", "test body"), cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sms.SendAsync(new("0900000000", "test body"), cancelled));
        Assert.Empty(emails);
        Assert.Empty(texts);
    }

    [Fact]
    public void DevelopmentRegistersOnlyExplicitlySelectedFakes()
    {
        var builder = Configure("Development", new Dictionary<string, string?> { ["Messaging:Email:Mode"] = "Fake" });
        builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment);
        Assert.Contains(builder.Services, entry => entry.ServiceType == typeof(IEmailSender) && entry.ImplementationInstance is FakeEmailSender);
        Assert.DoesNotContain(builder.Services, entry => entry.ServiceType == typeof(ISmsSender));
    }

    [Theory]
    [InlineData("Production", "Email")]
    [InlineData("Production", "Sms")]
    [InlineData("Staging", "Sms")]
    public void NonDevelopmentRejectsFakes(string environment, string channel)
    {
        var builder = Configure(environment, new Dictionary<string, string?> { [$"Messaging:{channel}:Mode"] = "Fake" });
        var failure = Assert.Throws<DeliveryConfigurationException>(() =>
            builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment));
        Assert.Equal($"Fake {channel} delivery requires Development.", failure.Message);
    }

    [Theory]
    [InlineData("Authentication:Google:Enabled", "true", "Authentication:Google:ClientId")]
    [InlineData("Messaging:Email:Mode", "External", "Messaging:Email:Host")]
    [InlineData("Messaging:Sms:Mode", "External", "Messaging:Sms:Endpoint")]
    [InlineData("Otp:Enabled", "true", "Otp:ActiveKeyVersion")]
    [InlineData("Messaging:Sms:Mode", "redact-this-configuration-value", "Messaging:Sms:Mode")]
    public void InvalidConfigurationReportsOnlyTheSettingName(string key, string value, string expected)
    {
        var builder = Configure("Production", new Dictionary<string, string?> { [key] = value });
        var failure = Assert.Throws<DeliveryConfigurationException>(() =>
            builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment));
        Assert.Contains(expected, failure.Message);
        Assert.DoesNotContain("redact-this-configuration-value", failure.Message);
    }

    [Fact]
    public void OtpConfigurationRequiresAValidActiveKey()
    {
        var builder = Configure("Development", new Dictionary<string, string?>
        {
            ["Otp:Enabled"] = "true",
            ["Otp:ActiveKeyVersion"] = "v2",
            ["Otp:HmacKeys:v1"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
        });
        Assert.Throws<DeliveryConfigurationException>(() => builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment));
        builder.Configuration["Otp:HmacKeys:v2"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        Assert.Throws<DeliveryConfigurationException>(() => builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment));
        builder.Configuration["Otp:HmacKeys:v2"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment);
    }

    private static WebApplicationBuilder Configure(string environment, Dictionary<string, string?> values)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        return builder;
    }
}
