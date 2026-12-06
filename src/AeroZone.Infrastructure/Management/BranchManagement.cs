using System.Text.Json;
using AeroZone.Application;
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

internal sealed class BranchManagement(ManagementStore store) : IBranchManagement
{
    internal const string ReceivingAccounts = "AeroZone:Configuration:ReceivingAccounts";

    public async Task<Result<ManagementPage<BranchRow>>> ListAsync(ManagementFilter filter, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadActorAsync(db, true, ct) is null)
            return Result<ManagementPage<BranchRow>>.Fail(Forbidden);
        var search = Clean(filter.Search);
        var branches = db.Branches.AsNoTracking().Where(x => (!filter.Active.HasValue || x.IsActive == filter.Active) &&
            (search == "" || x.Name.Contains(search) || x.Address.Contains(search)));
        var ordered = filter.Sort == "name-desc" ? branches.OrderByDescending(x => x.Name) : branches.OrderBy(x => x.Name);
        return Result<ManagementPage<BranchRow>>.Ok(await PageAsync(Project(db, ordered.ThenBy(x => x.Id)), filter.Page, [], ct));
    }

    public async Task<Result<BranchRow>> FindAsync(int id, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadActorAsync(db, true, ct) is null)
            return Result<BranchRow>.Fail(Forbidden);
        var row = await Project(db, db.Branches.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(ct);
        return row is null ? Result<BranchRow>.Fail(Missing) : Result<BranchRow>.Ok(row);
    }

    public Task<Result<int>> SaveAsync(int? id, BranchInput input, byte[]? version, Guid correlation, CancellationToken ct)
    {
        var name = Clean(input.Name);
        var address = Clean(input.Address);
        var phone = string.Concat(Clean(input.Phone).Where(x => x is not (' ' or '-' or '.' or '(' or ')')));
        if (!ValidText(name, 100) || !ValidText(address, 250) || phone.Length > 20 ||
            phone.TrimStart('+') is not { Length: >= 8 and <= 19 } digits ||
            !digits.All(char.IsAsciiDigit) || phone.Count(x => x == '+') > 1)
            return store.RejectInvalidAsync<int>(id is null ? "Branch.Created" : "Branch.Updated", id, correlation, ct);

        var action = id is null ? "Branch.Created" : "Branch.Updated";
        return store.ChangeAsync(action, id, correlation, true, [], null, async (db, actor, _) =>
        {
            Branch? row;
            if (id is int branchId)
            {
                await LockBranchesAsync(db, [branchId], ct);
                row = await db.Branches.FindAsync([branchId], ct);
                if (row is null)
                    return Result<int>.Fail(Missing);
                if (!SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (row.IsActive && !input.IsActive && await DeactivationBlockerAsync(db, row, ct) is { } blocker)
                    return Result<int>.Fail(blocker);
            }
            else
            {
                row = new Branch { CreatedAt = store.Now };
                db.Branches.Add(row);
            }
            if (await db.Branches.AnyAsync(x => (id == null || x.Id != id) && x.Name == name, ct))
                return Result<int>.Fail(Duplicate);
            var before = id is null ? null : Snapshot(row);
            var auditAction = id is not null && row.IsActive != input.IsActive
                ? (input.IsActive ? "Branch.Activated" : "Branch.Deactivated") : action;
            row.Name = name;
            row.Address = address;
            row.Phone = phone;
            row.IsActive = input.IsActive;
            if (id is null)
                await db.SaveChangesAsync(ct);
            store.Record(db, actor, auditAction, row.Id, correlation, before, Snapshot(row));
            return Result<int>.Ok(row.Id);
        }, ct, scheduleChange: branch => new(branch, null));
    }

    public Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct)
    {
        var action = active ? "Branch.Activated" : "Branch.Deactivated";
        return store.ChangeAsync(action, id, correlation, true, [], null, async (db, actor, _) =>
        {
            await LockBranchesAsync(db, [id], ct);
            var row = await db.Branches.FindAsync([id], ct);
            if (row is null)
                return Result<int>.Fail(Missing);
            if (!SameVersion(row.RowVersion, version))
                return Result<int>.Fail(Conflict);
            if (row.IsActive == active)
                return Result<int>.Ok(id);
            if (!active && await DeactivationBlockerAsync(db, row, ct) is { } blocker)
                return Result<int>.Fail(blocker);
            var before = Snapshot(row);
            row.IsActive = active;
            store.Record(db, actor, action, id, correlation, before, Snapshot(row));
            return Result<int>.Ok(id);
        }, ct, scheduleChange: branch => new(branch, null));
    }

    public Task<Result<int>> SetBankAsync(int id, BranchBankInput input, byte[] version, Guid correlation, CancellationToken ct)
    {
        var name = Clean(input.Name);
        var bin = Clean(input.Bin);
        var number = BookingLifecycleRequest.NormalizeAccountNumber(input.Number);
        var accountName = Clean(input.AccountName);
        if (!input.Clear && (!ValidText(name, 50) || !ValidText(accountName, 100) || bin.Length != 6 ||
            !bin.All(char.IsAsciiDigit) || number is not { Length: >= 1 and <= 30 } || !number.All(char.IsAsciiDigit)))
            return store.RejectInvalidAsync<int>("Branch.ReceivingAccountChanged", id, correlation, ct);

        return store.ChangeAsync("Branch.ReceivingAccountChanged", id, correlation, true, [ReceivingAccounts], null,
            async (db, actor, _) =>
            {
                await LockBranchesAsync(db, [id], ct);
                var row = await db.Branches.FindAsync([id], ct);
                if (row is null)
                    return Result<int>.Fail(Missing);
                if (!SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (await db.Bookings.AnyAsync(x => x.Status == BookingStatus.Pending && x.PayRef != null &&
                        db.Courts.Any(c => c.Id == x.CourtId && c.BranchId == id), ct) ||
                    await HasOpenMoneyAsync(db, row, ct))
                    return Result<int>.Fail(new("MANAGE_BANK_OPEN", "Còn đơn PayRef hoặc giao dịch cần xử lý."));
                if (!input.Clear && await BelongsElsewhereAsync(db, id, bin, number!, ct))
                    return Result<int>.Fail(new("MANAGE_BANK_OWNED", "Cặp BIN và số tài khoản đã thuộc một chi nhánh khác."));

                var before = BankSnapshot(row);
                row.BankBin = input.Clear ? null : bin;
                row.BankAccountNumber = input.Clear ? null : number;
                row.BankName = input.Clear ? null : name;
                row.BankAccountName = input.Clear ? null : accountName;
                store.Record(db, actor, "Branch.ReceivingAccountChanged", id, correlation, before, BankSnapshot(row));
                return Result<int>.Ok(id);
            }, ct);
    }

    private static IQueryable<BranchRow> Project(AppDbContext db, IQueryable<Branch> rows) =>
        rows.Select(x => new BranchRow(x.Id, x.Name, x.Address, x.Phone, x.IsActive,
            db.Courts.Count(c => c.BranchId == x.Id), x.BankName,
            x.BankAccountNumber == null ? null : x.BankAccountNumber.Length <= 4 ? "••••" :
                x.BankAccountNumber.Substring(x.BankAccountNumber.Length - 4), x.RowVersion));

    private static object Snapshot(Branch row) => new { BranchId = row.Id, row.Name, row.IsActive };

    private static object BankSnapshot(Branch row) => new
    {
        BranchId = row.Id,
        AccountFingerprint = row.BankBin is { } bin && row.BankAccountNumber is { } number ? Fingerprint(bin, number) : null,
        NumberFingerprint = row.BankAccountNumber is { } account ? NumberFingerprint(account) : null
    };

    private static string Fingerprint(string bin, string number) => OtpCryptography.Hash("AeroZone.ReceivingAccount.v1", bin, number);
    private static string NumberFingerprint(string number) => OtpCryptography.Hash("AeroZone.ReceivingAccountNumber.v1", number);

    internal static async Task<bool> OwnsReceivingAccountAsync(AppDbContext db, int id, string bin, string number, CancellationToken ct)
    {
        if (await BelongsElsewhereAsync(db, id, bin, number, ct))
            return false;
        if (await db.Branches.AnyAsync(x => x.Id == id && x.IsActive && x.BankBin == bin && x.BankAccountNumber == number, ct))
            return true;
        var ownBookings = from booking in db.Bookings join court in db.Courts on booking.CourtId equals court.Id
                          where court.BranchId == id select booking;
        if (await ownBookings.AnyAsync(x => x.BankBinSnapshot == bin && x.BankAccountNumberSnapshot == number, ct) ||
            await (from payment in db.Payments join booking in ownBookings on payment.BookingId equals booking.Id
                   where payment.BankBinSnapshot == bin && payment.BankAccountNumberSnapshot == number
                   select payment.Id).AnyAsync(ct))
            return true;

        var branchId = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await AccountHistory(db, bin, number).AnyAsync(x => x.EntityId == branchId, ct);
    }

    private static async Task<bool> BelongsElsewhereAsync(AppDbContext db, int id, string bin, string number, CancellationToken ct)
    {
        if (await db.Branches.AnyAsync(x => x.Id != id && x.BankBin == bin && x.BankAccountNumber == number, ct))
            return true;
        var otherBookings = from booking in db.Bookings join court in db.Courts on booking.CourtId equals court.Id
                            where court.BranchId != id select booking;
        if (await otherBookings.AnyAsync(x => x.BankBinSnapshot == bin && x.BankAccountNumberSnapshot == number, ct) ||
            await (from payment in db.Payments join booking in otherBookings on payment.BookingId equals booking.Id
                   where payment.BankBinSnapshot == bin && payment.BankAccountNumberSnapshot == number
                   select payment.Id).AnyAsync(ct))
            return true;
        var branchId = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await AccountHistory(db, bin, number).AnyAsync(x => x.EntityId != branchId, ct);
    }

    private static IQueryable<AuditLog> AccountHistory(AppDbContext db, string bin, string number)
    {
        var marker = "\"AccountFingerprint\":\"" + Fingerprint(bin, number) + "\"";
        return db.AuditLogs.Where(x => x.EntityType == "Branch" &&
            x.Action == "Branch.ReceivingAccountChanged" && x.Outcome == AuditOutcome.Succeeded &&
            ((x.OldValues != null && x.OldValues.Contains(marker)) || (x.NewValues != null && x.NewValues.Contains(marker))));
    }

    private static async Task<Error?> DeactivationBlockerAsync(AppDbContext db, Branch row, CancellationToken ct)
    {
        var courts = db.Courts.Where(x => x.BranchId == row.Id).Select(x => x.Id);
        if (await OpenBookings(db).AnyAsync(x => courts.Contains(x.CourtId), ct))
            return new("MANAGE_OPEN_BOOKINGS", "Chi nhánh còn đơn chờ, đã xác nhận hoặc đang chơi.");
        if (await db.FixedSchedules.AnyAsync(x => x.IsActive && courts.Contains(x.CourtId), ct))
            return new("MANAGE_FIXED_SCHEDULE", "Chi nhánh còn lịch cố định đang hoạt động.");
        return await HasOpenMoneyAsync(db, row, ct) ? new("MANAGE_BANK_OPEN", "Chi nhánh còn giao dịch hoặc yêu cầu hoàn đang mở.") : null;
    }

    private static async Task<bool> HasOpenMoneyAsync(AppDbContext db, Branch row, CancellationToken ct)
    {
        var bookings = from booking in db.Bookings join court in db.Courts on booking.CourtId equals court.Id
                       where court.BranchId == row.Id select booking;
        var bookingIds = bookings.Select(x => x.Id);
        var refunds = db.RefundRequests.Where(x => x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved);
        if (await refunds.AnyAsync(x => x.BookingId != null && bookingIds.Contains(x.BookingId.Value), ct))
            return true;

        var open = db.BankTransactions.Where(x => x.IsIncoming && x.Status != BankTxnStatus.Ignored &&
                x.Status != BankTxnStatus.Resolved && (x.Status != BankTxnStatus.Matched || x.AppliedAmount + x.RefundedAmount < x.Amount) ||
            refunds.Any(r => r.BankTransactionId == x.Id));
        var unassigned = open.Where(x => x.BranchId == null && x.BookingId == null);
        if (await open.AnyAsync(x => x.BranchId == row.Id || x.BookingId != null && bookingIds.Contains(x.BookingId.Value), ct) ||
            await unassigned.AnyAsync(x => (row.BankAccountNumber != null && x.AccountNumber == row.BankAccountNumber &&
                    (x.BankBin == null || x.BankBin == row.BankBin)) ||
                bookings.Any(b => b.BankAccountNumberSnapshot == x.AccountNumber &&
                    (x.BankBin == null || x.BankBin == b.BankBinSnapshot)) ||
                db.Payments.Any(p => bookingIds.Contains(p.BookingId) && p.BankAccountNumberSnapshot == x.AccountNumber &&
                    (x.BankBin == null || x.BankBin == p.BankBinSnapshot)), ct))
            return true;

        if (!await unassigned.AnyAsync(ct))
            return false;
        var branchId = row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var history = await db.AuditLogs.Where(x => x.Action == "Branch.ReceivingAccountChanged" &&
                x.EntityId == branchId && x.Outcome == AuditOutcome.Succeeded)
            .Select(x => new { x.OldValues, x.NewValues }).ToArrayAsync(ct);
        var binding = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in history.SelectMany(x => new[] { x.OldValues, x.NewValues }).OfType<string>())
        {
            using var data = JsonDocument.Parse(snapshot);
            foreach (var name in new[] { "AccountFingerprint", "NumberFingerprint" })
                if (data.RootElement.TryGetProperty(name, out var value) && value.GetString() is { } hash)
                    binding.Add(hash);
        }
        if (binding.Count == 0)
            return false;
        await foreach (var candidate in unassigned.Select(x => new { x.BankBin, x.AccountNumber }).AsAsyncEnumerable().WithCancellation(ct))
        {
            var hash = candidate.BankBin is { } bin ? Fingerprint(bin, candidate.AccountNumber) : NumberFingerprint(candidate.AccountNumber);
            if (binding.Contains(hash))
                return true;
        }
        return false;
    }
}
