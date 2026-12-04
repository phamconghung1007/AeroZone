using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public interface ICurrentUser
{
    CurrentUserIdentity? Identity { get; }
    string? SecurityStamp { get; }
    string? SessionBinding => null;
    string? IpAddress => null;

    bool IsAuthenticated => Identity is not null;
}

public sealed record CurrentUserIdentity(
    int Id,
    string Username,
    Role Role,
    int? BranchId,
    int? CustomerId);
