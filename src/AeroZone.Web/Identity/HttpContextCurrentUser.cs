using System.Globalization;
using System.Security.Claims;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;

namespace AeroZone.Web.Identity;

internal sealed class HttpContextCurrentUser(IHttpContextAccessor contextAccessor) : ICurrentUser
{
    public CurrentUserIdentity? Identity => ReadIdentity(contextAccessor.HttpContext?.User);
    public string? SecurityStamp => contextAccessor.HttpContext is { } context
        ? AuthenticationSetup.Owner(context)?.SecurityStamp : null;
    public string? SessionBinding => contextAccessor.HttpContext is { } context && AuthenticationSetup.Owner(context) is not null
        ? AuthenticationSetup.SessionBinding(context.User) : null;
    public string? IpAddress
    {
        get
        {
            var address = contextAccessor.HttpContext?.Connection.RemoteIpAddress;
            return address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4().ToString()
                : address is null ? null : new System.Net.IPAddress(address.GetAddressBytes()).ToString();
        }
    }

    internal static CurrentUserIdentity? ReadIdentity(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity { IsAuthenticated: true } identity ||
            principal.Identities.Count() != 1)
        {
            return null;
        }

        if (!TryReadClaim(identity, ClaimTypes.NameIdentifier, out var idClaim)
            || !TryParseId(idClaim, out var id)
            || !TryReadClaim(identity, identity.NameClaimType, out var username)
            || string.IsNullOrWhiteSpace(username)
            || !TryReadClaim(identity, identity.RoleClaimType, out var roleClaim)
            || !Enum.TryParse<Role>(roleClaim, out var role)
            || !Enum.IsDefined(role)
            || roleClaim != role.ToString()
            || !TryReadOptionalId(identity, "branch", out var branchId)
            || !TryReadOptionalId(identity, "customer", out var customerId))
        {
            return null;
        }

        var hasBranch = role is Role.Manager or Role.Staff;
        var hasCustomer = role == Role.Customer;
        if (hasBranch != branchId.HasValue || hasCustomer != customerId.HasValue)
        {
            return null;
        }

        return new CurrentUserIdentity(id, username, role, branchId, customerId);
    }

    internal static bool TryReadClaim(ClaimsIdentity identity, string type, out string? value)
    {
        using var claims = identity.FindAll(type).GetEnumerator();
        value = claims.MoveNext() ? claims.Current.Value : null;
        return !claims.MoveNext();
    }

    private static bool TryReadOptionalId(ClaimsIdentity identity, string type, out int? value)
    {
        value = null;
        if (!TryReadClaim(identity, type, out var claim))
        {
            return false;
        }

        if (claim is null)
        {
            return true;
        }

        if (!TryParseId(claim, out var id))
        {
            return false;
        }

        value = id;
        return true;
    }

    private static bool TryParseId(string? claim, out int id) =>
        int.TryParse(claim, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
}
