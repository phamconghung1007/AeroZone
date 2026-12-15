using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Security;

internal sealed class SqlAccountLifecycle(IDbContextFactory<AppDbContext> contexts, PasswordHasher hasher,
    SqlVerificationService verification, IClock clock) : IAccountLifecycle
{
    private static readonly Error Denied = new("ACCOUNT_DENIED", "Không thể thực hiện yêu cầu. Vui lòng thử lại hoặc liên hệ hỗ trợ.");
    private static readonly Error InvalidPassword = new("PASSWORD_POLICY",
        "Mật khẩu cần ít nhất 8 ký tự, có chữ và số, tối đa 72 byte và phải khớp với xác nhận.");

    public async Task<bool> HasGoogleOwnerAsync(string subject, CancellationToken ct, int? owner = null)
    {
        if (!GoogleRegistration.ValidSubject(subject))
            return false;
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await Google(db).AnyAsync(x => x.ProviderSubject == subject && (owner == null || x.UserId == owner), ct);
    }

    public Task<Result<int>> RegisterAsync(string fullName, string password, string confirmation, VerificationScope? scope,
        string code, GoogleRegistration? google, Guid correlation, CancellationToken ct)
    {
        fullName = fullName.Trim();
        if (fullName.Length is < 1 or > 100 || fullName.Any(char.IsControl) ||
            (google is not null && !GoogleRegistration.ValidSubject(google.Subject)) ||
            (scope is not null && (scope.Purpose != VerificationPurpose.Register || scope.UserId != null)))
            return Task.FromResult(Result<int>.Fail(Denied));
        if ((google is null || password.Length != 0 || confirmation.Length != 0) &&
            !NewPasswordPolicy.Accepts(password, confirmation))
            return Task.FromResult(Result<int>.Fail(InvalidPassword));
        var identity = LoginIdentifier.Parse(scope?.Destination ?? google?.TrustedEmail ?? "");
        if ((identity.Email is null && identity.Phone is null) ||
            (scope is null && (identity.Email is null || identity.Email != google?.TrustedEmail)))
            return Task.FromResult(Result<int>.Fail(Denied));
        var username = "customer_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
        if (password.Length > 0 && !NewPasswordPolicy.Accepts(password, confirmation, username))
            return Task.FromResult(Result<int>.Fail(InvalidPassword));
        var hash = password.Length == 0 ? null : hasher.Hash(password);
        var keys = IdentityKeys(identity).Append(IdentityKey("Username", username)).Concat(GoogleKeys(google?.Subject));
        return scope is null
            ? ExecuteAsync(null, keys, CreateAsync, ct, SystemConfigurationLocks.Tiers)
            : verification.ConsumeAsync(scope, code, keys, CreateAsync, ct, SystemConfigurationLocks.Tiers);

        async Task<Result<int>> CreateAsync(AppDbContext db, User? _, DateTime now, CancellationToken token)
        {
            if (await ContactTakenAsync(db, identity, null, token) ||
                await db.Users.AnyAsync(x => x.Username == username, token) ||
                google is not null && await Google(db).AnyAsync(x => x.ProviderSubject == google.Subject, token))
                return Result<int>.Fail(Denied);
            var bronze = await db.MembershipTiers.Where(x => x.MinPoints == 0)
                .Select(x => (int?)x.Id).SingleOrDefaultAsync(token);
            if (bronze is null)
                return Result<int>.Fail(Denied);
            var user = new User
            {
                Username = username, FullName = fullName, Role = Role.Customer, IsActive = true,
                PasswordHash = hash, SecurityStamp = NewStamp(), CreatedAt = now
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(token);
            db.Customers.Add(new Customer
            {
                UserId = user.Id, FullName = fullName, MembershipTierId = bronze.Value, IsActive = true, CreatedAt = now,
                Email = identity.Email, PhoneNumber = identity.Phone,
                EmailVerifiedAt = identity.Email is not null ? now : null,
                PhoneVerifiedAt = identity.Phone is not null ? now : null
            });
            if (google is not null)
                db.ExternalLogins.Add(new ExternalLogin
                {
                    UserId = user.Id, Provider = ExternalLoginProvider.Google, ProviderSubject = google.Subject, CreatedAt = now
                });
            Audit(db, "Authentication.Register", AuditOutcome.Succeeded, correlation, now, user);
            return Result<int>.Ok(user.Id);
        }
    }

    public async Task<AccountOwner?> FindRecoveryOwnerAsync(VerificationScope scope, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var ids = await (from customer in RecoveryContacts(db, scope)
                         join user in db.Users on customer.UserId equals user.Id
                         where user.Role == Role.Customer && user.IsActive
                         select new AccountOwner(user.Id, user.SecurityStamp)).Take(2).ToArrayAsync(ct);
        return ids.Length == 1 ? ids[0] : null;
    }

    public Task<Result<int>> ResetAsync(AccountOwner owner, VerificationScope scope, string code, string password, string confirmation,
        Guid correlation, CancellationToken ct)
    {
        if (scope.UserId != owner.Id || scope.Purpose != VerificationPurpose.ResetPassword)
            return Task.FromResult(Result<int>.Fail(SqlVerificationService.Invalid));
        if (!NewPasswordPolicy.Accepts(password, confirmation))
            return Task.FromResult(Result<int>.Fail(InvalidPassword));
        var hash = hasher.Hash(password);
        return verification.ConsumeAsync(scope, code, [], async (db, user, now, token) =>
        {
            if (user is not { IsActive: true, Role: Role.Customer } || user.SecurityStamp != owner.SecurityStamp ||
                !NewPasswordPolicy.Accepts(password, confirmation, user.Username) ||
                !await RecoveryContacts(db, scope).AnyAsync(x => x.UserId == user.Id, token))
                return Result<int>.Fail(SqlVerificationService.Invalid);
            return SetPassword(db, user, hash, "Authentication.PasswordReset", correlation, now);
        }, ct);
    }

    public async Task<AccountMethods?> MethodsAsync(AccountOwner owner, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner.Id, ct);
        if (!Current(user, owner, verification.Now) || user.Role != Role.Customer ||
            await ReadSessionAsync(db, user, ct) is null)
            return null;
        return new(UsablePassword(user), await Google(db).AnyAsync(x => x.UserId == owner.Id, ct));
    }

    public async Task<bool> ReauthenticateAsync(AccountOwner owner, string password, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == owner.Id, ct);
        return Current(user, owner, verification.Now) && UsablePassword(user) &&
            LoginIdentifier.IsSupportedPassword(password) && hasher.Verify(password, user.PasswordHash!);
    }

    public async Task<Result<int>> ChangePasswordAsync(AccountOwner owner, string current, string password,
        string confirmation, string? freshGoogleSubject, Guid correlation, CancellationToken ct)
    {
        if (!NewPasswordPolicy.Accepts(password, confirmation))
            return Result<int>.Fail(InvalidPassword);
        var google = GoogleRegistration.ValidSubject(freshGoogleSubject);
        if (!google && !await ReauthenticateAsync(owner, current, ct))
            return Result<int>.Fail(Denied);
        var hash = hasher.Hash(password);
        return await ExecuteAsync(owner.Id, GoogleKeys(freshGoogleSubject), async (db, user, now, token) =>
        {
            if (!Current(user, owner, now) || !NewPasswordPolicy.Accepts(password, confirmation, user.Username))
                return Result<int>.Fail(Denied);
            if (google && (user.Role != Role.Customer || user.PasswordHash is not null ||
                !await Google(db).AnyAsync(x => x.UserId == user.Id && x.ProviderSubject == freshGoogleSubject, token)))
                return Result<int>.Fail(Denied);
            return SetPassword(db, user, hash, "Authentication.PasswordChanged", correlation, now);
        }, ct);
    }

    // The Web callback supplies the owner stamp from protected state after local and Google reauthentication.
    public async Task<Result<int>> ChangeGoogleAsync(AccountOwner owner, GoogleAccountOperation operation, string freshSubject,
        Guid correlation, CancellationToken ct)
    {
        if (!GoogleRegistration.ValidSubject(freshSubject) || operation is not (GoogleAccountOperation.Link or GoogleAccountOperation.Unlink))
            return Result<int>.Fail(Denied);
        IEnumerable<string> keys = GoogleKeys(freshSubject);
        if (operation == GoogleAccountOperation.Unlink)
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            var username = await db.Users.Where(x => x.Id == owner.Id).Select(x => x.Username).SingleOrDefaultAsync(ct);
            if (username is null)
                return Result<int>.Fail(Denied);
            keys = keys.Concat(IdentityKeys(LoginIdentifier.Parse(username)));
        }
        return await ExecuteAsync(owner.Id, keys, async (db, user, now, token) =>
        {
            if (!Current(user, owner, now) || user.Role != Role.Customer || user.MustChangePassword || !UsablePassword(user) ||
                await ReadSessionAsync(db, user, token) is null)
                return Result<int>.Fail(Denied);
            var existing = await Google(db).SingleOrDefaultAsync(x => x.UserId == user.Id, token);
            if (operation == GoogleAccountOperation.Link)
            {
                if (existing is not null || await Google(db).AnyAsync(x => x.ProviderSubject == freshSubject, token))
                    return Result<int>.Fail(Denied);
                db.ExternalLogins.Add(new ExternalLogin
                {
                    UserId = user.Id, Provider = ExternalLoginProvider.Google, ProviderSubject = freshSubject, CreatedAt = now
                });
            }
            else
            {
                if (existing is null || existing.ProviderSubject != freshSubject ||
                    LoginIdentifier.Parse(user.Username).Username is null ||
                    await db.Customers.AnyAsync(x => (x.UserId == null || x.UserId != user.Id) && x.IsActive &&
                        (x.EmailVerifiedAt != null && x.Email == user.Username || x.PhoneVerifiedAt != null && x.PhoneNumber == user.Username), token))
                    return Result<int>.Fail(Denied);
                db.ExternalLogins.Remove(existing);
            }
            user.SecurityStamp = NewStamp();
            Audit(db, operation == GoogleAccountOperation.Link ? "Authentication.GoogleLinked" : "Authentication.GoogleUnlinked",
                AuditOutcome.Succeeded, correlation, now, user);
            return Result<int>.Ok(user.Id);
        }, ct);
    }

    public async Task<Result<int>> ChangeContactAsync(AccountOwner owner, VerificationScope scope, string current,
        string? freshGoogleSubject, string code, Guid correlation, CancellationToken ct)
    {
        var google = GoogleRegistration.ValidSubject(freshGoogleSubject);
        if (!ContactScope(owner, scope) ||
            !google && !await ReauthenticateAsync(owner, current, ct))
            return Result<int>.Fail(Denied);
        return await CommitContactAsync(owner, scope, freshGoogleSubject, code, correlation, null, ct);
    }

    public async Task<Result<AuthorizedContact>> PrepareContactAsync(AccountOwner owner, int customerId, byte[] version,
        VerificationChannel channel, string destination, string flow, string password, string? freshGoogleSubject, CancellationToken ct)
    {
        var methods = await MethodsAsync(owner, ct);
        if (methods is null)
            return Result<AuthorizedContact>.Fail(Denied);
        var google = !methods.Value.LocalPassword && GoogleRegistration.ValidSubject(freshGoogleSubject);
        if (google ? !await HasGoogleOwnerAsync(freshGoogleSubject!, ct, owner.Id) :
            !await ReauthenticateAsync(owner, password, ct))
            return Result<AuthorizedContact>.Fail(Denied);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = await db.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == customerId &&
            x.UserId == owner.Id && x.IsActive && !x.IsWalkIn, ct);
        if (row is null || !ManagementStore.SameVersion(row.RowVersion, version))
            return Result<AuthorizedContact>.Fail(ManagementStore.Conflict);
        var login = LoginIdentifier.Parse(destination);
        var normalized = channel == VerificationChannel.Email ? login.Email : login.Phone;
        if (!Enum.IsDefined(channel) || normalized is null)
            return Result<AuthorizedContact>.Fail(ManagementStore.Invalid);
        var purpose = channel == VerificationChannel.Email
            ? row.Email == normalized ? VerificationPurpose.VerifyEmail : VerificationPurpose.ChangeEmail
            : row.PhoneNumber == normalized ? VerificationPurpose.VerifyPhone : VerificationPurpose.ChangePhone;
        var operation = OtpCryptography.Hash(customerId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToHexString(version), NewStamp());
        var scope = new VerificationScope(owner.Id, normalized, channel, purpose, flow, operation, owner.SecurityStamp);
        return Result<AuthorizedContact>.Ok(new(owner, customerId, version, scope, google ? freshGoogleSubject : null,
            clock.Now.AddMinutes(20)));
    }

    public async Task<Result<VerificationDelivery>> SendContactAsync(AuthorizedContact proof, CancellationToken ct)
    {
        if (!IsLive(proof))
            return Result<VerificationDelivery>.Fail(Denied);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var row = await db.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == proof.CustomerId &&
            x.UserId == proof.Owner.Id && x.IsActive && !x.IsWalkIn, ct);
        if (row is null || !ManagementStore.SameVersion(row.RowVersion, proof.Version))
            return Result<VerificationDelivery>.Fail(ManagementStore.Conflict);
        return await verification.SendAsync(proof.Scope, ct);
    }

    public Task<Result<int>> ChangeContactAsync(AuthorizedContact proof, string code, Guid correlation, CancellationToken ct) =>
        !IsLive(proof) ? Task.FromResult(Result<int>.Fail(Denied)) :
            CommitContactAsync(proof.Owner, proof.Scope, proof.GoogleSubject, code, correlation, proof, ct);

    private bool IsLive(AuthorizedContact proof) => proof.ExpiresAt > clock.Now && ContactScope(proof.Owner, proof.Scope);

    private async Task<Result<int>> CommitContactAsync(AccountOwner owner, VerificationScope scope, string? freshGoogleSubject,
        string code, Guid correlation, AuthorizedContact? proof, CancellationToken ct)
    {
        var google = GoogleRegistration.ValidSubject(freshGoogleSubject);
        var login = LoginIdentifier.Parse(scope.Destination);
        return await verification.ConsumeAsync(scope, code, IdentityKeys(login).Concat(GoogleKeys(freshGoogleSubject)),
            async (db, user, now, token) =>
            {
                if (!Current(user, owner, now) || user.Role != Role.Customer || user.MustChangePassword ||
                    google && !await Google(db).AnyAsync(x => x.UserId == owner.Id && x.ProviderSubject == freshGoogleSubject, token))
                    return Result<int>.Fail(Denied);
                var id = await db.Customers.Where(x => x.UserId == owner.Id).Select(x => (int?)x.Id).SingleOrDefaultAsync(token);
                if (id is null || proof is not null && id != proof.CustomerId)
                    return Result<int>.Fail(Denied);
                await LockAsync(db, [$"AeroZone:Customer:{id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"], token);
                var customer = await db.Customers.SingleOrDefaultAsync(x => x.Id == id && x.UserId == owner.Id && x.IsActive && !x.IsWalkIn, token);
                if (customer is null || await ContactTakenAsync(db, login, customer.Id, token))
                    return Result<int>.Fail(Denied);
                if (proof is not null && (!IsLive(proof) || !ManagementStore.SameVersion(customer.RowVersion, proof.Version)))
                    return Result<int>.Fail(ManagementStore.Conflict);
                if (scope.Purpose == VerificationPurpose.VerifyEmail && customer.Email != scope.Destination ||
                    scope.Purpose == VerificationPurpose.VerifyPhone && customer.PhoneNumber != scope.Destination)
                    return Result<int>.Fail(Denied);
                var isEmail = scope.Channel == VerificationChannel.Email;
                var priorContact = isEmail ? customer.Email : customer.PhoneNumber;
                var priorVerified = isEmail ? customer.EmailVerifiedAt != null : customer.PhoneVerifiedAt != null;
                if (isEmail)
                {
                    customer.Email = scope.Destination;
                    customer.EmailVerifiedAt = now;
                }
                else
                {
                    customer.PhoneNumber = scope.Destination;
                    customer.PhoneVerifiedAt = now;
                }
                user.SecurityStamp = NewStamp();
                var entry = Audit(db, "Authentication.ContactVerified", AuditOutcome.Succeeded, correlation, now, user);
                entry.EntityType = "Customer";
                entry.EntityId = customer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                entry.OldValues = System.Text.Json.JsonSerializer.Serialize(new { Channel = scope.Channel.ToString(),
                    Present = priorContact is not null, Verified = priorVerified });
                entry.NewValues = System.Text.Json.JsonSerializer.Serialize(new { Channel = scope.Channel.ToString(),
                    Present = true, Verified = true, Replaced = priorContact != scope.Destination });
                return Result<int>.Ok(user.Id);
            }, ct);
    }

    public async Task<Result<VerificationDelivery>> SendContactAsync(AccountOwner owner, VerificationScope scope, string current,
        string? freshGoogleSubject, CancellationToken ct)
    {
        if (!ContactScope(owner, scope) || await MethodsAsync(owner, ct) is null)
            return Result<VerificationDelivery>.Fail(Denied);
        if (GoogleRegistration.ValidSubject(freshGoogleSubject))
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            if (!await Google(db).AnyAsync(x => x.UserId == owner.Id && x.ProviderSubject == freshGoogleSubject, ct))
                return Result<VerificationDelivery>.Fail(Denied);
        }
        else if (!await ReauthenticateAsync(owner, current, ct))
            return Result<VerificationDelivery>.Fail(Denied);
        return await verification.SendAsync(scope, ct);
    }

    private static bool ContactScope(AccountOwner owner, VerificationScope scope) =>
        scope.UserId == owner.Id && scope.OwnerStamp == owner.SecurityStamp &&
        scope.Purpose is VerificationPurpose.VerifyEmail or VerificationPurpose.VerifyPhone or
            VerificationPurpose.ChangeEmail or VerificationPurpose.ChangePhone;

    private Task<Result<int>> ExecuteAsync(int? id, IEnumerable<string> keys,
        Func<AppDbContext, User?, DateTime, CancellationToken, Task<Result<int>>> mutate, CancellationToken ct,
        string? sharedConfiguration = null) =>
        RetryAsync(async () =>
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (sharedConfiguration is not null)
                await LockAsync(db, [sharedConfiguration], ct, shared: true);
            await LockAsync(db, keys, ct);
            var user = await LockUserAsync(db, id, ct);
            var result = await mutate(db, user, verification.Now, ct);
            if (result.IsSuccess)
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            return result;
        }, ct);

    private static IQueryable<ExternalLogin> Google(AppDbContext db) =>
        db.ExternalLogins.Where(x => x.Provider == ExternalLoginProvider.Google);

    private static IEnumerable<string> GoogleKeys(string? subject) =>
        subject is null ? [] : [IdentityKey("Google", subject)];

    private static bool Current([NotNullWhen(true)] User? user, AccountOwner owner, DateTime now) =>
        user is { IsActive: true } && user.SecurityStamp == owner.SecurityStamp && user.LockoutEnd.GetValueOrDefault() <= now;

    private bool UsablePassword(User user) => user.PasswordHash is { } hash && hasher.HasValidFormat(hash);

    private static IQueryable<Customer> RecoveryContacts(AppDbContext db, VerificationScope scope) =>
        db.Customers.Where(x => x.IsActive && !x.IsWalkIn &&
            (scope.Channel == VerificationChannel.Email
                ? x.EmailVerifiedAt != null && x.Email == scope.Destination
                : x.PhoneVerifiedAt != null && x.PhoneNumber == scope.Destination));

    internal static async Task<bool> ContactTakenAsync(AppDbContext db, LoginIdentifier identity, int? ownCustomer, CancellationToken ct)
    {
        var phoneInternational = identity.Phone is { } phone ? "84" + phone[1..] : null;
        var phonePlus = phoneInternational is null ? null : "+" + phoneInternational;
        return await db.Customers.AnyAsync(x => (ownCustomer == null || x.Id != ownCustomer) &&
                (identity.Email != null && x.Email == identity.Email || identity.Phone != null && x.PhoneNumber == identity.Phone), ct) ||
            await db.Users.AnyAsync(x => x.Username == identity.Email || x.Username == identity.Phone ||
                x.Username == phoneInternational || x.Username == phonePlus, ct);
    }

    internal static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static Result<int> SetPassword(AppDbContext db, User user, string hash, string action, Guid correlation, DateTime now)
    {
        user.PasswordHash = hash;
        user.MustChangePassword = false;
        user.SecurityStamp = NewStamp();
        Audit(db, action, AuditOutcome.Succeeded, correlation, now, user);
        return Result<int>.Ok(user.Id);
    }
}
