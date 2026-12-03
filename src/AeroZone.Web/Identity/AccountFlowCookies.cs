using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace AeroZone.Web.Identity;

public sealed class AccountFlowCookies(IDataProtectionProvider protection) : IDisposable
{
    private const string BrowserCookie = "__Host-aerozone-flow";
    private readonly AccountAttemptLimiter attempts = new();
    private readonly MemoryCache serverState = new(new MemoryCacheOptions { SizeLimit = 2048 });

    internal bool Allow(string operation, string browser, AccountOwner? owner) => attempts.Allow(operation, browser, owner);

    public void Dispose()
    {
        serverState.Dispose();
        attempts.Dispose();
    }

    internal static string Nonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    internal string Browser(HttpContext http)
    {
        var prior = Read<string>(http, "browser", BrowserCookie);
        if (prior is not null)
            return prior;
        var value = Nonce();
        Write(http, "browser", value, TimeSpan.FromHours(2), BrowserCookie);
        return value;
    }

    internal bool MatchesBrowser(HttpContext http, string? expected) =>
        expected is not null && Read<string>(http, "browser", BrowserCookie) == expected;

    internal T? Read<T>(HttpContext http, string flow, string? cookie = null) where T : class
    {
        if (!http.Request.Cookies.TryGetValue(cookie ?? Name(flow), out var value) || value.Length > 4096)
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(Protector(flow).Unprotect(value));
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    internal void Write<T>(HttpContext http, string flow, T value, TimeSpan lifetime, string? cookie = null) =>
        http.Response.Cookies.Append(cookie ?? Name(flow), Protector(flow).Protect(JsonSerializer.Serialize(value), lifetime),
            Options());

    internal static void Clear(HttpContext http, string flow) => http.Response.Cookies.Delete(Name(flow), Options());

    internal T? ReadServerState<T>(HttpContext http, string flow) where T : class =>
        Read<string>(http, flow) is { } handle ? serverState.Get<T>((flow, handle)) : null;

    internal void WriteServerState<T>(HttpContext http, string flow, T value, TimeSpan lifetime) where T : class
    {
        if (Read<string>(http, flow) is { } previous)
            serverState.Remove((flow, previous));
        if (lifetime <= TimeSpan.Zero)
        {
            Clear(http, flow);
            return;
        }
        var handle = Nonce();
        serverState.Set((flow, handle), value, new MemoryCacheEntryOptions
        {
            Size = 1, AbsoluteExpirationRelativeToNow = lifetime
        });
        Write(http, flow, handle, lifetime);
    }

    internal void ClearServerState(HttpContext http, string flow)
    {
        if (Read<string>(http, flow) is { } handle)
            serverState.Remove((flow, handle));
        Clear(http, flow);
    }

    private ITimeLimitedDataProtector Protector(string flow) =>
        protection.CreateProtector("AeroZone.AccountLifecycle.v1", flow).ToTimeLimitedDataProtector();

    private static string Name(string flow) => "__Host-aerozone-" + flow;
    private static CookieOptions Options() => new()
    {
        Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true
    };
}

internal sealed record AccountOtpFlow(string Browser, VerificationScope Scope, AccountOwner? Owner,
    GoogleRegistration? Google, VerificationDelivery? Delivery, DateTimeOffset RetryAt);

internal sealed record AccountGoogleFlow(string Browser, GoogleRegistration Google);

internal sealed record GooglePasswordFlow(string Browser, AccountOwner Owner, string Subject);
