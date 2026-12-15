using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record AccountOwner(int Id, string SecurityStamp)
{
    public override string ToString() => nameof(AccountOwner);
}

// Produced by the Web OIDC callback after validation, never constructed from form data.
public sealed record GoogleRegistration(string Subject, string? TrustedEmail)
{
    public override string ToString() => nameof(GoogleRegistration);

    public static bool ValidSubject(string? subject) =>
        subject is { Length: >= 1 and <= 255 } && subject == subject.TrimEnd() && !subject.Any(char.IsControl);

    public static string? GetTrustedEmail(string? email, string? verified, string? hostedDomain)
    {
        if (verified != "true" || LoginIdentifier.Parse(email ?? "").Email is not { } normalized)
            return null;
        var domain = normalized[(normalized.LastIndexOf('@') + 1)..];
        return domain == "gmail.com" || string.Equals(domain, hostedDomain, StringComparison.OrdinalIgnoreCase) ? normalized : null;
    }
}

public readonly record struct AccountMethods(bool LocalPassword, bool Google);

public enum GoogleAccountOperation { Link, Unlink, SetPassword, Contact, BookingContact }

// Created by the account service after reauthentication and kept in Web-protected state.
public sealed record AuthorizedContact(AccountOwner Owner, int CustomerId, byte[] Version, VerificationScope Scope,
    string? GoogleSubject, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(AuthorizedContact);
}

public static class NewPasswordPolicy
{
    public static bool Accepts(string password, string confirmation, string? username = null) =>
        LoginIdentifier.IsSupportedPassword(password) && password.Length >= 8 && password.Any(char.IsLetter) &&
        password.Any(char.IsDigit) && password == confirmation &&
        !string.Equals(password, username, StringComparison.OrdinalIgnoreCase);
}

public interface IAccountLifecycle
{
    Task<bool> HasGoogleOwnerAsync(string subject, CancellationToken ct, int? owner = null);
    Task<Result<int>> RegisterAsync(string fullName, string password, string confirmation, VerificationScope? scope,
        string code, GoogleRegistration? google, Guid correlation, CancellationToken ct);
    Task<AccountOwner?> FindRecoveryOwnerAsync(VerificationScope scope, CancellationToken ct);
    Task<Result<int>> ResetAsync(AccountOwner owner, VerificationScope scope, string code, string password, string confirmation, Guid correlation,
        CancellationToken ct);
    Task<AccountMethods?> MethodsAsync(AccountOwner owner, CancellationToken ct);
    Task<bool> ReauthenticateAsync(AccountOwner owner, string password, CancellationToken ct);
    Task<Result<int>> ChangePasswordAsync(AccountOwner owner, string current, string password, string confirmation,
        string? freshGoogleSubject, Guid correlation, CancellationToken ct);
    Task<Result<int>> ChangeGoogleAsync(AccountOwner owner, GoogleAccountOperation operation, string freshSubject,
        Guid correlation, CancellationToken ct);
    Task<Result<VerificationDelivery>> SendContactAsync(AccountOwner owner, VerificationScope scope, string current,
        string? freshGoogleSubject, CancellationToken ct);
    Task<Result<int>> ChangeContactAsync(AccountOwner owner, VerificationScope scope, string current, string? freshGoogleSubject,
        string code, Guid correlation, CancellationToken ct);
    Task<Result<AuthorizedContact>> PrepareContactAsync(AccountOwner owner, int customerId, byte[] version,
        VerificationChannel channel, string destination, string flow, string password, string? freshGoogleSubject, CancellationToken ct);
    Task<Result<VerificationDelivery>> SendContactAsync(AuthorizedContact proof, CancellationToken ct);
    Task<Result<int>> ChangeContactAsync(AuthorizedContact proof, string code, Guid correlation, CancellationToken ct);
}
