using AeroZone.Application.Abstractions;
using AeroZone.Application;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task FinalSettlementReplaysPartialAndZeroPaymentCompletion() => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 198_000, 60_000);
        var partialRequest = SettlementRequest(booking, "finalpartial", 40_000);
        var partial = Ok(await Lifecycle(s).SettleAsync(partialRequest, SettlementOperation.CompleteBooking, default));
        Assert.Equal((BookingStatus.CheckedIn, 98_000m, false, 0),
            (partial.Status, partial.Balance.RemainingSettlement, partial.Settlement!.CompletedByRequest, partial.Settlement.PointDelta));
        Assert.Null(partial.Loyalty!.CompletedAt);
        Assert.Equal("BKG_STALE", (await Lifecycle(s).SettleAsync(partialRequest with
        {
            Mutation = partialRequest.Mutation with { RequestKey = "stalesettlement" }
        }, SettlementOperation.CompleteBooking, default)).Error?.Code);
        var final = Ok(await Lifecycle(s).SettleAsync(partialRequest with
        {
            Amount = 98_000, Mutation = partialRequest.Mutation with { RowVersion = partial.RowVersion, RequestKey = "finalfull" }
        }, SettlementOperation.CompleteBooking, default));
        Assert.Equal((BookingStatus.Completed, 198_000m, true, 19, 1619),
            (final.Status, final.Balance.NetPaid, final.Settlement!.CompletedByRequest, final.Settlement.PointDelta, final.Loyalty!.TotalPoints));
        Assert.Equal(booking.CheckedInAt, final.CheckedInAt);
        Assert.Equal(s.Clock.Now.DateTime, final.Loyalty.CompletedAt);

        var replay = Ok(await Lifecycle(s).SettleAsync(partialRequest, SettlementOperation.CompleteBooking, default));
        Assert.True(replay.IsReplay);
        Assert.Equal(partial.Settlement, replay.Settlement);
        Assert.Equal(partial.Payment, replay.Payment);
        Assert.Equal(final.RowVersion, replay.RowVersion);
        Assert.Equal(BookingStatus.Completed, replay.Status);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await Lifecycle(s).SettleAsync(partialRequest with { Amount = 39_000 },
            SettlementOperation.CompleteBooking, default)).Error?.Code);

        var zero = await ReadyToSettleAsync(s, 0, 0, 1140);
        var request = SettlementRequest(zero, "finalzero", 0);
        var completed = Ok(await Lifecycle(s).SettleAsync(request, SettlementOperation.CompleteBooking, default));
        Assert.Null(completed.Payment);
        Assert.Null(completed.Settlement!.PointTransactionId);
        Assert.Equal(BookingStatus.Completed, completed.Status);
        var recovered = Ok(await Lifecycle(s).RecoverSettlementAsync(zero.Id, "finalzero", SettlementOperation.CompleteBooking, default));
        Assert.Equal(completed with { IsReplay = true }, recovered);
        Assert.Equal(2, await s.Db.Payments.CountAsync(x => x.PaymentType == PaymentType.Final));
        Assert.Equal(1, await s.Db.PointTransactions.CountAsync(x => x.Kind == PointTransactionKind.Award));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public Task FinalSettlementRollsBackPaymentBookingPointsAndReceipt(int stage) => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 198_000, 60_000);
        var request = SettlementRequest(booking, "finalrollback", 138_000);
        var failed = await Lifecycle(s, new SqlFailureAfterSave(stage)).SettleAsync(request, SettlementOperation.CompleteBooking, default);
        Assert.Equal("BKG_UNEXPECTED", failed.Error?.Code);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id);
        Assert.Equal((BookingStatus.CheckedIn, 60_000m, (DateTime?)null), (stored.Status, stored.PaidAmount, stored.CompletedAt));
        Assert.Equal(booking.RowVersion, stored.RowVersion);
        Assert.Equal(1600, await s.Db.Customers.Where(x => x.Id == booking.CustomerId).Select(x => x.TotalPoints).SingleAsync());
        Assert.False(await s.Db.Payments.AnyAsync(x => x.PaymentType == PaymentType.Final));
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == booking.Id));
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CompleteBooking"));
        var fault = new AcknowledgementFault(afterCommit: true);
        var recovered = Ok(await Lifecycle(s, fault).SettleAsync(request, SettlementOperation.CompleteBooking, default));
        Assert.True(recovered.IsReplay);
        Assert.Equal(19, recovered.Settlement!.PointDelta);
        Assert.Equal(1, fault.CommitCalls);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Operation == "CompleteBooking"));
    });

    [Fact]
    public Task FinalSettlementZeroPaymentRollsBackAndRecoversCallerCancellation() => WithScenarioAsync(async s =>
    {
        var booking = await ReadyToSettleAsync(s, 10_000, 10_000);
        const SettlementOperation complete = SettlementOperation.CompleteBooking;
        var request = SettlementRequest(booking, "zerowithaward", 0);
        foreach (var stage in new[] { 1, 2 })
        {
            var failure = await Lifecycle(s, new SqlFailureAfterSave(stage)).SettleAsync(request, complete, default);
            Assert.Equal("BKG_UNEXPECTED", failure.Error?.Code);
            var unchanged = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id);
            Assert.Equal(booking.RowVersion, unchanged.RowVersion);
            Assert.Null(unchanged.CompletedAt);
            Assert.Equal(BookingStatus.CheckedIn, unchanged.Status);
            Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == booking.Id));
            Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CompleteBooking"));
        }
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Lifecycle(s, new CancelAfterCommit(cancellation))
            .SettleAsync(request, complete, cancellation.Token));
        var recovered = Ok(await Lifecycle(s).RecoverSettlementAsync(booking.Id, request.Mutation.RequestKey, complete, default));
        Assert.True(recovered.IsReplay);
        Assert.True(recovered.Settlement!.CompletedByRequest);
        Assert.Null(recovered.Payment);
        Assert.Equal(1, recovered.Settlement.PointDelta);
        Assert.Equal(1601, recovered.Loyalty!.TotalPoints);
        Assert.Equal(1, await s.Db.Payments.CountAsync());
        Assert.Equal(1, await s.Db.PointTransactions.CountAsync(x => x.BookingId == booking.Id));
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Operation == "CompleteBooking"));
    });

    [Fact]
    public Task FinalSettlementsContendOnCustomerAcrossActorsAndCourts() => WithScenarioAsync(async s =>
    {
        var root = await s.Db.MembershipTiers.SingleAsync(x => x.MinPoints == 0);
        var silver = await s.Db.MembershipTiers.SingleAsync(x => x.MinPoints == 500);
        s.Customer.TotalPoints = 480;
        s.Customer.MembershipTierId = root.Id;
        s.Db.PointTransactions.Add(new PointTransaction
        {
            CustomerId = s.Customer.Id, Kind = PointTransactionKind.Manual, Points = -1120, Reason = "Isolated fixture",
            AdjustmentKey = "Fixture:Manual:480", CreatedAt = s.Clock.Now.DateTime, CreatedByUserId = s.Admin.Id
        });
        await s.Db.SaveChangesAsync();
        var otherCourt = await s.Db.Courts.Where(x => x.BranchId == s.Branch.Id && x.Id != s.Court.Id).FirstAsync();
        var first = await ReadyToSettleAsync(s, 250_000, 0);
        var second = await ReadyToSettleAsync(s, 250_000, 0, courtId: otherCourt.Id);
        var resource = ManagementStore.Resource("Customer", s.Customer.Id);
        var firstObserver = new ObserveLock(resource);
        var secondObserver = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token);
        var a = Lifecycle(s, firstObserver).SettleAsync(SettlementRequest(first, "parallelfirst", 250_000),
            SettlementOperation.CompleteBooking, timeout.Token);
        var b = Lifecycle(s, secondObserver, s.Admin).SettleAsync(SettlementRequest(second, "parallelsecond", 250_000),
            SettlementOperation.CompleteBooking, timeout.Token);
        await Task.WhenAll(WaitForSqlLockAsync(s, firstObserver, timeout.Token), WaitForSqlLockAsync(s, secondObserver, timeout.Token));
        await blocker.CommitAsync(timeout.Token);
        var outcomes = (await Task.WhenAll(a, b)).Select(Ok).ToArray();
        Assert.Equal(new[] { 505, 530 }, outcomes.Select(x => x.Loyalty!.TotalPoints).Order().ToArray());
        Assert.All(outcomes, x =>
        {
            Assert.Equal(25, x.Settlement!.PointDelta);
            Assert.Equal(silver.Id, x.Loyalty!.MembershipTierId);
        });
        Assert.Single(outcomes, x => x.Settlement!.AwardedTierId == silver.Id);
        Assert.Equal(50, await s.Db.PointTransactions.Where(x => x.Kind == PointTransactionKind.Award).SumAsync(x => x.Points));
        Assert.Equal(2, await s.Db.Payments.CountAsync(x => x.PaymentType == PaymentType.Final));
        var persisted = await s.Db.Customers.AsNoTracking().SingleAsync(x => x.Id == s.Customer.Id);
        var total = await s.Db.PointTransactions.Where(x => x.CustomerId == persisted.Id).SumAsync(x => (long)x.Points);
        Assert.Equal((530, silver.Id), (persisted.TotalPoints, persisted.MembershipTierId));
        Assert.Equal(persisted.TotalPoints, total);
    });

    [Fact]
    public Task FinalSettlementWaitsForTierWriterAndReadsCommittedThreshold() => WithScenarioAsync(async s =>
    {
        var root = await s.Db.MembershipTiers.AsNoTracking().SingleAsync(x => x.MinPoints == 0);
        var silver = await s.Db.MembershipTiers.AsNoTracking().SingleAsync(x => x.MinPoints == 500);
        s.Customer.MembershipTierId = root.Id;
        s.Customer.TotalPoints = 480;
        s.Db.PointTransactions.Add(new PointTransaction
        {
            CustomerId = s.Customer.Id, Kind = PointTransactionKind.Manual, Points = -1120, Reason = "Isolated fixture",
            AdjustmentKey = "Fixture:TierWriter:480", CreatedAt = s.Clock.Now.DateTime, CreatedByUserId = s.Admin.Id
        });
        await s.Db.SaveChangesAsync();
        var booking = await ReadyToSettleAsync(s, 250_000, 0);
        booking.DiscountPercent = 10;
        booking.OriginalAmount = 277_778;
        await s.Db.SaveChangesAsync();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var hold = new HoldAfterSave(1);
        var writer = new TierAdministration(s.Management(Identity(s.Admin), hold));
        var write = writer.SaveAsync(silver.Id, new(silver.Name, 520, silver.DiscountPercent, silver.Description),
            silver.RowVersion, Guid.NewGuid(), ct);
        var observer = new ObserveLock(SystemConfigurationLocks.Tiers);
        Task<Result<BookingLifecycleResult>> completion;
        try
        {
            await hold.Entered.Task.WaitAsync(ct);
            completion = Lifecycle(s, observer).SettleAsync(SettlementRequest(booking, "tierwriter", 250_000),
                SettlementOperation.CompleteBooking, ct);
            await WaitForSqlLockAsync(s, observer, ct);
            Assert.False(completion.IsCompleted);
        }
        finally { hold.Release.TrySetResult(); }
        Assert.True((await write).IsSuccess);
        var result = Ok(await completion);
        Assert.Equal((505, root.Id), (result.Loyalty!.TotalPoints, result.Loyalty.MembershipTierId));
        Assert.Null(result.Settlement!.AwardedTierId);
        var persisted = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id);
        Assert.Equal((10m, 250_000m), (persisted.DiscountPercent, persisted.FinalAmount));
    });

    [Fact]
    public Task FinalSettlementCompletedAdjustmentPreservesHistoryAndReusesSignedLoyalty() => WithScenarioAsync(async s =>
    {
        var manager = await s.Db.Users.SingleAsync(x => x.Username == "manager1");
        var booking = await ReadyToSettleAsync(s, 250_000, 60_000);
        var completion = Ok(await Lifecycle(s, user: manager).SettleAsync(SettlementRequest(booking, "sameoperationkey", 190_000),
            SettlementOperation.CompleteBooking, default));
        s.Db.ChangeTracker.Clear();
        booking = await s.Db.Bookings.SingleAsync(x => x.Id == booking.Id);
        var settledAt = booking.CompletedAt!.Value.AddMinutes(1);
        var customerResource = ManagementStore.Resource("Customer", booking.CustomerId);
        await using (var tx = await s.Db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            await LockAsync(s.Db, [SystemConfigurationLocks.Tiers], default, shared: true);
            await LockAsync(s.Db, [customerResource], default);
            foreach (var amount in new[] { 9_000, 11_000 })
            {
                var refundPayment = new Payment
                {
                    BookingId = booking.Id, Amount = amount, PaymentType = PaymentType.Refund, PaymentMethod = PaymentMethod.Cash,
                    PaymentTime = settledAt, CreatedByUserId = s.Admin.Id, ReferenceCode = $"fixture-refund-{amount}"
                };
                s.Db.Payments.Add(refundPayment);
                await s.Db.SaveChangesAsync();
                s.Db.RefundRequests.Add(new RefundRequest
                {
                    BookingId = booking.Id, PaymentId = refundPayment.Id, Amount = amount, Status = RefundStatus.Completed,
                    Reason = "Isolated settled refund fixture", RequestedAt = settledAt, RequestedByUserId = s.Admin.Id,
                    ApprovedAt = settledAt, ApprovedByUserId = s.Admin.Id, ResolvedAt = settledAt, ResolvedByUserId = s.Admin.Id,
                    SettledAt = settledAt, RefundMethod = PaymentMethod.Cash, ReferenceCode = refundPayment.ReferenceCode
                });
                booking.PaidAmount -= refundPayment.Amount;
                var postRefund = new BookingDepositPlan(booking.Status, new(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, 0));
                var negative = Ok(await BookingLoyalty.ReadAsync(s.Db, booking, postRefund, initiallyCompleting: false, default));
                Assert.Equal(-1, negative.Delta);
                Assert.Equal(negative.CurrentTier.Id, negative.NextTier.Id);
                BookingLoyalty.Apply(s.Db, booking, negative, s.Admin.Id, settledAt, initial: false,
                    $"Fixture:Refund:{refundPayment.Id}", "Isolated settled refund fixture");
                await s.Db.SaveChangesAsync();
                settledAt = settledAt.AddSeconds(1);
            }
            var afterRefund = new BookingDepositPlan(booking.Status, new(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, 0));
            var unchanged = Ok(await BookingLoyalty.ReadAsync(s.Db, booking, afterRefund, initiallyCompleting: false, default));
            Assert.Equal(0, unchanged.Delta);
            Assert.Null(BookingLoyalty.Apply(s.Db, booking, unchanged, s.Admin.Id, settledAt, initial: false, "Unused", "No delta"));
            await tx.CommitAsync();
        }

        s.Clock.Now = new(settledAt.AddMinutes(2), TimeSpan.FromHours(7));
        var request = SettlementRequest(booking, "sameoperationkey", 10_000) with
        {
            Evidence = new(true, null, null, "fixture-cash-receipt", null, null), Reason = "Supplemental verified cash receipt"
        };
        const SettlementOperation adjustment = SettlementOperation.AdjustCompletedPayment;
        Assert.Equal("BKG_FORBIDDEN", (await Lifecycle(s).SettleAsync(request, adjustment, default)).Error?.Code);
        Assert.Equal("PAY_EXCEEDS", (await Lifecycle(s, user: s.Admin).SettleAsync(request with { Amount = 20_001 },
            adjustment, default)).Error?.Code);
        Assert.Equal("BKG_UNEXPECTED", (await Lifecycle(s, new SqlFailureAfterSave(3), s.Admin).SettleAsync(request, adjustment, default)).Error?.Code);
        Assert.Equal(230_000, await s.Db.Bookings.Where(x => x.Id == booking.Id).Select(x => x.PaidAmount).SingleAsync());
        var corrected = Ok(await Lifecycle(s, user: manager).SettleAsync(request, adjustment, default));
        Assert.Equal((BookingStatus.Completed, 240_000m, 1, 1624),
            (corrected.Status, corrected.Balance.PaidAmount, corrected.Settlement!.PointDelta, corrected.Loyalty!.TotalPoints));
        Assert.Equal(completion.Loyalty!.CompletedAt, corrected.Loyalty.CompletedAt);
        Assert.Equal(completion.CheckedInAt, corrected.CheckedInAt);
        Assert.False(corrected.Settlement.CompletedByRequest);
        Assert.Equal(corrected with { IsReplay = true }, Ok(await Lifecycle(s, user: manager)
            .RecoverSettlementAsync(booking.Id, request.Mutation.RequestKey, adjustment, default)));
        var oldReceipt = Ok(await Lifecycle(s, user: manager)
            .RecoverSettlementAsync(booking.Id, request.Mutation.RequestKey, SettlementOperation.CompleteBooking, default));
        Assert.Equal(completion.Settlement, oldReceipt.Settlement);
        Assert.Equal(completion.Payment, oldReceipt.Payment);
        Assert.Equal("BKG_FORBIDDEN", (await Lifecycle(s).RecoverSettlementAsync(booking.Id, request.Mutation.RequestKey,
            adjustment, default)).Error?.Code);
        Assert.Equal(1, await s.Db.PointTransactions.CountAsync(x => x.BookingId == booking.Id && x.Kind == PointTransactionKind.Award));
        Assert.Equal(new[] { 25, -1, -1, 1 }, await s.Db.PointTransactions.Where(x => x.BookingId == booking.Id)
            .OrderBy(x => x.Id).Select(x => x.Points).ToArrayAsync());
        var small = request with
        {
            Mutation = request.Mutation with { RequestKey = "correctionzerodelta", RowVersion = corrected.RowVersion },
            Amount = 9_999,
            Evidence = request.Evidence! with { ReferenceCode = "fixture-second-cash-receipt" }
        };
        var noDelta = Ok(await Lifecycle(s, user: manager).SettleAsync(small, adjustment, default));
        Assert.Equal((249_999m, 9_999m, 0, 1624),
            (noDelta.Balance.PaidAmount, noDelta.Payment!.Amount, noDelta.Settlement!.PointDelta, noDelta.Loyalty!.TotalPoints));
        Assert.Null(noDelta.Settlement.PointTransactionId);
        Assert.Equal(4, await s.Db.PointTransactions.CountAsync(x => x.BookingId == booking.Id));
        var verifier = new DatabaseVerifier(new PasswordHasher());
        await verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false);
        var invalid = await s.Db.Customers.SingleAsync(x => x.Id == booking.CustomerId);
        await s.Db.Entry(invalid).ReloadAsync();
        invalid.TotalPoints++;
        await s.Db.SaveChangesAsync();
        Assert.Contains("differ from the ledger", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false))).Message);
        invalid.TotalPoints--;
        var ledgerRow = await s.Db.PointTransactions.SingleAsync(x => x.Id == corrected.Settlement.PointTransactionId);
        ledgerRow.Points++;
        invalid.TotalPoints++;
        await s.Db.SaveChangesAsync();
        Assert.Contains("current contribution", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false))).Message);
    });

    [Fact]
    public Task FinalSettlementSeparatesOpenRefundsAndAnonymousPoints() => WithScenarioAsync(async s =>
    {
        var blocked = await ReadyToSettleAsync(s, 10_000, 10_000);
        var overpaid = await ReadyToSettleAsync(s, 10_000, 11_000, 1140);
        s.Db.RefundRequests.AddRange(new RefundRequest
        {
            BookingId = blocked.Id, Amount = 1_000, Status = RefundStatus.Pending, Reason = "Fixture",
            RequestedAt = s.Clock.Now.DateTime, RequestedByUserId = s.Staff.Id
        }, new RefundRequest
        {
            BookingId = overpaid.Id, Amount = 1_000, Status = RefundStatus.Approved, Reason = "Fixture",
            RequestedAt = s.Clock.Now.DateTime, RequestedByUserId = s.Staff.Id,
            ApprovedAt = s.Clock.Now.DateTime, ApprovedByUserId = s.Admin.Id
        });
        overpaid.BookingType = BookingType.WalkIn;
        await s.Db.SaveChangesAsync();
        Assert.Equal("PAY_INVALID_STATE", (await Lifecycle(s).SettleAsync(SettlementRequest(blocked, "blockednet", 0),
            SettlementOperation.CompleteBooking, default)).Error?.Code);
        var complete = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(overpaid, "sufficientnet", 0),
            SettlementOperation.CompleteBooking, default));
        Assert.Null(complete.Payment);
        Assert.Equal(10_000, complete.Balance.NetPaid);
        Assert.Equal(1, complete.Settlement!.PointDelta);

        var anonymous = await ReadyToSettleAsync(s, 10_000, 0, 1260);
        anonymous.CustomerId = await s.Db.Customers.Where(x => x.IsWalkIn).Select(x => x.Id).SingleAsync();
        anonymous.BookingType = BookingType.WalkIn;
        await s.Db.SaveChangesAsync();
        var result = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(anonymous, "anonymousfinish", 10_000),
            SettlementOperation.CompleteBooking, default));
        Assert.Equal(0, result.Settlement!.PointDelta);
        Assert.Equal(0, result.Loyalty!.TotalPoints);
        Assert.Equal(2, await s.Db.RefundRequests.CountAsync(x => x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved));
    });

    [Fact]
    public Task FinalSettlementSharesManualTransferIdentityWithDepositsAndOtherFinals() => WithScenarioAsync(async s =>
    {
        var depositBooking = await CreateLifecycleFixtureAsync(s);
        var branch = await s.Db.Branches.AsNoTracking().SingleAsync(x => x.Id == s.Branch.Id);
        var branches = new BranchManagement(s.Management(Identity(s.Admin)));
        Assert.True((await branches.SetBankAsync(branch.Id, new("Fixture", "123456", "00123456", "Test account", false),
            branch.RowVersion, Guid.NewGuid(), default)).IsSuccess);
        branch = await s.Db.Branches.AsNoTracking().SingleAsync(x => x.Id == s.Branch.Id);
        Assert.True((await branches.SetBankAsync(branch.Id, new("Fixture", "654321", "00654321", "Test account", false),
            branch.RowVersion, Guid.NewGuid(), default)).IsSuccess);
        var evidence = new DepositEvidence(true, "123456", "00 12-3456", "Case  Deposit", null, null);
        var deposit = SettlementRequest(depositBooking, "manualdeposit", 60_000);
        Assert.True((await Lifecycle(s).RecordDepositAsync(deposit.Mutation, deposit.Amount, PaymentMethod.BankTransfer,
            default, evidence)).IsSuccess);
        var first = await ReadyToSettleAsync(s, 50_000, 0, 1140);
        var second = await ReadyToSettleAsync(s, 50_000, 0, 1260);
        var transfer = SettlementRequest(first, "sameasdeposit", 10_000) with
        {
            Method = PaymentMethod.BankTransfer, Evidence = evidence with { ReferenceCode = " Case  Deposit " }
        };
        const SettlementOperation complete = SettlementOperation.CompleteBooking;
        Assert.Equal("PAY_DUPLICATE_TRANSFER", (await Lifecycle(s).SettleAsync(transfer, complete, default)).Error?.Code);
        var bankTime = s.Clock.Now.AddMinutes(-3);
        var historical = evidence with { ReferenceCode = "case  Deposit", ActualReceivedAt = bankTime, BackdateReason = "DelayedEntry" };
        Assert.Equal("PAY_EVIDENCE_TIME", (await Lifecycle(s).SettleAsync(transfer with { Evidence = historical }, complete, default)).Error?.Code);
        var exact = Ok(await Lifecycle(s, user: s.Admin).SettleAsync(transfer with { Evidence = historical }, complete, default));
        Assert.Equal(bankTime.DateTime, exact.Payment!.ReceivedAt);
        var third = await ReadyToSettleAsync(s, 50_000, 0, 1320);
        var resource = ManagementStore.Resource("Branch", s.Branch.Id);
        var firstObserver = new ObserveLock(resource);
        var secondObserver = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token, shared: true);
        var identical = evidence with { ReferenceCode = "unique-final" };
        var a = Lifecycle(s, firstObserver).SettleAsync(SettlementRequest(second, "finalfirst", 20_000) with
            { Method = PaymentMethod.BankTransfer, Evidence = identical }, complete, timeout.Token);
        var b = Lifecycle(s, secondObserver, s.Admin).SettleAsync(SettlementRequest(third, "finalsecond", 21_000) with
            { Method = PaymentMethod.BankTransfer, Evidence = identical }, complete, timeout.Token);
        await Task.WhenAll(WaitForSqlLockAsync(s, firstObserver, timeout.Token), WaitForSqlLockAsync(s, secondObserver, timeout.Token));
        await blocker.CommitAsync(timeout.Token);
        var outcomes = await Task.WhenAll(a, b);
        Assert.Single(outcomes, x => x.IsSuccess);
        Assert.Equal("PAY_DUPLICATE_TRANSFER", Assert.Single(outcomes, x => !x.IsSuccess).Error?.Code);
        Assert.Equal(1, await s.Db.Payments.CountAsync(x => x.ReferenceCode == identical.ReferenceCode));
        Assert.False(await s.Db.Payments.AnyAsync(x => x.BankTransactionId != null));
        Assert.False(await s.Db.BankTransactions.AnyAsync());

        var payRef = await ReadyToSettleAsync(s, 50_000, 0, 900);
        payRef.Channel = BookingChannel.Online;
        payRef.CreatedByUserId = s.CustomerUser.Id;
        payRef.ContactPhone = s.Customer.PhoneNumber;
        payRef.PayRef = "AZ01234567";
        payRef.BankBinSnapshot = "654321";
        payRef.BankAccountNumberSnapshot = "00654321";
        payRef.BankNameSnapshot = "Fixture";
        payRef.BankAccountNameSnapshot = "Test account";
        payRef.DepositDeadlineAt = payRef.CreatedAt.AddHours(2);
        payRef.HoldExpiresAt = payRef.CreatedAt.AddHours(3);
        await s.Db.SaveChangesAsync();
        var payRefRequest = SettlementRequest(payRef, "payrefprotected", 10_000);
        Assert.Equal("PAY_INVALID_STATE", (await Lifecycle(s).SettleAsync(payRefRequest with
        {
            Method = PaymentMethod.BankTransfer, Evidence = evidence with { ReferenceCode = "additional-verified" }
        }, complete, default)).Error?.Code);
        Assert.True((await Lifecycle(s).SettleAsync(payRefRequest, complete, default)).IsSuccess);
    });

    private static BookingSettlement SettlementRequest(Booking booking, string key, decimal amount) =>
        new(new(booking.Id, Convert.ToBase64String(booking.RowVersion), key, Guid.NewGuid()), amount,
            amount > 0 ? PaymentMethod.Cash : null);

    private static async Task<Booking> ReadyToSettleAsync(Scenario s, decimal final, decimal paid, int start = 990, int? courtId = null)
    {
        var row = Stored(s, courtId ?? s.Court.Id, start, start + 60, BookingStatus.CheckedIn);
        row.OriginalAmount = row.FinalAmount = final;
        row.PaidAmount = paid;
        row.CheckedInAt = row.StartTime;
        s.Clock.Now = new(row.StartTime.AddMinutes(5), TimeSpan.FromHours(7));
        s.Db.Bookings.Add(row);
        await s.Db.SaveChangesAsync();
        if (paid > 0)
        {
            s.Db.Payments.Add(new Payment { BookingId = row.Id, Amount = paid, PaymentMethod = PaymentMethod.Cash,
                PaymentType = PaymentType.Deposit, PaymentTime = row.CreatedAt, CreatedByUserId = s.Staff.Id });
            await s.Db.SaveChangesAsync();
        }
        return row;
    }
}
