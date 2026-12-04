using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class AuthenticationBoundaryTests
{
    [Fact]
    public async Task CounterAuthenticationFailureReturnsSafeNoStoreProblem()
    {
        using var root = new AeroZoneWebApplicationFactory();
        using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountAuthentication>();
            services.AddScoped<IAccountAuthentication, UnavailableAccountAuthentication>();
        }));
        using var client = AuthenticationSqlTests.NewClient(factory);
        var formatter = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("Cookies").TicketDataFormat;
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new(ClaimTypes.NameIdentifier, "42"), new(ClaimTypes.Name, "fixture"),
            new(ClaimTypes.Role, "Admin"), new("stamp", "fixture"), new("password-change-required", "0"),
            new("aerozone:session", Guid.NewGuid().ToString("N"))
        ], "Cookies"));
        var ticket = formatter.Protect(new AuthenticationTicket(principal,
            new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, "Cookies"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/customers/search?q=fixture");
        request.Headers.Add("Cookie", "__Host-aerozone=" + ticket);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-failure-fixture", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("BKG_UNEXPECTED", json.RootElement.GetProperty("code").GetString());
        Assert.True(Guid.TryParseExact(json.RootElement.GetProperty("traceId").GetString(), "N", out _));
    }

    private sealed class UnavailableAccountAuthentication : IAccountAuthentication
    {
        public Task<AccountSession?> FindSessionAsync(int userId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("private-failure-fixture");
        public Task<Result<AccountSession>> LoginAsync(string identifier, string password, Guid correlation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<Result<AccountSession>> LoginWithGoogleAsync(string subject, Guid correlation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task RecordLogoutAsync(CurrentUserIdentity identity, Guid correlation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task RecordGoogleFailureAsync(Guid correlation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task RegistrationUsesAnIndependentHourlyIpBudget()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = AuthenticationSqlTests.NewClient(factory);
        var token = await AuthenticationSqlTests.TokenAsync(client, "/account/register");
        for (var index = 0; index < 6; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/register")
            {
                Content = new FormUrlEncodedContent([new("__RequestVerificationToken", token)])
            };
            request.Headers.Add("X-Forwarded-For", $"192.0.2.{index + 1}");
            using var response = await client.SendAsync(request);
            Assert.Equal(index == 5 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task LifecycleRoutesDeclareAuthorizationAndRejectPostsWithoutAntiforgery()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = AuthenticationSqlTests.NewClient(factory);
        var endpoints = factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints;
        foreach (var endpoint in endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
                     .Where(x => x.RoutePattern.RawText?.StartsWith("/account/", StringComparison.Ordinal) == true))
        {
            Assert.True(endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null ||
                endpoint.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any(x => x.Policy is not null));
        }
        var login = await client.GetStringAsync("/account/login");
        foreach (var path in new[] { "/account/register", "/account/recovery" })
        {
            Assert.Contains($"href=\"{path}\"", login);
            using var page = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.True(page.Headers.CacheControl!.NoStore);
            using var post = await client.PostAsync(path + "/send", new FormUrlEncodedContent([]));
            Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        }
        foreach (var path in new[] { "/account/password", "/account/password-required", "/account/methods" })
        {
            using var page = await client.GetAsync(path);
            Assert.StartsWith("/account/login", AuthenticationSqlTests.RedirectPath(page));
        }
    }

    [Fact]
    public async Task HttpLoginRedirectsGetAndRejectsCredentialPost()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var get = await client.GetAsync("/account/login");
        Assert.Equal("https://localhost:18443/account/login", get.Headers.Location!.AbsoluteUri);
        using var post = await client.PostAsync("/account/login", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
    }

    [Fact]
    public async Task MissingGoogleConfigurationOffersNoChallenge()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = AuthenticationSqlTests.NewClient(factory);
        var html = await client.GetStringAsync("/account/login");
        Assert.DoesNotContain("action=\"/account/google\"", html);
        using var start = await AuthenticationSqlTests.PostAsync(client, "/account/google", await AuthenticationSqlTests.TokenAsync(client), []);
        Assert.Equal(HttpStatusCode.NotFound, start.StatusCode);
    }

    [Fact]
    public async Task LoginRateLimitUsesConnectionIpInsteadOfForwardedHeader()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = AuthenticationSqlTests.NewClient(factory);
        var token = await AuthenticationSqlTests.TokenAsync(client);
        for (var index = 0; index < 11; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/account/login")
            {
                Content = new FormUrlEncodedContent([new("__RequestVerificationToken", token)])
            };
            request.Headers.Add("X-Forwarded-For", $"192.0.2.{index + 1}");
            using var result = await client.SendAsync(request);
            Assert.Equal(index < 10 ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests, result.StatusCode);
        }
    }

    [Theory]
    [InlineData("stamp", "duplicate")]
    [InlineData("customer", "7")]
    [InlineData(ClaimTypes.Role, "Admin")]
    public async Task MalformedProtectedCookieIsRejectedBeforeAnyDatabaseRead(string claim, string value)
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var client = AuthenticationSqlTests.NewClient(factory);
        var formatter = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("Cookies").TicketDataFormat;
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "42"), new Claim(ClaimTypes.Name, "fixture"),
            new Claim(ClaimTypes.Role, "Admin"), new Claim("stamp", "fixture"),
            new Claim("password-change-required", "0"), new Claim(claim, value)
        ], "Cookies"));
        var ticket = formatter.Protect(new AuthenticationTicket(principal,
            new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, "Cookies"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ops/schedule");
        request.Headers.Add("Cookie", "__Host-aerozone=" + ticket);
        using var response = await client.SendAsync(request);
        Assert.StartsWith("/account/login", AuthenticationSqlTests.RedirectPath(response));
    }
}
