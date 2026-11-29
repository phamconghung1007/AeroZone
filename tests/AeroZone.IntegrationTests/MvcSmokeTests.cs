using System.Net;
using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class MvcSmokeTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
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
}
