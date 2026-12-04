using System.Security.Claims;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class CurrentUserTests(AeroZoneWebApplicationFactory factory)
    : IClassFixture<AeroZoneWebApplicationFactory>
{
    [Fact]
    public async Task CookieSignOutRevokesOnlyTheDepartingBookingLookupSession()
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var store = services.GetRequiredService<ExactPhoneSelectionProofs>();
        var actor = new User { Id = 17, Role = Role.Staff, BranchId = 3, SecurityStamp = "current-stamp" };
        var selection = new ExactPhoneSelectionProofs.Match(actor.Id, actor.Role, actor.BranchId, actor.SecurityStamp, 41, "0900000001");
        var now = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.FromHours(7));
        var firstSession = Guid.NewGuid().ToString("N");
        var otherSession = Guid.NewGuid().ToString("N");
        var firstReservation = Assert.IsType<ExactPhoneSelectionProofs.Reservation>(store.Begin(firstSession));
        var otherReservation = Assert.IsType<ExactPhoneSelectionProofs.Reservation>(store.Begin(otherSession));
        var proof = store.Issue(firstReservation, selection, now);
        var otherProof = store.Issue(otherReservation, selection, now);
        Assert.Equal("0900000001", store.AuthorizedPhone(firstSession, proof, actor, 41, now.AddMinutes(4)));
        Assert.Null(store.AuthorizedPhone(firstSession, proof, actor, 41, now.AddMinutes(5)));

        var scheme = new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
        var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme.Name);
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(
                CreateClaims("17", "Staff", branch: "3").Append(new Claim("aerozone:session", firstSession)), scheme.Name))
        };
        await options.Events.SigningOut(new CookieSigningOutContext(context, scheme, options, new AuthenticationProperties(),
            options.Cookie.Build(context)));

        Assert.Null(store.AuthorizedPhone(firstSession, proof, actor, 41, now));
        Assert.Null(store.Issue(firstReservation, selection, now));
        Assert.Null(store.Begin(firstSession));
        Assert.Equal("0900000001", store.AuthorizedPhone(otherSession, otherProof, actor, 41, now));
    }

    [Fact]
    public void AnonymousPrincipalCannotSupplyAnIdentity()
    {
        using var scope = factory.Services.CreateScope();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(CreateClaims("17", "Admin")));
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = principal };
        try
        {
            var user = scope.ServiceProvider.GetRequiredService<ICurrentUser>();

            Assert.False(user.IsAuthenticated);
            Assert.Null(user.Identity);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [Theory]
    [InlineData(Role.Admin, null, null)]
    [InlineData(Role.Manager, 3, null)]
    [InlineData(Role.Staff, 3, null)]
    [InlineData(Role.Customer, null, 41)]
    public void ReadsValidRoleAndScope(Role role, int? branch, int? customer)
    {
        var user = ReadIdentity(CreatePrincipal("17", role.ToString(), branch?.ToString(), customer?.ToString()));

        Assert.Equal(new CurrentUserIdentity(17, "aero.user", role, branch, customer), user);
    }

    [Theory]
    [InlineData(null, "Admin", null, null)]
    [InlineData("not-an-id", "Admin", null, null)]
    [InlineData("0", "Admin", null, null)]
    [InlineData("17", "Owner", null, null)]
    [InlineData("17", "99", null, null)]
    [InlineData("17", "1", null, null)]
    [InlineData("17", "Admin", "3", null)]
    [InlineData("17", "Staff", null, null)]
    [InlineData("17", "Staff", "bad", null)]
    [InlineData("17", "Staff", "3", "41")]
    [InlineData("17", "Customer", null, null)]
    [InlineData("17", "Customer", null, "-1")]
    public void RejectsMissingOrInvalidClaims(string? id, string role, string? branch, string? customer)
    {
        Assert.Null(ReadIdentity(CreatePrincipal(id, role, branch, customer)));
    }

    [Fact]
    public void RejectsDuplicateRolesAndMissingUsername()
    {
        var duplicateRoles = CreateClaims("17", "Admin").Append(new Claim(ClaimTypes.Role, "Staff"));
        var missingUsername = CreateClaims("17", "Admin").Where(claim => claim.Type != ClaimTypes.Name);

        Assert.Null(ReadIdentity(new ClaimsPrincipal(new ClaimsIdentity(duplicateRoles, "test"))));
        Assert.Null(ReadIdentity(new ClaimsPrincipal(new ClaimsIdentity(missingUsername, "test"))));
    }

    [Fact]
    public void UserInstanceIsScopedAndReadsOnlyTheCurrentHttpContext()
    {
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        using var firstScope = factory.Services.CreateScope();
        using var secondScope = factory.Services.CreateScope();
        var firstUser = firstScope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var secondUser = secondScope.ServiceProvider.GetRequiredService<ICurrentUser>();

        Assert.Same(firstUser, firstScope.ServiceProvider.GetRequiredService<ICurrentUser>());
        Assert.NotSame(firstUser, secondUser);
        try
        {
            accessor.HttpContext = new DefaultHttpContext
            {
                RequestServices = firstScope.ServiceProvider,
                User = CreatePrincipal("17", "Manager", branch: "3")
            };
            Assert.Equal(17, firstUser.Identity?.Id);
            Assert.Equal(3, firstUser.Identity?.BranchId);

            accessor.HttpContext = new DefaultHttpContext
            {
                RequestServices = secondScope.ServiceProvider,
                User = CreatePrincipal("28", "Customer", customer: "41")
            };
            Assert.Equal(28, secondUser.Identity?.Id);
            Assert.Equal(41, secondUser.Identity?.CustomerId);
            Assert.Null(secondUser.Identity?.BranchId);
        }
        finally
        {
            accessor.HttpContext = null;
        }

        Assert.Null(secondUser.Identity);
    }

    private CurrentUserIdentity? ReadIdentity(ClaimsPrincipal principal)
    {
        using var scope = factory.Services.CreateScope();
        var accessor = factory.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = principal };
        try
        {
            var user = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
            var identity = user.Identity;
            Assert.Equal(identity is not null, user.IsAuthenticated);
            return identity;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    private static ClaimsPrincipal CreatePrincipal(
        string? id, string role, string? branch = null, string? customer = null) =>
        new(new ClaimsIdentity(CreateClaims(id, role, branch, customer), "test"));

    private static IEnumerable<Claim> CreateClaims(
        string? id, string role, string? branch = null, string? customer = null)
    {
        yield return new Claim(ClaimTypes.Name, "aero.user");
        yield return new Claim(ClaimTypes.Role, role);
        if (id is not null)
        {
            yield return new Claim(ClaimTypes.NameIdentifier, id);
        }

        if (branch is not null)
        {
            yield return new Claim("branch", branch);
        }

        if (customer is not null)
        {
            yield return new Claim("customer", customer);
        }
    }
}
