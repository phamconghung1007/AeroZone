using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record VerificationScope(int? UserId, string Destination, VerificationChannel Channel,
    VerificationPurpose Purpose, string Flow, string Operation, string? OwnerStamp = null)
{
    public override string ToString() => nameof(VerificationScope);

    public static VerificationScope? Create(int? owner, string destination, VerificationPurpose purpose, string flow, string operation)
    {
        var login = LoginIdentifier.Parse(destination);
        if (login.Email is { } email)
            return new(owner, email, VerificationChannel.Email, purpose, flow, operation);
        return login.Phone is { } phone ? new(owner, phone, VerificationChannel.Sms, purpose, flow, operation) : null;
    }
}

public readonly record struct VerificationDelivery(DateTimeOffset ExpiresAt, DateTimeOffset NextResendAt);

public interface IVerificationService
{
    Task<Result<VerificationDelivery>> SendAsync(VerificationScope scope, CancellationToken cancellationToken);
}
