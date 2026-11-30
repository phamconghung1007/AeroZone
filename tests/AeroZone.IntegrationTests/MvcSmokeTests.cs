using System.Net;
using System.Security.Claims;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class MvcSmokeTests(AeroZoneWebApplicationFactory factory)
    : IClassFixture<AeroZoneWebApplicationFactory>
{
    [Fact]
    public async Task HomeRendersTheRazorView()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("lang=\"vi\"", html);
        Assert.Contains("<h1>AeroZone</h1>", html);
    }

    [Fact]
    public void HostResolvesTheClockAndCurrentUser()
    {
        using var scope = factory.Services.CreateScope();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();
        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();

        Assert.Same(TimeProvider.System, scope.ServiceProvider.GetRequiredService<TimeProvider>());
        Assert.IsType<VietnamClock>(clock);
        Assert.Equal(TimeSpan.FromHours(7), clock.Now.Offset);
        Assert.False(currentUser.IsAuthenticated);
        Assert.Null(currentUser.Identity);
    }

    [Theory]
    [InlineData(Role.Staff, "branch", 23)]
    [InlineData(Role.Customer, "customer", 31)]
    public void CurrentUserMapsOnlyAuthenticatedIdentityWithCorrectScope(Role role, string scopeClaim, int scopeId)
    {
        using var scope = factory.Services.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var previous = accessor.HttpContext;
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "17"),
            new Claim(ClaimTypes.Name, "fixture-user"),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim(scopeClaim, scopeId.ToString(System.Globalization.CultureInfo.InvariantCulture))
        ], "test");
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        try
        {
            var user = Assert.IsType<CurrentUserIdentity>(currentUser.Identity);
            Assert.True(currentUser.IsAuthenticated);
            Assert.Equal(17, user.Id);
            Assert.Equal("fixture-user", user.Username);
            Assert.Equal(role, user.Role);
            Assert.Equal(scopeClaim == "branch" ? scopeId : null, user.BranchId);
            Assert.Equal(scopeClaim == "customer" ? scopeId : null, user.CustomerId);

            identity.AddClaim(new Claim(scopeClaim == "branch" ? "customer" : "branch", "32"));
            Assert.False(currentUser.IsAuthenticated);
        }
        finally
        {
            accessor.HttpContext = previous;
        }
    }

    [Fact]
    public void HostResolvesSingletonFactoryAndIndependentScopedContexts()
    {
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();
        var contextFactory = first.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        Assert.Same(contextFactory, second.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>());

        var firstContext = first.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Same(firstContext, first.ServiceProvider.GetRequiredService<AppDbContext>());
        Assert.NotSame(firstContext, second.ServiceProvider.GetRequiredService<AppDbContext>());

        using var factoryContext = contextFactory.CreateDbContext();
        Assert.NotSame(firstContext, factoryContext);
        Assert.True(factoryContext.Database.IsSqlServer());
        Assert.Equal("Bookings", factoryContext.Model.FindEntityType(typeof(Booking))!.GetTableName());
        Assert.Equal(System.Data.ConnectionState.Closed, factoryContext.Database.GetDbConnection().State);
    }
}
