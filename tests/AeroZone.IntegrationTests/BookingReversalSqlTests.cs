using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task CancellationReservesOnlyOnceAndSettlementWritesThePositiveLedger() => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("FreeCancelHours", "1"));
        var booking = await CreateLifecycleFixtureAsync(s);
        var collected = Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "collect"), 60000, PaymentMethod.Cash, default));
        s.Clock.Now = new(booking.StartTime.AddHours(-booking.FreeCancelHoursSnapshot), TimeSpan.FromHours(7));
        var actor = Reversals(s, s.Staff);
        var preview = Ok(await actor.PreviewAsync(booking.Id, BookingChannel.Counter, default));
        Assert.Equal((true, 0m, 60000m), (preview.Eligible, preview.Amounts.PolicyRetention, preview.Amounts.NewRefund));
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        var mutation = new BookingMutation(booking.Id, collected.RowVersion, "cancel", Guid.NewGuid());
        var cancelled = Ok(await actor.CancelAsync(mutation, BookingChannel.Counter, "Khách báo hủy", default, preview.Amounts));
        Assert.Equal(cancelled with { IsReplay = true },
            Ok(await actor.CancelAsync(mutation, BookingChannel.Counter, "Khách báo hủy", default, preview.Amounts)));
        Assert.Equal(60000m, (await s.Db.Bookings.AsNoTracking().SingleAsync()).PaidAmount);
        Assert.Single(await s.Db.Payments.ToArrayAsync());
        var id = Assert.IsType<int>(cancelled.Receipt.RefundId);
        var detail = Ok(await actor.DetailAsync(id, default));
        var approve = RefundChange(detail, RefundStatus.Approved, "approve");
        Assert.Equal("BKG_FORBIDDEN", (await actor.ProcessRefundAsync(approve, default)).Error?.Code);
        var manager = Reversals(s, s.Admin);
        Assert.Equal("BKG_INVALID_STATE", (await manager.ProcessRefundAsync(
            RefundChange(detail, RefundStatus.Completed, "unapproved", "Đã trả", CashPayout("CASH-1")), default)).Error?.Code);
        var approved = Ok(await manager.ProcessRefundAsync(approve, default));
        var approvedDetail = Ok(await manager.DetailAsync(id, default));
        var approvalTime = s.Clock.Now;
        s.Clock.Now = approvalTime.AddDays(1);
        var settle = RefundChange(approvedDetail, RefundStatus.Completed, "settle", "Đã đối chiếu biên nhận",
            CashPayout("CASH-1") with { ActualPaidAt = approvalTime.AddMinutes(5) });
        foreach (var invalidTime in new[] { approvalTime.AddSeconds(-1), s.Clock.Now.AddSeconds(1) })
            Assert.Equal("PAY_INVALID_TIME", (await manager.ProcessRefundAsync(
                settle with { Payout = settle.Payout! with { ActualPaidAt = invalidTime } }, default)).Error?.Code);
        Assert.Empty(await s.Db.Payments.Where(x => x.PaymentType == PaymentType.Refund).ToArrayAsync());
        var settled = Ok(await Reversals(s, s.Admin, new AcknowledgementFault(afterCommit: true)).ProcessRefundAsync(settle, default));
        Assert.True(settled.IsReplay);
        Assert.NotNull(settled.Receipt.PaymentId);
        Assert.Equal(approvalTime.AddMinutes(5).DateTime, settled.Receipt.ActualPaidAt);
        Assert.Equal(s.Clock.Now.DateTime, settled.Receipt.RecordedAt);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await manager.ProcessRefundAsync(
            settle with { Payout = settle.Payout! with { ActualPaidAt = approvalTime.AddMinutes(6) } }, default)).Error?.Code);
        Assert.Equal(approved with { IsReplay = true }, Ok(await manager.ProcessRefundAsync(approve, default)));
        Assert.Equal("BKG_STALE", (await manager.ProcessRefundAsync(settle with { RequestKey = "other" }, default)).Error?.Code);
        var payment = await s.Db.Payments.SingleAsync(x => x.PaymentType == PaymentType.Refund);
        Assert.Equal((booking.Id, 60000m, PaymentMethod.Cash, "CASH-1", (long?)null),
            (payment.BookingId, payment.Amount, payment.PaymentMethod, payment.ReferenceCode, payment.BankTransactionId));
        var payoutRow = await s.Db.RefundRequests.AsNoTracking().SingleAsync();
        var payoutAudit = await s.Db.AuditLogs.SingleAsync(x => x.Operation == "SettleRefund");
        Assert.Equal(approvalTime.AddMinutes(5).DateTime, payment.PaymentTime);
        Assert.Equal(payment.PaymentTime, payoutRow.SettledAt);
        Assert.Equal(s.Clock.Now.DateTime, payoutRow.ResolvedAt);
        Assert.Equal(s.Clock.Now.DateTime, payoutAudit.CreatedAt);
        Assert.Equal(0, (await s.Db.Bookings.AsNoTracking().SingleAsync()).PaidAmount);
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == booking.Id));
    });

    [Fact]
    public Task CancellationRechecksCutoffAndRollsBackStateRefundAndReceipt() => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("FreeCancelHours", "1"));
        var booking = await CreateLifecycleFixtureAsync(s);
        var collected = Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "collect"), 60000, PaymentMethod.Cash, default));
        var service = Reversals(s, s.Staff);
        s.Clock.Now = new(booking.StartTime.AddHours(-booking.FreeCancelHoursSnapshot), TimeSpan.FromHours(7));
        var quote = Ok(await service.PreviewAsync(booking.Id, BookingChannel.Counter, default));
        var mutation = new BookingMutation(booking.Id, collected.RowVersion, "cancel", Guid.NewGuid());
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.Equal("BKG_STALE", (await service.CancelAsync(mutation, BookingChannel.Counter, "Đổi kế hoạch", default, quote.Amounts)).Error?.Code);
        var faulted = Reversals(s, s.Staff, new SqlFailureAfterSave(2));
        Assert.Equal("BKG_UNEXPECTED", (await faulted.CancelAsync(mutation, BookingChannel.Counter, "Đổi kế hoạch", default)).Error?.Code);
        Assert.Equal(BookingStatus.Confirmed, (await s.Db.Bookings.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CancelBooking"));
        var committed = Ok(await service.CancelAsync(mutation, BookingChannel.Counter, "Đổi kế hoạch", default));
        Assert.Null(committed.Receipt.RefundId);
    });

    [Fact]
    public Task StaffCanReserveOnlyObjectiveOverpaymentUnderConcurrentDifferentKeys() => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 100000, 120000);
        var service = Reversals(s, s.Staff);
        var input = new RefundRequestInput(new(booking.Id, null), 20001, "Chênh lệch sổ tiền", Version(booking.RowVersion),
            "overlimit", Guid.NewGuid());
        Assert.Equal("PAY_EXCEEDS", (await service.RequestRefundAsync(input, default)).Error?.Code);
        var secondStaff = await s.Db.Users.SingleAsync(x => x.Role == Role.Staff && x.BranchId == s.Staff.BranchId && x.Id != s.Staff.Id);
        var resource = ManagementStore.Resource("Customer", booking.CustomerId);
        var firstLock = new ObserveLock(resource);
        var secondLock = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token);
        var first = Reversals(s, s.Staff, firstLock).RequestRefundAsync(input with { Amount = 15000, RequestKey = "a" }, timeout.Token);
        var second = Reversals(s, secondStaff, secondLock).RequestRefundAsync(input with { Amount = 15000, RequestKey = "b" }, timeout.Token);
        await Task.WhenAll(WaitForSqlLockAsync(s, firstLock, timeout.Token), WaitForSqlLockAsync(s, secondLock, timeout.Token));
        await blocker.CommitAsync(timeout.Token);
        var outcomes = await Task.WhenAll(first, second);
        Assert.Single(outcomes, result => result.IsSuccess);
        Assert.Single(outcomes, result => result.Error?.Code == "PAY_EXCEEDS");
        Assert.Equal(15000, (await s.Db.RefundRequests.SingleAsync()).Amount);
        Assert.Equal(120000, (await s.Db.Bookings.AsNoTracking().SingleAsync()).PaidAmount);
        Assert.False(await s.Db.Payments.AnyAsync(x => x.PaymentType == PaymentType.Refund));
    });

    [Fact]
    public Task RejectingErroneousMandatoryRefundReplacesItAtomically() => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("FreeCancelHours", "1"));
        var booking = await CreateLifecycleFixtureAsync(s);
        var deposit = Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "collect"), 60000, PaymentMethod.Cash, default));
        s.Clock.Now = new(booking.StartTime.AddHours(-booking.FreeCancelHoursSnapshot), TimeSpan.FromHours(7));
        var service = Reversals(s, s.Admin);
        var reserved = Ok(await service.CancelAsync(new(booking.Id, deposit.RowVersion, "cancel", Guid.NewGuid()),
            BookingChannel.Counter, "Khách hủy", default));
        var pending = Ok(await service.DetailAsync(reserved.Receipt.RefundId!.Value, default));
        var rejection = RefundChange(pending, RefundStatus.Rejected, "reject", "Sửa yêu cầu bị nhập nhầm")
            with { Rejection = RefundRejection.Erroneous };
        Assert.Equal("BKG_UNEXPECTED", (await Reversals(s, s.Admin, new SqlFailureAfterSave(2))
            .ProcessRefundAsync(rejection, default)).Error?.Code);
        Assert.Equal(RefundStatus.Pending, (await s.Db.RefundRequests.AsNoTracking().SingleAsync()).Status);
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "RejectRefund"));
        var rejected = Ok(await service.ProcessRefundAsync(rejection, default));
        var replacement = Ok(await service.DetailAsync(rejected.Receipt.ReplacementId!.Value, default));
        Assert.Equal((RefundStatus.Pending, pending.Amount, pending.Source), (replacement.Status, replacement.Amount, replacement.Source));
        Assert.Equal(60000, await s.Db.RefundRequests.Where(x => x.Status == RefundStatus.Pending).SumAsync(x => x.Amount));
        Assert.False(await s.Db.Payments.AnyAsync(x => x.PaymentType == PaymentType.Refund));
    });

    [Fact]
    public Task CompletedRefundReusesSignedLoyaltyWithoutReopeningOrDowngrading() => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 250000, 250000);
        var completed = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(booking, "complete", 0), SettlementOperation.CompleteBooking, default));
        var request = new RefundRequestInput(new(booking.Id, null), 10000, "Điều chỉnh có chứng từ", completed.RowVersion,
            "refund", Guid.NewGuid(), "CORRECTION-1", true);
        Assert.Equal("PAY_EXCEEDS", (await Reversals(s, s.Staff).RequestRefundAsync(request, default)).Error?.Code);
        var admin = Reversals(s, s.Admin);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync();
        var award = await s.Db.PointTransactions.AsNoTracking().SingleAsync(x => x.BookingId == booking.Id);
        Assert.Equal(25, award.Points);
        foreach (var (step, amount, expected) in new[] { (1, 10000, 24), (2, 10000, 23) })
        {
            var change = request with { Amount = amount, RowVersion = Version(stored.RowVersion), RequestKey = $"refund{step}" };
            var payout = await ApprovedPayoutAsync(admin, change, $"test{step}");
            Assert.Equal(-1, Ok(await admin.ProcessRefundAsync(payout, default)).Receipt.PointDelta);
            Assert.Equal(expected, await s.Db.PointTransactions.Where(x => x.BookingId == booking.Id).SumAsync(x => x.Points));
            stored = await s.Db.Bookings.AsNoTracking().SingleAsync();
        }
        var adjustment = SettlementRequest(stored, "verifiedincrease", 10000) with
        {
            Evidence = new(true, null, null, "FINAL-CORRECTION", null, null),
            Reason = "Đã xác minh phần thu còn thiếu"
        };
        Assert.Equal(1, Ok(await Lifecycle(s, user: s.Admin).SettleAsync(adjustment,
            SettlementOperation.AdjustCompletedPayment, default)).Settlement!.PointDelta);
        stored = await s.Db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal((BookingStatus.Completed, 240000m, completed.Loyalty!.CompletedAt), (stored.Status, stored.PaidAmount, stored.CompletedAt));
        var ledgers = await s.Db.PointTransactions.AsNoTracking().Where(x => x.BookingId == booking.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(new[] { 25, -1, -1, 1 }, ledgers.Select(x => x.Points));
        Assert.Equal(award.Id, Assert.Single(ledgers, x => x.Kind == PointTransactionKind.Award).Id);
        var customer = await s.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == booking.CustomerId);
        Assert.Equal(1624, customer.TotalPoints);
        Assert.Equal(completed.Loyalty.MembershipTierId, customer.MembershipTierId);
        var verifier = new DatabaseVerifier(new PasswordHasher());
        await verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false);
        var corrupt = await s.Db.RefundRequests.OrderBy(x => x.Id).FirstAsync();
        corrupt.Amount += 1;
        await s.Db.SaveChangesAsync();
        var invalid = await Assert.ThrowsAsync<InvalidOperationException>(() => verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false));
        Assert.Contains("actual payout", invalid.Message);
    });

    [Fact]
    public Task InvoicePreviewIsReadOnlyAndConcurrentPrintsHaveDistinctCopyNumbers() => WithScenarioAsync(async s =>
    {
        var booking = await CreateLifecycleFixtureAsync(s);
        var staff = Reversals(s, s.Staff);
        var preview = Ok(await staff.PreviewInvoiceAsync(booking.Id, InvoiceFormat.Thermal80, default));
        Assert.Equal(booking.FinalAmount, preview.FinalAmount);
        Assert.NotEmpty(preview.PriceBlocks);
        Assert.Equal(0, await s.Db.AuditLogs.CountAsync(x => x.Action == "Invoice.Print"));
        var first = Mutation(booking, "print1");
        var second = Mutation(booking, "print2");
        Assert.Equal("BKG_STALE", (await staff.PrintAsync(first, InvoiceFormat.A5, 1, default)).Error?.Code);
        var prints = await Task.WhenAll(staff.PrintAsync(first, InvoiceFormat.A5, 0, default),
            Reversals(s, s.Admin).PrintAsync(second, InvoiceFormat.Thermal80, 0, default));
        Assert.Equal(new int?[] { 1, 2 }, prints.Select(x => Ok(x).Receipt.PrintNumber).Order());
        Assert.Equal(Ok(prints[0]) with { IsReplay = true }, Ok(await staff.PrintAsync(first, InvoiceFormat.A5, 0, default)));
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await staff.PrintAsync(first, InvoiceFormat.Thermal80, 0, default)).Error?.Code);
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.Action == "Invoice.Print"));
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
    });

    [Fact]
    public Task OutsideRefundRespectsBankSourceAndReferenceWithoutBookingLedgerWrites() => WithScenarioAsync(async s =>
    {
        const string bin = "970436";
        const string account = "000018008";
        s.Branch.BankBin = bin;
        s.Branch.BankAccountNumber = account;
        s.Branch.BankName = "Demo";
        s.Branch.BankAccountName = "AeroZone Demo";
        BankTransaction Transaction(string providerId, bool incoming, int? branch) => new()
        {
            Provider = "IsolatedFixture", ProviderTxnId = providerId, BankBin = bin, AccountNumber = account,
            Amount = 30000, IsIncoming = incoming, Status = incoming ? BankTxnStatus.Unmatched : BankTxnStatus.Ignored,
            BranchId = branch, ReceivedAt = s.Clock.Now.DateTime, TransactionTime = s.Clock.Now.DateTime,
            PayloadHash = new string('A', 64)
        };
        var source = Transaction("refund-bank", true, s.Branch.Id);
        var unassigned = Transaction("refund-unknown", true, null);
        var outgoing = Transaction("refund-outgoing", false, s.Branch.Id);
        s.Db.BankTransactions.AddRange(source, unassigned, outgoing);
        await s.Db.SaveChangesAsync();
        var staff = Reversals(s, s.Staff);
        var admin = Reversals(s, s.Admin);
        RefundRequestInput Request(BankTransaction bank, decimal amount, string key) =>
            new(new(null, bank.Id), amount, "Tiền chưa vào sổ booking", Version(bank.RowVersion), key, Guid.NewGuid());
        Assert.Equal("PAY_BANK_EVIDENCE", (await admin.RequestRefundAsync(Request(outgoing, 1, "outgoing"), default)).Error?.Code);
        Assert.Equal("PAY_BANK_EVIDENCE", (await admin.RequestRefundAsync(Request(unassigned, 1, "unknown"), default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await staff.RequestRefundAsync(Request(unassigned, 1, "unknown"), default)).Error?.Code);
        Assert.Equal("BKG_FORBIDDEN", (await staff.RequestRefundAsync(Request(source, 10000, "first"), default)).Error?.Code);
        var a = Ok(await admin.RequestRefundAsync(Request(source, 10000, "first"), default)).Receipt.RefundId!.Value;
        var b = Ok(await admin.RequestRefundAsync(Request(source, 20000, "second"), default)).Receipt.RefundId!.Value;
        Assert.Equal("PAY_EXCEEDS", (await admin.RequestRefundAsync(Request(source, 1, "excess"), default)).Error?.Code);
        var page = Ok(await staff.ListAsync(new(RefundStatus.Pending, s.Branch.Id, DateOnly.FromDateTime(s.Clock.Now.DateTime),
            DateOnly.FromDateTime(s.Clock.Now.DateTime)), default));
        Assert.Equal(2, page.Total);
        Assert.All(page.Rows, row => Assert.Equal(source.Id, row.Source.BankTransactionId));

        foreach (var id in new[] { a, b })
            Ok(await admin.ProcessRefundAsync(RefundChange(Ok(await admin.DetailAsync(id, default)), RefundStatus.Approved, $"approve{id}"), default));
        var first = RefundChange(Ok(await admin.DetailAsync(a, default)), RefundStatus.Completed, "settlea", "Đã trả",
            new(PaymentMethod.BankTransfer, " BANK-1 ", true, bin, "000-018-008"));
        Assert.Equal("BKG_UNEXPECTED", (await Reversals(s, s.Admin, new SqlFailureAfterSave(1)).ProcessRefundAsync(first, default)).Error?.Code);
        Assert.Equal(0, await s.Db.BankTransactions.Where(x => x.Id == source.Id).Select(x => x.RefundedAmount).SingleAsync());
        Assert.Equal(RefundStatus.Approved, Ok(await admin.DetailAsync(a, default)).Status);
        var recovered = Ok(await Reversals(s, s.Admin, new AcknowledgementFault(afterCommit: true)).ProcessRefundAsync(first, default));
        Assert.True(recovered.IsReplay);
        Assert.Null(recovered.Receipt.PaymentId);
        var second = RefundChange(Ok(await admin.DetailAsync(b, default)), RefundStatus.Completed, "settleb", "Đã trả", CashPayout("bank-1"));
        Assert.Equal("PAY_REFERENCE_DUPLICATE", (await admin.ProcessRefundAsync(second, default)).Error?.Code);
        Assert.Null(Ok(await admin.ProcessRefundAsync(second with { Payout = CashPayout("CASH-2") }, default)).Receipt.PaymentId);
        var bank = await s.Db.BankTransactions.AsNoTracking().SingleAsync(x => x.Id == source.Id);
        Assert.Equal((30000m, 0m, BankTxnStatus.Unmatched), (bank.RefundedAmount, bank.AppliedAmount, bank.Status));
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Equal(3, await s.Db.PointTransactions.CountAsync());
    });

    [Fact]
    public Task RefundApprovalAndSettlementSerializeAcrossManagersAtTheSourceLock() => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 100000, 120000);
        var manager = await s.Db.Users.SingleAsync(x => x.Role == Role.Manager && x.BranchId == s.Branch.Id);
        var service = Reversals(s, s.Admin);
        var requested = Ok(await service.RequestRefundAsync(new(new(booking.Id, null), 20000, "Thu thừa xác định",
            Version(booking.RowVersion), "request", Guid.NewGuid()), default));
        var id = requested.Receipt.RefundId!.Value;
        var resource = ManagementStore.Resource("Customer", booking.CustomerId);
        foreach (var target in new[] { RefundStatus.Approved, RefundStatus.Completed })
        {
            var row = Ok(await service.DetailAsync(id, default));
            var payout = target == RefundStatus.Completed ? CashPayout("CASH-RACE") : null;
            var reason = target == RefundStatus.Completed ? "Đã đối chiếu biên nhận" : null;
            var aObserver = new ObserveLock(resource);
            var bObserver = new ObserveLock(resource);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
            await LockAsync(s.Db, [resource], timeout.Token);
            var a = Reversals(s, s.Admin, aObserver)
                .ProcessRefundAsync(RefundChange(row, target, "admin", reason, payout), timeout.Token);
            var b = Reversals(s, manager, bObserver)
                .ProcessRefundAsync(RefundChange(row, target, "manager", reason, payout), timeout.Token);
            await Task.WhenAll(WaitForSqlLockAsync(s, aObserver, timeout.Token), WaitForSqlLockAsync(s, bObserver, timeout.Token));
            await blocker.CommitAsync(timeout.Token);
            var result = await Task.WhenAll(a, b);
            Assert.Single(result, value => value.IsSuccess);
            Assert.Single(result, value => value.Error?.Code == "BKG_STALE");
        }
        Assert.Single(await s.Db.Payments.Where(x => x.PaymentType == PaymentType.Refund).ToArrayAsync());
        Assert.Equal(100000, await s.Db.Bookings.Where(x => x.Id == booking.Id).Select(x => x.PaidAmount).SingleAsync());
        Assert.Single(await s.Db.AuditLogs.Where(x => x.Operation == "ApproveRefund").ToArrayAsync());
        Assert.Single(await s.Db.AuditLogs.Where(x => x.Operation == "SettleRefund").ToArrayAsync());
    });

    [Fact]
    public Task RefundAndCompletionWaitOnOneCustomerAndPreserveBothPointDeltas() => WithScenarioAsync(async s =>
    {
        var first = await ReadyToSettleAsync(s, 250000, 250000);
        var otherCourt = await s.Db.Courts.FirstAsync(x => x.BranchId == s.Branch.Id && x.Id != s.Court.Id);
        var second = await ReadyToSettleAsync(s, 250000, 250000, courtId: otherCourt.Id);
        var completed = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(first, "completedfirst", 0), SettlementOperation.CompleteBooking, default));
        var request = new RefundRequestInput(new(first.Id, null), 10000, "Đã xác minh hoàn điều chỉnh", completed.RowVersion,
            "pointsrefund", Guid.NewGuid(), "POINTS-REFUND-CORRECTION", true);
        var payout = await ApprovedPayoutAsync(Reversals(s, s.Admin), request, "points");
        var resource = ManagementStore.Resource("Customer", first.CustomerId);
        var aObserver = new ObserveLock(resource);
        var bObserver = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token);
        var reversing = Reversals(s, s.Admin, aObserver).ProcessRefundAsync(payout, timeout.Token);
        var completing = Lifecycle(s, bObserver).SettleAsync(SettlementRequest(second, "completedsecond", 0),
            SettlementOperation.CompleteBooking, timeout.Token);
        await Task.WhenAll(WaitForSqlLockAsync(s, aObserver, timeout.Token), WaitForSqlLockAsync(s, bObserver, timeout.Token));
        await blocker.CommitAsync(timeout.Token);
        Assert.Equal(-1, Ok(await reversing).Receipt.PointDelta);
        Assert.Equal(25, Ok(await completing).Settlement!.PointDelta);
        var ledger = await s.Db.PointTransactions.Where(x => x.CustomerId == first.CustomerId).SumAsync(x => x.Points);
        Assert.Equal(1649, ledger);
        Assert.Equal(ledger, await s.Db.Customers.Where(x => x.Id == first.CustomerId).Select(x => x.TotalPoints).SingleAsync());
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public Task PayoutRollsBackAllStagesAndRecoversCancellationAfterCommit(int stage) => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 250000, 250000);
        var completed = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(booking, "completed", 0), SettlementOperation.CompleteBooking, default));
        var request = new RefundRequestInput(new(booking.Id, null), 10000, "Điều chỉnh có chứng từ", completed.RowVersion,
            "rollbackpayout", Guid.NewGuid(), "ROLLBACK-POINTS", true);
        var service = Reversals(s, s.Admin);
        var payout = await ApprovedPayoutAsync(service, request, "rollback");
        var failed = await Reversals(s, s.Admin, new SqlFailureAfterSave(stage)).ProcessRefundAsync(payout, default);
        Assert.Equal("BKG_UNEXPECTED", failed.Error?.Code);
        Assert.Equal(RefundStatus.Approved, Ok(await service.DetailAsync(payout.RefundId, default)).Status);
        Assert.Equal(250000, await s.Db.Bookings.Where(x => x.Id == booking.Id).Select(x => x.PaidAmount).SingleAsync());
        Assert.Equal(25, await s.Db.PointTransactions.Where(x => x.BookingId == booking.Id).SumAsync(x => x.Points));
        Assert.False(await s.Db.Payments.AnyAsync(x => x.PaymentType == PaymentType.Refund));
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "SettleRefund"));

        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Reversals(s, s.Admin, new CancelAfterCommit(cancellation))
            .ProcessRefundAsync(payout, cancellation.Token));
        var recovered = Ok(await service.RecoverAsync("SettleRefund", null, null, payout.RefundId, BookingChannel.Counter,
            payout.RequestKey, default));
        Assert.True(recovered.IsReplay);
        Assert.Equal(-1, recovered.Receipt.PointDelta);
        Assert.Single(await s.Db.Payments.Where(x => x.PaymentType == PaymentType.Refund).ToArrayAsync());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CancellationCompetesWithDepositOrCheckInUnderTheSameCustomerLock(bool checkIn) => WithScenarioAsync(async s =>
    {
        var booking = await CreateLifecycleFixtureAsync(s);
        if (checkIn)
        {
            Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "paid"), 60000, PaymentMethod.Cash, default));
            booking = await s.Db.Bookings.AsNoTracking().SingleAsync();
            s.Clock.Now = new(booking.StartTime.AddSeconds(-1), TimeSpan.FromHours(7));
        }
        var resource = ManagementStore.Resource("Customer", booking.CustomerId);
        var aObserver = new ObserveLock(resource);
        var bObserver = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token);
        var cancel = Reversals(s, s.Admin, aObserver).CancelAsync(Mutation(booking, "cancelrace"), BookingChannel.Counter,
            "Khách yêu cầu", timeout.Token);
        var lifecycle = Lifecycle(s, bObserver);
        var action = checkIn ? lifecycle.CheckInAsync(Mutation(booking, "checkinrace"), timeout.Token) :
            lifecycle.RecordDepositAsync(Mutation(booking, "depositrace"), 60000, PaymentMethod.Cash, timeout.Token);
        await Task.WhenAll(WaitForSqlLockAsync(s, aObserver, timeout.Token), WaitForSqlLockAsync(s, bObserver, timeout.Token));
        await blocker.CommitAsync(timeout.Token);
        var cancelled = await cancel;
        var changed = await action;
        Assert.NotEqual(cancelled.IsSuccess, changed.IsSuccess);
        Assert.Equal("BKG_STALE", cancelled.IsSuccess ? changed.Error?.Code : cancelled.Error?.Code);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(cancelled.IsSuccess ? BookingStatus.Cancelled : checkIn ? BookingStatus.CheckedIn : BookingStatus.Confirmed, stored.Status);
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
    });

    private static SqlBookingReversals Reversals(Scenario s, User user, IInterceptor? interceptor = null)
    {
        var actor = Identity(user);
        return new(s.Management(actor, interceptor), actor, s.Clock);
    }

    private static string Version(byte[] version) => Convert.ToBase64String(version);
    private static BookingMutation Mutation(Booking booking, string key) => new(booking.Id, Version(booking.RowVersion), key, Guid.NewGuid());
    private static RefundMutation RefundChange(RefundDetails refund, RefundStatus target, string key, string? reason = null,
        PayoutEvidence? evidence = null) => new(refund.Id, target, refund.RowVersion, key, Guid.NewGuid(), reason, evidence);
    private static PayoutEvidence CashPayout(string reference) => new(PaymentMethod.Cash, reference, true, null, null);

    private static async Task<RefundMutation> ApprovedPayoutAsync(SqlBookingReversals service, RefundRequestInput request, string key)
    {
        var id = Ok(await service.RequestRefundAsync(request, default)).Receipt.RefundId!.Value;
        var pending = Ok(await service.DetailAsync(id, default));
        Ok(await service.ProcessRefundAsync(RefundChange(pending, RefundStatus.Approved, $"approve{key}"), default));
        return RefundChange(Ok(await service.DetailAsync(id, default)), RefundStatus.Completed, $"payout{key}",
            "Biên nhận đã xác minh", CashPayout($"CASH-{key}"));
    }
}
