using System.Globalization;
using System.Security.Cryptography;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Management;

internal sealed class UserAdministration(ManagementStore store, PasswordHasher hasher) : IUserAdministration
{
    public async Task<Result<ManagementPage<UserRow>>> ListAsync(ManagementFilter filter, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct);
        if (actor is null || filter.BranchId is int branch && !InBranch(actor, branch) ||
            actor.Role == Role.Manager && filter.Role.HasValue && filter.Role != Role.Staff)
            return Result<ManagementPage<UserRow>>.Fail(Forbidden);
        var search = Clean(filter.Search);
        var now = store.Now;
        var rows = db.Users.AsNoTracking().Where(x => (actor.Role == Role.Admin || x.Role == Role.Staff && x.BranchId == actor.BranchId) &&
            (filter.BranchId == null || x.BranchId == filter.BranchId) && (filter.Role == null || x.Role == filter.Role) &&
            (filter.Active == null || x.IsActive == filter.Active) &&
            (filter.Locked == null || (x.LockoutEnd != null && x.LockoutEnd > now) == filter.Locked) &&
            (search == "" || x.Username.Contains(search)));
        var ordered = filter.Sort switch
        {
            "name-desc" => rows.OrderByDescending(x => x.Username),
            "role" => rows.OrderBy(x => x.Role).ThenBy(x => x.Username),
            _ => rows.OrderBy(x => x.Username)
        };
        return Result<ManagementPage<UserRow>>.Ok(await PageAsync(Project(db, ordered.ThenBy(x => x.Id)), filter.Page,
            await ChoicesAsync(db, actor, ct), ct));
    }

    public async Task<Result<UserRow>> FindAsync(int id, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct);
        if (actor is null)
            return Result<UserRow>.Fail(Forbidden);
        var row = await Project(db, db.Users.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(ct);
        if (row is null)
            return Result<UserRow>.Fail(Missing);
        return actor.Role == Role.Admin || IsManaged(actor, row.Role, row.BranchId)
            ? Result<UserRow>.Ok(row) : Result<UserRow>.Fail(Forbidden);
    }

    public Task<Result<TemporaryCredential>> CreateAsync(UserInput input, Guid submission, Guid correlation, CancellationToken ct)
    {
        var username = Clean(input.Username).ToLowerInvariant();
        var name = Clean(input.FullName);
        if (submission == Guid.Empty || !ValidInput(username, name, input.BranchId))
            return store.RejectInvalidAsync<TemporaryCredential>("User.Created", null, correlation, ct);
        const string action = "User.Created";
        var requestHash = OtpCryptography.Hash(username, name, input.Role.ToString(), input.BranchId.ToString(CultureInfo.InvariantCulture));
        return store.ChangeAsync(action, null, correlation, false, IdentityKeys(LoginIdentifier.Parse(username)), null,
            async (db, actor, _) =>
            {
                if (!IsManaged(actor, input.Role, input.BranchId))
                    return Result<TemporaryCredential>.Fail(Forbidden);
                if (await ReceiptConflictAsync(db, actor, action, submission, requestHash, ct) is { } replay)
                    return Result<TemporaryCredential>.Fail(replay);
                await LockBranchesAsync(db, [input.BranchId], ct);
                if (!await ActiveBranchAsync(db, input.BranchId, ct))
                    return Result<TemporaryCredential>.Fail(Invalid);
                if (await UsernameTakenAsync(db, username, null, ct))
                    return Result<TemporaryCredential>.Fail(Duplicate);

                var password = NewPassword();
                var target = new User
                {
                    BranchId = input.BranchId, Username = username, FullName = name, Role = input.Role, IsActive = true,
                    PasswordHash = hasher.Hash(password), MustChangePassword = true, SecurityStamp = NewStamp(), CreatedAt = store.Now
                };
                db.Users.Add(target);
                await db.SaveChangesAsync(ct);
                var audit = store.Record(db, actor, action, target.Id, correlation, after: Snapshot(target));
                SetReceipt(audit, actor, action, submission, requestHash, target.Id);
                return Result<TemporaryCredential>.Ok(new(target.Id, password));
            }, ct);
    }

    public Task<Result<int>> EditAsync(int id, UserInput input, byte[] version, Guid correlation, CancellationToken ct)
    {
        var username = Clean(input.Username).ToLowerInvariant();
        var name = Clean(input.FullName);
        if (!ValidInput(username, name, input.BranchId))
            return store.RejectInvalidAsync<int>("User.Updated", id, correlation, ct);
        return store.ChangeAsync("User.Updated", id, correlation, false, IdentityKeys(LoginIdentifier.Parse(username)), id,
            async (db, actor, target) =>
            {
                if (ManageError(actor, target, version) is { } error)
                    return Result<int>.Fail(error);
                var user = target!;
                if (!IsManaged(actor, input.Role, input.BranchId))
                    return Result<int>.Fail(Forbidden);
                await LockBranchesAsync(db, [user.BranchId!.Value, input.BranchId], ct);
                if (user.BranchId != input.BranchId && !await ActiveBranchAsync(db, input.BranchId, ct))
                    return Result<int>.Fail(Invalid);
                if (await UsernameTakenAsync(db, username, id, ct))
                    return Result<int>.Fail(Duplicate);

                var before = Snapshot(user);
                if (user.Username != username || user.Role != input.Role || user.BranchId != input.BranchId)
                    user.SecurityStamp = NewStamp();
                user.Username = username;
                user.FullName = name;
                user.Role = input.Role;
                user.BranchId = input.BranchId;
                store.Record(db, actor, "User.Updated", id, correlation, before, Snapshot(user));
                return Result<int>.Ok(id);
            }, ct);
    }

    public Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct)
    {
        var action = active ? "User.Activated" : "User.Deactivated";
        return store.ChangeAsync(action, id, correlation, false, [], id, async (db, actor, target) =>
        {
            if (ManageError(actor, target, version) is { } error)
                return Result<int>.Fail(error);
            var user = target!;
            if (user.IsActive == active)
                return Result<int>.Ok(id);
            await LockBranchesAsync(db, [user.BranchId!.Value], ct);
            if (active && !await ActiveBranchAsync(db, user.BranchId.Value, ct))
                return Result<int>.Fail(Invalid);
            var before = Snapshot(user);
            user.IsActive = active;
            user.SecurityStamp = NewStamp();
            store.Record(db, actor, action, id, correlation, before, Snapshot(user));
            return Result<int>.Ok(id);
        }, ct);
    }

    public Task<Result<TemporaryCredential>> ResetAsync(int id, byte[] version, Guid submission, Guid correlation, CancellationToken ct)
    {
        if (submission == Guid.Empty)
            return store.RejectInvalidAsync<TemporaryCredential>("User.PasswordReset", id, correlation, ct);
        const string action = "User.PasswordReset";
        var requestHash = OtpCryptography.Hash(id.ToString(CultureInfo.InvariantCulture), Convert.ToHexString(version));
        return store.ChangeAsync(action, id, correlation, false, [], id, async (db, actor, target) =>
        {
            if (target is not null && IsManaged(actor, target.Role, target.BranchId) &&
                await ReceiptConflictAsync(db, actor, action, submission, requestHash, ct) is { } replay)
                return Result<TemporaryCredential>.Fail(replay);
            if (ManageError(actor, target, version) is { } error)
                return Result<TemporaryCredential>.Fail(error);
            var user = target!;
            var before = Snapshot(user);
            var password = NewPassword();
            user.PasswordHash = hasher.Hash(password);
            user.MustChangePassword = true;
            user.SecurityStamp = NewStamp();
            var audit = store.Record(db, actor, action, id, correlation, before, Snapshot(user));
            SetReceipt(audit, actor, action, submission, requestHash, id);
            return Result<TemporaryCredential>.Ok(new(id, password));
        }, ct);
    }

    public Task<Result<int>> UnlockAsync(int id, byte[] version, Guid correlation, CancellationToken ct) =>
        store.ChangeAsync("User.Unlocked", id, correlation, true, [], id, (db, actor, target) =>
        {
            if (target is null)
                return Task.FromResult(Result<int>.Fail(Missing));
            if (!SameVersion(target.RowVersion, version))
                return Task.FromResult(Result<int>.Fail(Conflict));
            var before = Snapshot(target);
            target.FailedLoginCount = 0;
            target.LockoutEnd = null;
            target.SecurityStamp = NewStamp();
            store.Record(db, actor, "User.Unlocked", id, correlation, before, Snapshot(target));
            return Task.FromResult(Result<int>.Ok(id));
        }, ct);

    private static IQueryable<UserRow> Project(AppDbContext db, IQueryable<User> users) =>
        users.Select(x => new UserRow(x.Id, x.BranchId,
            db.Branches.Where(b => b.Id == x.BranchId).Select(b => b.Name).FirstOrDefault(),
            x.Username, x.FullName, x.Role, x.IsActive, x.LockoutEnd, x.MustChangePassword, x.RowVersion));

    private static bool IsManaged(User actor, Role role, int? branchId) =>
        branchId is int branch && (actor.Role == Role.Admin && role is Role.Manager or Role.Staff ||
            actor.Role == Role.Manager && role == Role.Staff && actor.BranchId == branch);

    private static Error? ManageError(User actor, User? target, byte[] version) =>
        target is null ? Missing : target.Id == actor.Id || !IsManaged(actor, target.Role, target.BranchId) ? Forbidden :
        !SameVersion(target.RowVersion, version) ? Conflict : null;

    private static bool ValidInput(string username, string name, int branchId) =>
        branchId > 0 && ValidText(name, 100) && username.Length is >= 4 and <= 30 &&
        !username.StartsWith("customer_", StringComparison.Ordinal) &&
        username.All(x => x is >= 'a' and <= 'z' || char.IsAsciiDigit(x) || x is '.' or '_');

    private static Task<bool> ActiveBranchAsync(AppDbContext db, int id, CancellationToken ct) =>
        db.Branches.AnyAsync(x => x.Id == id && x.IsActive, ct);

    private static async Task<bool> UsernameTakenAsync(AppDbContext db, string username, int? except, CancellationToken ct)
    {
        var login = LoginIdentifier.Parse(username);
        return await db.Users.AnyAsync(x => (except == null || x.Id != except) && x.Username == username, ct) ||
            await db.Customers.AnyAsync(x => (login.Phone != null && x.PhoneNumber == login.Phone && x.PhoneVerifiedAt != null) ||
                (login.Email != null && x.Email == login.Email && x.EmailVerifiedAt != null), ct);
    }

    private static object Snapshot(User user) => new
    {
        user.Username, Role = user.Role.ToString(), user.BranchId, user.IsActive, user.FailedLoginCount,
        user.LockoutEnd, user.MustChangePassword
    };

    private static string NewPassword() => "Az9-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string ActorKey(User actor) => "U:" + actor.Id.ToString(CultureInfo.InvariantCulture);

    private static async Task<Error?> ReceiptConflictAsync(AppDbContext db, User actor, string operation, Guid submission,
        string requestHash, CancellationToken ct)
    {
        var key = ActorKey(actor);
        var request = submission.ToString("N");
        var recorded = await db.AuditLogs.Where(x => x.ActorKey == key && x.Operation == operation && x.RequestKey == request)
            .Select(x => x.RequestHash).SingleOrDefaultAsync(ct);
        return recorded is null ? null : recorded == requestHash ? Repeated :
            new Error("MANAGE_REQUEST_CONFLICT", "Mã yêu cầu đã được dùng cho nội dung khác. Hãy mở lại biểu mẫu.");
    }

    private static void SetReceipt(AuditLog audit, User actor, string operation, Guid submission, string hash, int id)
    {
        audit.ActorKey = ActorKey(actor);
        audit.Operation = operation;
        audit.RequestKey = submission.ToString("N");
        audit.RequestHash = hash;
        audit.ResultJson = System.Text.Json.JsonSerializer.Serialize(new { UserId = id });
    }
}
