using System.Globalization;
using System.Security.Cryptography;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Management;

internal sealed class CustomerAdministration(ManagementStore store, ICurrentUser current, ExactPhoneSelectionProofs selectionProofs)
    : ICustomerOperations, ICustomerProfile
{
    internal const string ExactPhoneLookupAction = "Customer.ExactPhoneLookup";
    private static readonly Error Protected = new("CUSTOMER_PROTECTED", "Liên hệ của khách có tài khoản chỉ đổi được qua xác thực của chủ hồ sơ.");
    private static readonly Error WalkIn = new("CUSTOMER_WALK_IN", "Hồ sơ khách lẻ được cố định.");
    private static readonly Error Open = new("CUSTOMER_OPEN", "Hồ sơ còn đơn hoặc nghĩa vụ hoàn tiền đang mở.");
    private static readonly Error Limits = new("CUSTOMER_LOOKUP_LIMIT", "Đã hết lượt tra cứu trong phút này. Hãy thử lại sau.");

    public async Task<Result<CustomerList>> ListAsync(CustomerFilter filter, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct, Role.Staff);
        if (actor is null)
            return Result<CustomerList>.Fail(Forbidden);
        var search = Clean(filter.Search);
        var phone = LoginIdentifier.Parse(search).Phone ?? search;
        var source = Scoped(db, actor).Where(x => (filter.Active == null || x.IsActive == filter.Active) &&
            (filter.TierId == null || x.MembershipTierId == filter.TierId) &&
            (search == "" || x.FullName.Contains(search) || x.PhoneNumber != null && x.PhoneNumber.Contains(phone)));
        var ordered = filter.Descending ? source.OrderByDescending(x => x.FullName) : source.OrderBy(x => x.FullName);
        var page = await PageAsync(Project(db, ordered.ThenBy(x => x.Id)), filter.Page, await ChoicesAsync(db, actor, ct), ct);
        var tiers = await db.MembershipTiers.AsNoTracking().OrderBy(x => x.MinPoints)
            .Select(x => new CustomerTierChoice(x.Id, x.Name)).ToArrayAsync(ct);
        return Result<CustomerList>.Ok(new(page, tiers));
    }

    public async Task<Result<CustomerRow>> FindAsync(int id, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct, Role.Staff);
        if (actor is null)
            return Result<CustomerRow>.Fail(Forbidden);
        var row = await Project(db, Scoped(db, actor).Where(x => x.Id == id)).SingleOrDefaultAsync(ct);
        if (row is not null)
            return Result<CustomerRow>.Ok(row);
        return Result<CustomerRow>.Fail(actor.Role == Role.Admin ? Missing : Forbidden);
    }

    public async Task<Result<IReadOnlyList<BookingCustomerChoice>>> SearchForBookingAsync(string? query, CancellationToken ct)
    {
        var search = Clean(query);
        if (!ValidText(search, 100) || search.Length < 2)
            return Result<IReadOnlyList<BookingCustomerChoice>>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct, Role.Staff);
        if (actor is null || actor.Role != Role.Admin && actor.BranchId is null)
            return Result<IReadOnlyList<BookingCustomerChoice>>.Fail(Forbidden);
        var phone = LoginIdentifier.Parse(search).Phone ?? search;
        var matches = await Scoped(db, actor).AsNoTracking()
            .Where(x => x.IsActive && !x.IsWalkIn &&
                (x.FullName.Contains(search) || x.PhoneNumber != null && x.PhoneNumber.Contains(phone)))
            .OrderBy(x => x.FullName).ThenBy(x => x.Id).Take(10)
            .Select(x => new BookingCustomerChoice(x.Id, x.FullName, x.PhoneNumber)).ToArrayAsync(ct);
        return Result<IReadOnlyList<BookingCustomerChoice>>.Ok(matches);
    }

    public async Task<Result<CustomerLookup>> LookupAsync(string? phone, Guid correlation, CancellationToken ct)
    {
        const string action = ExactPhoneLookupAction;
        if (LoginIdentifier.Parse(phone).Phone is not { } normalized)
            return await store.RejectInvalidAsync<CustomerLookup>(action, null, correlation, ct);
        var reservation = selectionProofs.Begin(current.SessionBinding);
        ExactPhoneSelectionProofs.Match? proof = null;
        var lookup = await store.ChangeAsync(action, null, correlation, false, [], null, async (db, actor, _) =>
        {
            var start = store.Now.AddMinutes(-1);
            if (await db.AuditLogs.CountAsync(x => x.Action == action && x.UserId == actor.Id && x.CreatedAt > start, ct) >= 10)
                return Result<CustomerLookup>.Fail(Limits);
            var match = await (from customer in db.Customers
                               join tier in db.MembershipTiers on customer.MembershipTierId equals tier.Id
                               where customer.PhoneNumber == normalized && !customer.IsWalkIn
                               select new { customer.Id, customer.FullName, customer.IsActive, tier.Name }).SingleOrDefaultAsync(ct);
            if (match is null)
                return Result<CustomerLookup>.Fail(Missing);
            proof = match.IsActive
                ? new(actor.Id, actor.Role, actor.BranchId, actor.SecurityStamp, match.Id, normalized)
                : null;
            store.Record(db, actor, action, match.Id, correlation);
            var masked = string.Join(' ', match.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(name => StringInfo.GetNextTextElement(name) + "…"));
            return Result<CustomerLookup>.Ok(new(match.Id, masked, match.IsActive, match.Name));
        }, ct, additionalRole: Role.Staff);
        return lookup.Data is { } customer && proof is not null && reservation is not null &&
            selectionProofs.Issue(reservation, proof, store.Instant) is { } token
            ? Result<CustomerLookup>.Ok(customer with { BookingSelectionProof = token }) : lookup;
    }

    public Task<Result<int>> SaveAsync(int? id, CounterCustomerInput input, byte[]? version, Guid correlation, CancellationToken ct)
    {
        var action = id is null ? "Customer.Created" : "Customer.Updated";
        var name = Clean(input.Name);
        var email = LoginIdentifier.Parse(input.Email).Email;
        var phone = LoginIdentifier.Parse(input.Phone).Phone;
        if (!ValidText(name, 100) || (!string.IsNullOrWhiteSpace(input.Email) && email is null) ||
            (!string.IsNullOrWhiteSpace(input.Phone) && phone is null))
            return store.RejectInvalidAsync<int>(action, id, correlation, ct);
        var contacts = new LoginIdentifier(null, email, phone);
        return store.ChangeAsync(action, id, correlation, false, IdentityKeys(contacts), null, async (db, actor, _) =>
        {
            Customer row;
            object? before = null;
            if (id is int customerId)
            {
                await LockAsync(db, [Resource("Customer", customerId)], ct);
                var candidate = await Scoped(db, actor).SingleOrDefaultAsync(x => x.Id == customerId, ct);
                if (candidate is null)
                    return Result<int>.Fail(actor.Role == Role.Admin ? Missing : Forbidden);
                row = candidate;
                if (row.IsWalkIn)
                    return Result<int>.Fail(WalkIn);
                if (!row.IsActive || !SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (input.OriginBranchId is not null && input.OriginBranchId != row.OriginBranchId)
                    return Result<int>.Fail(Forbidden);
                if (row.UserId is not null && (input.ContactFieldsPresent || input.Email is not null || input.Phone is not null))
                    return Result<int>.Fail(Protected);
                before = Snapshot(row);
            }
            else
            {
                var branch = actor.Role == Role.Admin ? input.OriginBranchId : actor.BranchId;
                if (actor.Role != Role.Admin && (branch is null || input.OriginBranchId is not null && input.OriginBranchId != branch))
                    return Result<int>.Fail(Forbidden);
                if (branch is int branchId)
                {
                    await LockBranchesAsync(db, [branchId], ct);
                    if (!await db.Branches.AnyAsync(x => x.Id == branchId && x.IsActive, ct))
                        return Result<int>.Fail(Invalid);
                }
                var rootId = await db.MembershipTiers.Where(x => x.MinPoints == 0).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
                if (rootId is null)
                    return Result<int>.Fail(Invalid);
                row = new Customer
                {
                    OriginBranchId = branch, CreatedByUserId = actor.Id, CreatedAt = store.Now,
                    MembershipTierId = rootId.Value, IsActive = true
                };
                db.Customers.Add(row);
            }

            if (row.UserId is null)
            {
                if (email is null && phone is null)
                    return Result<int>.Fail(Invalid);
                if (await SqlAccountLifecycle.ContactTakenAsync(db, contacts, id, ct))
                    return Result<int>.Fail(Duplicate);
                if (row.Email != email)
                    row.EmailVerifiedAt = null;
                if (row.PhoneNumber != phone)
                    row.PhoneVerifiedAt = null;
                row.Email = email;
                row.PhoneNumber = phone;
            }
            row.FullName = name;
            if (id is null)
                await db.SaveChangesAsync(ct);
            store.Record(db, actor, action, row.Id, correlation, before, Snapshot(row));
            return Result<int>.Ok(row.Id);
        }, ct, additionalRole: Role.Staff, sharedConfiguration: id is null ? SystemConfigurationLocks.Tiers : null);
    }

    public async Task<Result<int>> DeactivateAsync(int id, byte[] version, Guid correlation, CancellationToken ct)
    {
        await using var lookup = await store.OpenAsync(ct);
        var userId = await lookup.Customers.Where(x => x.Id == id).Select(x => x.UserId).SingleOrDefaultAsync(ct);
        return await store.ChangeAsync("Customer.Deactivated", id, correlation, true, [], userId, async (db, actor, linked) =>
        {
            await LockAsync(db, [Resource("Customer", id)], ct);
            var row = await db.Customers.FindAsync([id], ct);
            if (row is null)
                return Result<int>.Fail(Missing);
            if (row.IsWalkIn)
                return Result<int>.Fail(WalkIn);
            if (!SameVersion(row.RowVersion, version) || row.UserId != userId)
                return Result<int>.Fail(Conflict);
            if (!row.IsActive)
                return Result<int>.Ok(id);
            if (row.UserId is not null && linked is not { Role: Role.Customer })
                return Result<int>.Fail(Conflict);
            var bookingIds = db.Bookings.Where(x => x.CustomerId == id).Select(x => x.Id);
            var linkedPayments = db.Payments.Where(x => bookingIds.Contains(x.BookingId)).Select(x => x.Id);
            var bankIds = db.BankTransactions.Where(x => x.BookingId != null && bookingIds.Contains(x.BookingId.Value) ||
                x.ManualPaymentId != null && linkedPayments.Contains(x.ManualPaymentId.Value) ||
                db.Payments.Any(p => p.BankTransactionId == x.Id && bookingIds.Contains(p.BookingId))).Select(x => x.Id);
            if (await OpenBookings(db).AnyAsync(x => x.CustomerId == id, ct) ||
                await db.RefundRequests.AnyAsync(x => (x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved) &&
                    (x.BookingId != null && bookingIds.Contains(x.BookingId.Value) ||
                     x.BankTransactionId != null && bankIds.Contains(x.BankTransactionId.Value)), ct))
                return Result<int>.Fail(Open);
            var before = Snapshot(row);
            row.IsActive = false;
            if (linked is not null)
            {
                var wasActive = linked.IsActive;
                linked.IsActive = false;
                linked.SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                store.Record(db, actor, "User.Deactivated", linked.Id, correlation,
                    new { IsActive = wasActive }, new { IsActive = false });
            }
            store.Record(db, actor, "Customer.Deactivated", id, correlation, before, Snapshot(row));
            return Result<int>.Ok(id);
        }, ct);
    }

    public async Task<Result<CustomerRow>> GetAsync(int? requestedId, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, true, ct, Role.Customer);
        if (actor is not { Role: Role.Customer } || current.Identity?.CustomerId is not int id)
            return Result<CustomerRow>.Fail(Forbidden);
        var row = requestedId is null || requestedId == id
            ? await Project(db, Owned(db, id, actor.Id)).SingleOrDefaultAsync(ct) : null;
        return row is null ? Result<CustomerRow>.Fail(Missing) : Result<CustomerRow>.Ok(row);
    }

    public Task<Result<int>> RenameAsync(string? value, byte[] version, Guid correlation, CancellationToken ct)
    {
        const string action = "Customer.ProfileRenamed";
        var name = Clean(value);
        var target = current.Identity?.CustomerId;
        if (!ValidText(name, 100))
            return store.RejectInvalidAsync<int>(action, target, correlation, ct);
        return store.ChangeAsync(action, target, correlation, true, [], null, async (db, actor, _) =>
        {
            if (actor.Role != Role.Customer || target is not int id)
                return Result<int>.Fail(Forbidden);
            await LockAsync(db, [Resource("Customer", id)], ct);
            var row = await Owned(db, id, actor.Id).SingleOrDefaultAsync(ct);
            if (row is null)
                return Result<int>.Fail(Missing);
            if (!SameVersion(row.RowVersion, version))
                return Result<int>.Fail(Conflict);
            var before = Snapshot(row);
            row.FullName = name;
            store.Record(db, actor, action, id, correlation, before, Snapshot(row));
            return Result<int>.Ok(id);
        }, ct, additionalRole: Role.Customer);
    }

    internal static IQueryable<Customer> Scoped(AppDbContext db, User actor) => actor.Role == Role.Admin ? db.Customers :
        db.Customers.Where(x => x.OriginBranchId == actor.BranchId ||
            db.Bookings.Any(b => b.CustomerId == x.Id && db.Courts.Any(c => c.Id == b.CourtId && c.BranchId == actor.BranchId)));

    private static IQueryable<Customer> Owned(AppDbContext db, int id, int user) =>
        db.Customers.Where(x => x.Id == id && x.UserId == user && x.IsActive && !x.IsWalkIn);

    private static IQueryable<CustomerRow> Project(AppDbContext db, IQueryable<Customer> rows) =>
        rows.AsNoTracking().Select(x => new CustomerRow(x.Id, x.FullName, x.Email, x.PhoneNumber,
            x.EmailVerifiedAt != null, x.PhoneVerifiedAt != null, x.OriginBranchId, x.UserId != null, x.IsActive, x.IsWalkIn,
            db.MembershipTiers.Where(t => t.Id == x.MembershipTierId).Select(t => t.Name).FirstOrDefault()!, x.TotalPoints, x.RowVersion));

    private static object Snapshot(Customer row) => new
    {
        row.OriginBranchId, row.IsActive, row.MembershipTierId, Linked = row.UserId != null,
        Name = "[redacted]",
        HasEmail = row.Email != null, HasPhone = row.PhoneNumber != null
    };
}
