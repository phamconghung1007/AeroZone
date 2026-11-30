using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Messaging;

namespace AeroZone.Web.Operations;

public static class DeliveryConfiguration
{
    public static void AddConfiguredDelivery(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (FakeEnabled(configuration, environment, "Email"))
            services.AddSingleton<IEmailSender>(new FakeEmailSender());
        if (FakeEnabled(configuration, environment, "Sms"))
            services.AddSingleton<ISmsSender>(new FakeSmsSender());

        if (IsEnabled(configuration, "Authentication:Google:Enabled"))
        {
            Require(configuration, "Authentication:Google:ClientId");
            Require(configuration, "Authentication:Google:ClientSecret");
        }

        if (IsEnabled(configuration, "Otp:Enabled"))
        {
            var version = Require(configuration, "Otp:ActiveKeyVersion");
            if (version.Length > 32 || version.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
                throw new DeliveryConfigurationException("Invalid OTP key version.");

            foreach (var key in configuration.GetSection("Otp:HmacKeys").GetChildren())
                ValidateKey(key.Value);
            ValidateKey(configuration.GetSection("Otp:HmacKeys")[version]);
        }
    }

    private static bool IsEnabled(IConfiguration configuration, string key)
    {
        var configured = configuration[key];
        if (configured is null)
            return false;
        return bool.TryParse(configured, out var enabled)
            ? enabled
            : throw new DeliveryConfigurationException($"Invalid boolean in {key}.");
    }

    private static bool FakeEnabled(IConfiguration configuration, IHostEnvironment environment, string channel)
    {
        var section = $"Messaging:{channel}";
        switch (configuration[$"{section}:Mode"])
        {
            case null or "Disabled":
                return false;
            case "Fake" when environment.IsDevelopment():
                return true;
            case "Fake":
                throw new DeliveryConfigurationException($"Fake {channel} delivery requires Development.");
            case "External":
                if (channel == "Email")
                {
                    Require(configuration, $"{section}:Host");
                    Require(configuration, $"{section}:Username");
                    Require(configuration, $"{section}:Password");
                }
                else
                {
                    Require(configuration, $"{section}:Endpoint");
                    Require(configuration, $"{section}:ApiKey");
                }
                Require(configuration, $"{section}:Sender");
                throw new DeliveryConfigurationException($"External {channel} delivery is unavailable.");
            default:
                throw new DeliveryConfigurationException($"Invalid delivery mode in {section}:Mode.");
        }
    }

    private static void ValidateKey(string? encoded)
    {
        Span<byte> decoded = stackalloc byte[128];
        var valid = encoded is not null && Convert.TryFromBase64String(encoded, decoded, out var size) && size >= 32;
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(decoded);
        if (!valid)
            throw new DeliveryConfigurationException("OTP HMAC keys must be base64 and contain 32 to 128 bytes.");
    }

    private static string Require(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return !string.IsNullOrWhiteSpace(value) ? value : throw new DeliveryConfigurationException($"Missing configuration setting {key}.");
    }
}

public sealed class DeliveryConfigurationException(string message) : Exception(message)
{
}
