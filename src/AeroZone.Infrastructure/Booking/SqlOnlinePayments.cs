using System.Data;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingService
{
    private static readonly Error BankUnavailable = new("BKG_BANK_UNAVAILABLE",
        "Chi nhánh hiện chưa hỗ trợ chuyển khoản cho đơn này. Vui lòng chọn lại phương thức thanh toán.");

    private static string BankTerms(OnlineBookingTerms terms, OnlineBankRecipient recipient, int graceMinutes) =>
        HashPayload(new { Terms = terms, Recipient = recipient, GraceMinutes = graceMinutes });

    public async Task<OnlineBankOffer?> ReadOnlineBankOfferAsync(int courtId, OnlineBookingTerms terms, CancellationToken ct)
    {
        if (bankAccounts?.Enabled != true || string.IsNullOrEmpty(current.SessionBinding))
            return null;

        await using var db = await store.OpenAsync(ct);
        if (await store.ReadOnlineOwnerAsync(db, LocalSecond(clock.Now), ct, courtId, includeSettings: true)
            is not { Court: { } court, Settings: { } settings })
            return null;
        var recipient = await ReadRecipientAsync(db, court.BranchId, ct);
        return recipient is null
            ? null
            : new(BankTerms(terms, recipient, settings.BankTransferGraceMinutes), settings.BankTransferGraceMinutes);
    }

    private async Task<OnlineBankRecipient?> ReadRecipientAsync(AppDbContext db, int branchId, CancellationToken ct)
    {
        if (bankAccounts?.Enabled != true)
            return null;
        var branch = await db.Branches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == branchId && x.IsActive, ct);
        if (branch is not { BankBin: { } bin, BankAccountNumber: { } number,
                BankName: { } bankName, BankAccountName: { } accountName } ||
            !IsRecipientValid(bin, number, accountName, bankName))
            return null;

        var recipient = new OnlineBankRecipient(bin, number, accountName, bankName);
        return bankAccounts.Matches(branchId, recipient) &&
            await BranchManagement.OwnsReceivingAccountAsync(db, branchId, bin, number, ct) ? recipient : null;
    }

    private static bool IsRecipientValid(string bin, string number, string name, string bankName) =>
        bin.Length == 6 && bin.All(char.IsAsciiDigit) && number is { Length: >= 1 and <= 30 } &&
        number.All(char.IsAsciiDigit) && ManagementStore.ValidText(name, 100) && ManagementStore.ValidText(bankName, 50);

    public async Task<Result<OnlineBookingResult>> ReadOnlineBookingResultAsync(int id, CancellationToken ct)
    {
        if (id <= 0 || current.Identity is not { Role: Role.Customer } identity || string.IsNullOrEmpty(current.SessionBinding))
            return Result<OnlineBookingResult>.Fail(ConfirmationMissing);
        try
        {
            await using var db = await store.OpenAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct, shared: true);
            if (await store.ReadOnlineOwnerAsync(db, LocalSecond(clock.Now), ct) is not { } owner)
                return Result<OnlineBookingResult>.Fail(ConfirmationMissing);

            var row = await (from item in db.Bookings.AsNoTracking()
                             join court in db.Courts.AsNoTracking() on item.CourtId equals court.Id
                             join branch in db.Branches.AsNoTracking() on court.BranchId equals branch.Id
                             where item.Id == id && item.CustomerId == owner.Customer.Id && item.Channel == BookingChannel.Online
                             select new
                             {
                                 Booking = item, Court = court.Name, Branch = branch.Name,
                                 Reserved = db.RefundRequests.Where(r => r.BookingId == item.Id &&
                                     (r.Status == RefundStatus.Pending || r.Status == RefundStatus.Approved))
                                     .Sum(r => (decimal?)r.Amount) ?? 0m
                             }).SingleOrDefaultAsync(ct);
            if (row is null)
                return Result<OnlineBookingResult>.Fail(ConfirmationMissing);
            var b = row.Booking;
            var remaining = Math.Max(0, b.DepositAmount - Math.Max(0, b.PaidAmount - row.Reserved));
            var instant = clock.Now;
            var now = LocalSecond(instant);
            var window = OnlinePaymentWindow.Closed;
            if (b.Status == BookingStatus.Pending && remaining > 0 &&
                b.DepositDeadlineAt is { } deadline && b.HoldExpiresAt is { } hold)
                window = now >= hold ? OnlinePaymentWindow.Expired
                    : now <= deadline ? OnlinePaymentWindow.Invited : OnlinePaymentWindow.Reconciling;
            var recipient = bankAccounts?.Enabled == true && b.PayRef is not null &&
                b.BankBinSnapshot is { } bin && b.BankAccountNumberSnapshot is { } number &&
                b.BankAccountNameSnapshot is { } name && b.BankNameSnapshot is { } bankName &&
                IsRecipientValid(bin, number, name, bankName)
                ? new OnlineBankRecipient(bin, number, name, bankName)
                : null;

            return Result<OnlineBookingResult>.Ok(new(b.Id, b.BookingCode, b.Status, row.Branch, row.Court,
                b.StartTime, b.EndTime, b.ContactName, b.ContactPhone, b.OriginalAmount, b.FinalAmount, b.DepositAmount,
                b.PaidAmount, remaining, b.DepositDeadlineAt, b.HoldExpiresAt, b.FreeCancelHoursSnapshot,
                window, b.PayRef, recipient)
            {
                InvitationRemaining = window == OnlinePaymentWindow.Invited && b.PayRef is not null &&
                    b.DepositDeadlineAt is { } d && b.HoldExpiresAt is { } h
                    ? (d < h ? d.AddSeconds(1) : h) - instant.ToOffset(TimeSpan.FromHours(7)).DateTime
                    : null
            });
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
        {
            return Result<OnlineBookingResult>.Fail(OutcomeUnknown);
        }
    }
}
