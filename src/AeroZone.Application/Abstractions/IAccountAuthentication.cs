using AeroZone.Application.Common;

namespace AeroZone.Application.Abstractions;

public interface IAccountAuthentication
{
    Task<Result<AccountSession>> LoginAsync(string identifier, string password, Guid correlation, CancellationToken cancellationToken);
    Task<Result<AccountSession>> LoginWithGoogleAsync(string subject, Guid correlation, CancellationToken cancellationToken);
    Task<AccountSession?> FindSessionAsync(int userId, CancellationToken cancellationToken);
    Task RecordLogoutAsync(CurrentUserIdentity identity, Guid correlation, CancellationToken cancellationToken);
    Task RecordGoogleFailureAsync(Guid correlation, CancellationToken cancellationToken);
}

public sealed record AccountSession(CurrentUserIdentity Identity, string SecurityStamp, bool MustChangePassword)
{
    public override string ToString() => nameof(AccountSession);
}
