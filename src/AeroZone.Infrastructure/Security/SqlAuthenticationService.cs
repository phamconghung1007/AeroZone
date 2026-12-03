using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Management;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Security;

internal sealed class SqlAuthenticationService(
    IDbContextFactory<AppDbContext> contexts, PasswordHasher hasher, IClock clock) : IAccountAuthentication
{
    // A valid cost-12 BCrypt hash for timing work when no local credential is eligible.
    private const string DummyHash = "$2a$12$R9h/cIPz0gi.URNNX3kh2OPST9/PgBkqquzi.Ss7KIUgO2t0jWMUW";
    private static readonly Error Invalid = new("AUTH_INVALID", "Thông tin đăng nhập không chính xác.");
    private static readonly Error Locked = new("AUTH_LOCKED", "Tài khoản đang tạm khóa. Vui lòng thử lại sau.");

    public async Task<Result<AccountSession>> LoginAsync(string identifier, string password, Guid correlation, CancellationToken cancellationToken)
    {
        var login = LoginIdentifier.Parse(identifier);
        var validInput = LoginIdentifier.IsSupportedPassword(password);
        return await RetryAsync(async () =>
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var candidates = await ResolveAsync(db, login, cancellationToken);
            var id = candidates.Length == 1 ? candidates[0] : (int?)null;
            var original = id is int userId
                ? await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
                : null;
            var eligible = original is { IsActive: true, PasswordHash: { } hash } && hasher.HasValidFormat(hash);
            var match = hasher.Verify(validInput ? password : "aerozone-timing-check", eligible ? original!.PasswordHash! : DummyHash);
            var verified = eligible && validInput && match;
            var replacement = verified && original!.LockoutEnd.GetValueOrDefault() <= clock.Now.DateTime &&
                hasher.NeedsRehash(original.PasswordHash!) ? hasher.Hash(password) : null;

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var readPolicy = !verified && eligible && validInput;
            if (readPolicy)
                await LockAsync(db, [SystemConfigurationLocks.Settings], cancellationToken, shared: true);
            var settings = readPolicy ? await db.SystemSettings.AsNoTracking()
                .Where(x => x.Key == "LoginMaxAttempts" || x.Key == "LoginLockoutMinutes")
                .ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken) : [];
            await LockAsync(db, IdentityKeys(login), cancellationToken);
            var currentIds = await ResolveAsync(db, login, cancellationToken);
            if (!candidates.SequenceEqual(currentIds))
                throw new ChangedAccountException();

            var user = await LockUserAsync(db, id, cancellationToken);
            if (user?.PasswordHash != original?.PasswordHash || user?.SecurityStamp != original?.SecurityStamp ||
                user?.IsActive != original?.IsActive)
                throw new ChangedAccountException();

            var now = clock.Now.DateTime;
            var session = user is null ? null : await ReadSessionAsync(db, user, cancellationToken);
            Error? error = Invalid;
            if (session is not null && eligible)
            {
                if (user!.LockoutEnd > now)
                    error = Locked;
                else if (verified)
                {
                    CompleteLogin(user!, now);
                    if (replacement is not null)
                        user!.PasswordHash = replacement;
                    error = null;
                }
                else if (validInput)
                {
                    var limit = ReadSetting(settings, "LoginMaxAttempts");
                    var minutes = ReadSetting(settings, "LoginLockoutMinutes");
                    if (limit is null || minutes is null)
                    {
                        Audit(db, "Authentication.PolicyUnavailable", AuditOutcome.Failed, correlation, now, user);
                        await db.SaveChangesAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                        return Result<AccountSession>.Fail(Invalid);
                    }
                    user!.FailedLoginCount = user.LockoutEnd is not null ? 1 : Math.Min(user.FailedLoginCount, limit.Value - 1) + 1;
                    user.LockoutEnd = null;
                    if (user.FailedLoginCount >= limit)
                    {
                        user.LockoutEnd = now.AddMinutes(minutes.Value);
                        user.SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                        error = Locked;
                        Audit(db, "Authentication.Lockout", AuditOutcome.Denied, correlation, now, user);
                    }
                }
            }
            Audit(db, candidates.Length > 1 ? "Authentication.Ambiguous" :
                error is null ? "Authentication.Login" : "Authentication.LoginFailed",
                error is null ? AuditOutcome.Succeeded : AuditOutcome.Denied, correlation, now, user);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return error is null ? Result<AccountSession>.Ok(session!) : Result<AccountSession>.Fail(error);
        }, cancellationToken);
    }

    public Task<Result<AccountSession>> LoginWithGoogleAsync(string subject, Guid correlation, CancellationToken cancellationToken) =>
        RetryAsync(async () =>
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            ExternalLogin? link = null;
            if (!string.IsNullOrEmpty(subject) && subject.Length <= 255 && subject == subject.TrimEnd() && !subject.Any(char.IsControl))
            {
                await LockAsync(db, [IdentityKey("Google", subject)], cancellationToken);
                link = await db.ExternalLogins.SingleOrDefaultAsync(x => x.Provider == ExternalLoginProvider.Google &&
                    x.ProviderSubject == subject, cancellationToken);
                if (link is not null && !string.Equals(link.ProviderSubject, subject, StringComparison.Ordinal))
                    link = null;
            }

            var user = await LockUserAsync(db, link?.UserId, cancellationToken);
            var now = clock.Now.DateTime;
            var session = user is { Role: Role.Customer } && user.LockoutEnd.GetValueOrDefault() <= now
                ? await ReadSessionAsync(db, user, cancellationToken) : null;
            if (session is not null)
            {
                CompleteLogin(user!, now);
                link!.LastLoginAt = now;
            }
            Audit(db, session is null ? "Authentication.GoogleFailed" : "Authentication.GoogleLogin",
                session is null ? AuditOutcome.Denied : AuditOutcome.Succeeded, correlation, now, user);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return session is null ? Result<AccountSession>.Fail(Invalid) : Result<AccountSession>.Ok(session);
        }, cancellationToken);

    public async Task<AccountSession?> FindSessionAsync(int userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, cancellationToken);
        return user is null || user.LockoutEnd > clock.Now.DateTime ? null : await ReadSessionAsync(db, user, cancellationToken);
    }

    public async Task RecordLogoutAsync(CurrentUserIdentity identity, Guid correlation, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, cancellationToken);
        Audit(db, "Authentication.Logout", AuditOutcome.Succeeded, correlation, clock.Now.DateTime, user);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordGoogleFailureAsync(Guid correlation, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        Audit(db, "Authentication.GoogleFailed", AuditOutcome.Denied, correlation, clock.Now.DateTime);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<int[]> ResolveAsync(AppDbContext db, LoginIdentifier id, CancellationToken cancellationToken)
    {
        var users = db.Users.Where(x => id.Username != null && x.Username == id.Username).Select(x => x.Id);
        var contacts = from customer in db.Customers
                       join user in db.Users on customer.UserId equals user.Id
                       where user.Role == Role.Customer && customer.IsActive && !customer.IsWalkIn &&
                             ((id.Email != null && customer.EmailVerifiedAt != null && customer.Email == id.Email) ||
                              (id.Phone != null && customer.PhoneVerifiedAt != null && customer.PhoneNumber == id.Phone))
                       select user.Id;
        return await users.Union(contacts).OrderBy(x => x).Take(2).ToArrayAsync(cancellationToken);
    }

    internal static async Task<AccountSession?> ReadSessionAsync(AppDbContext db, User user, CancellationToken cancellationToken)
    {
        if (!user.IsActive || string.IsNullOrWhiteSpace(user.SecurityStamp))
            return null;
        int? customer = null;
        if (user.Role == Role.Customer)
        {
            customer = await db.Customers.AsNoTracking()
                .Where(x => x.UserId == user.Id && x.IsActive && !x.IsWalkIn &&
                    (x.EmailVerifiedAt != null || x.PhoneVerifiedAt != null))
                .Select(x => (int?)x.Id).SingleOrDefaultAsync(cancellationToken);
            if (customer is null)
                return null;
        }
        return new AccountSession(new CurrentUserIdentity(user.Id, user.Username, user.Role, user.BranchId, customer),
            user.SecurityStamp, user.MustChangePassword);
    }

    internal static async Task<User?> LockUserAsync(AppDbContext db, int? id, CancellationToken cancellationToken)
    {
        if (id is not int userId)
            return null;
        await LockAsync(db, [$"AeroZone:User:{userId.ToString(CultureInfo.InvariantCulture)}"], cancellationToken);
        return await db.Users.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken);
    }

    internal static IEnumerable<string> IdentityKeys(LoginIdentifier id)
    {
        if (id.Username is not null) yield return IdentityKey("Username", id.Username);
        if (id.Email is not null) yield return IdentityKey("Email", id.Email);
        if (id.Phone is not null) yield return IdentityKey("Phone", id.Phone);
    }

    internal static string IdentityKey(string kind, string value) =>
        $"AeroZone:Identity:{kind}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}";

    internal static async Task LockAsync(AppDbContext db, IEnumerable<string> keys, CancellationToken cancellationToken,
        bool shared = false)
    {
        var mode = shared ? "Shared" : "Exclusive";
        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = {key}, @LockMode = {mode},
                    @LockOwner = 'Transaction', @LockTimeout = 3000;
                IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
                """, cancellationToken);
        }
    }

    internal static async Task<T> RetryAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await action(); }
            catch (Exception error) when (attempt < 3 && (error is ChangedAccountException or DbUpdateConcurrencyException ||
                error is SqlException { Number: 1205 or 51020 } || error.InnerException is SqlException { Number: 1205 }))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), cancellationToken);
            }
        }
    }

    private static int? ReadSetting(Dictionary<string, string> settings, string key) =>
        settings.TryGetValue(key, out var raw) && SystemSettingRules.All.Single(x => x.Key == key).TryParse(raw, out var value)
            ? (int)value : null;

    private static void CompleteLogin(User user, DateTime now)
    {
        user.LastLoginAt = now;
        user.LockoutEnd = null;
        user.FailedLoginCount = 0;
    }

    internal static AuditLog Audit(AppDbContext db, string action, AuditOutcome outcome, Guid correlation, DateTime now, User? user = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user?.Id, Username = user is null ? "Guest" : "AuthenticatedAccount",
            ActorRole = outcome == AuditOutcome.Succeeded ? user?.Role.ToString() ?? "Guest" : "Guest",
            ActorBranchId = outcome == AuditOutcome.Succeeded ? user?.BranchId : null,
            Action = action, Outcome = outcome, EntityType = "User",
            EntityId = user?.Id.ToString(CultureInfo.InvariantCulture),
            CorrelationId = correlation.ToString("N"), CreatedAt = now
        }).Entity;

    private sealed class ChangedAccountException : Exception;
}
