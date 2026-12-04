using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task CashDepositsAndCheckInPersistAndReplayAcrossRowVersions() => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        var service = Lifecycle(s);
        var initial = new BookingMutation(created.Id, Convert.ToBase64String(created.RowVersion), "depositone", Guid.NewGuid());
        var partial = Ok(await service.RecordDepositAsync(initial, 20_000, PaymentMethod.Cash, default));
        Assert.Equal((BookingStatus.Pending, 20_000m, 40_000m),
            (partial.Status, partial.Balance.PaidAmount, partial.Balance.RemainingDeposit));
        Assert.NotEqual(initial.RowVersion, partial.RowVersion);
        Assert.Equal("BKG_STALE", (await service.RecordDepositAsync(initial with { RequestKey = "stalekey" },
            1, PaymentMethod.Cash, default)).Error?.Code);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await service.RecordDepositAsync(initial, 20_001, PaymentMethod.Cash, default)).Error?.Code);

        var second = initial with { RowVersion = partial.RowVersion, RequestKey = "depositsecond", CorrelationId = Guid.NewGuid() };
        var confirmed = Ok(await service.RecordDepositAsync(second, 40_000, PaymentMethod.Cash, default));
        Assert.Equal((BookingStatus.Confirmed, 60_000m, 138_000m),
            (confirmed.Status, confirmed.Balance.PaidAmount, confirmed.Balance.MaximumCollectible));
        var replay = Ok(await Lifecycle(s).RecordDepositAsync(initial, 20_000, PaymentMethod.Cash, default));
        Assert.True(replay.IsReplay);
        Assert.Equal(partial.Payment, replay.Payment);
        Assert.Equal(confirmed.Balance, replay.Balance);

        await s.SetSettingsAsync(("NoShowGraceMinutes", "0"));
        s.Clock.Now = new(created.StartTime.AddMinutes(10), TimeSpan.FromHours(7));
        // The same textual key is independent for CheckInBooking and RecordDeposit.
        var arrival = initial with { RowVersion = confirmed.RowVersion, CorrelationId = Guid.NewGuid() };
        var arrived = Ok(await Lifecycle(s).CheckInAsync(arrival, default));
        Assert.Equal(BookingStatus.CheckedIn, arrived.Status);
        Assert.Equal(s.Clock.Now.DateTime, arrived.CheckedInAt);
        Assert.NotEqual(arrival.RowVersion, arrived.RowVersion);
        s.Clock.Now = s.Clock.Now.AddMinutes(2);
        Assert.Equal(arrived with { IsReplay = true }, Ok(await Lifecycle(s).CheckInAsync(arrival, default)));
        Assert.Equal("BKG_INVALID_STATE", (await service.CheckInAsync(arrival with { RowVersion = arrived.RowVersion,
            RequestKey = "newcheckin" }, default)).Error?.Code);

        var row = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        Assert.Equal(created.ContactName, row.ContactName);
        Assert.Equal((created.FinalAmount, created.DepositAmount, created.PriceRevision),
            (row.FinalAmount, row.DepositAmount, row.PriceRevision));
        var payments = await s.Db.Payments.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(new[] { 20_000m, 40_000m }, payments.Select(x => x.Amount));
        Assert.All(payments, x =>
        {
            Assert.Equal(PaymentMethod.Cash, x.PaymentMethod);
            Assert.Equal(PaymentType.Deposit, x.PaymentType);
            Assert.Equal(s.Staff.Id, x.CreatedByUserId);
            Assert.Null(x.BankBinSnapshot);
            Assert.Null(x.BankAccountNumberSnapshot);
            Assert.Null(x.BankTransactionId);
        });
        Assert.Equal(row.PaidAmount, payments.Sum(x => x.Amount));
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.Operation == "RecordDeposit"));
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Operation == "CheckInBooking"));
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.Empty(await s.Db.BankTransactions.ToArrayAsync());
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public Task LifecycleCashLedgerAndReceiptRollBackTogether(int stage) => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        var request = new BookingMutation(created.Id, Convert.ToBase64String(created.RowVersion), "atomic", Guid.NewGuid());
        var denied = await Lifecycle(s, new SqlFailureAfterSave(stage)).RecordDepositAsync(request, 60_000, PaymentMethod.Cash, default);
        Assert.Equal("BKG_UNEXPECTED", denied.Error?.Code);
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
        Assert.Empty(await s.Db.AuditLogs.Where(x => x.Operation == "RecordDeposit").ToArrayAsync());
        var unchanged = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        Assert.Equal(0, unchanged.PaidAmount);
        Assert.Equal(BookingStatus.Pending, unchanged.Status);
        Assert.Equal(created.RowVersion, unchanged.RowVersion);
        Assert.True((await Lifecycle(s).RecordDepositAsync(request, 60_000, PaymentMethod.Cash, default)).IsSuccess);
    });

    [Fact]
    public Task LifecycleDepositRecoversRealCommitAndCallerCancellation() => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        var request = new BookingMutation(created.Id, Convert.ToBase64String(created.RowVersion), "ackfault", Guid.NewGuid());
        var fault = new AcknowledgementFault(afterCommit: true);
        var recovered = Ok(await Lifecycle(s, fault).RecordDepositAsync(request, 15_000, PaymentMethod.Cash, default));
        Assert.True(recovered.IsReplay);
        Assert.Equal(1, fault.CommitCalls);
        Assert.Equal(2, fault.Leases.Distinct().Count());

        using var cancellation = new CancellationTokenSource();
        var another = request with { RowVersion = recovered.RowVersion, RequestKey = "cancelack", CorrelationId = Guid.NewGuid() };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Lifecycle(s, new CancelAfterCommit(cancellation))
            .RecordDepositAsync(another, 45_000, PaymentMethod.Cash, cancellation.Token));
        var replay = Ok(await Lifecycle(s).RecordDepositAsync(another, 45_000, PaymentMethod.Cash, default));
        Assert.True(replay.IsReplay);
        Assert.Equal(60_000m, replay.Balance.PaidAmount);
        Assert.Equal(2, await s.Db.Payments.CountAsync());
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.DepositRecorded" && x.Outcome == AuditOutcome.Succeeded));
        Assert.Equal(0, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.DepositRecorded" && x.Outcome != AuditOutcome.Succeeded));
    });

    [Fact]
    public Task LifecycleFinancialRequestsSerializeAndPreserveAppendOnlyGrants() => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        var request = new BookingMutation(created.Id, Convert.ToBase64String(created.RowVersion), "dupe", Guid.NewGuid());
        var overpayment = await Lifecycle(s).RecordDepositAsync(request, 198_001, PaymentMethod.Cash, default);
        Assert.Equal("PAY_EXCEEDS", overpayment.Error?.Code);
        var outcomes = await Task.WhenAll(
            Lifecycle(s).RecordDepositAsync(request, 198_000, PaymentMethod.Cash, default),
            Lifecycle(s).RecordDepositAsync(request, 198_000, PaymentMethod.Cash, default),
            Lifecycle(s).RecordDepositAsync(request with { RequestKey = "competitor" }, 198_000, PaymentMethod.Cash, default));
        Assert.Equal(1, outcomes.Count(x => x.IsSuccess && x.Data is { IsReplay: false }));
        Assert.All(outcomes.Where(x => x.IsSuccess), result => Assert.Equal(198_000, result.Data!.Balance.PaidAmount));
        Assert.Equal("BKG_STALE", (await Lifecycle(s).RecordDepositAsync(request with { RequestKey = "afterrace" },
            1, PaymentMethod.Cash, default)).Error?.Code);
        Assert.Equal(1, await s.Db.Payments.CountAsync());
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Operation == "RecordDeposit"));

        await using var connection = new SqlConnection(s.Runtime);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE dbo.Payments SET Amount = 1 WHERE 1=0", "DELETE FROM dbo.Payments WHERE 1=0",
            "UPDATE dbo.Bookings SET ContactName = 'forbidden' WHERE 1=0", "UPDATE dbo.Bookings SET FinalAmount = 0 WHERE 1=0",
            "UPDATE dbo.RefundRequests SET Amount = 1 WHERE 1=0", "UPDATE dbo.BankTransactions SET AppliedAmount = 0 WHERE 1=0"
        })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number, new[] { 229, 230 });
        }
    });

    [Fact]
    public Task VerifiedManualTransferIsUniqueAcrossBookingsAndActorScopes() => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        var court = await s.Db.Courts.AsNoTracking().Where(x => x.BranchId == s.Branch.Id && x.Id != s.Court.Id).FirstAsync();
        var second = await CreateLifecycleFixtureAsync(s, court.Id);
        s.Clock.Now = s.Clock.Now.AddMinutes(10);
        var branch = await s.Db.Branches.AsNoTracking().SingleAsync(x => x.Id == s.Branch.Id);
        var branches = new BranchManagement(s.Management(Identity(s.Admin)));
        Assert.True((await branches.SetBankAsync(branch.Id, new("Fixture", "123456", "00123456", "Test account", false),
            branch.RowVersion, Guid.NewGuid(), default)).IsSuccess);
        branch = await s.Db.Branches.AsNoTracking().SingleAsync(x => x.Id == s.Branch.Id);
        Assert.True((await branches.SetBankAsync(branch.Id, new("Fixture", "654321", "00654321", "Test account", false),
            branch.RowVersion, Guid.NewGuid(), default)).IsSuccess);

        var firstInput = new BookingMutation(created.Id, Convert.ToBase64String(created.RowVersion), "transferfirst", Guid.NewGuid());
        var secondInput = new BookingMutation(second.Id, Convert.ToBase64String(second.RowVersion), "transfersecond", Guid.NewGuid());
        var evidence = new DepositEvidence(true, "123456", "00 12-3456", "FIXTURE-0001", null, null);
        var invalid = await Lifecycle(s).RecordDepositAsync(firstInput, 60_000, PaymentMethod.BankTransfer, default,
            evidence with { OperatorVerified = false });
        Assert.Equal("PAY_BANK_EVIDENCE", invalid.Error?.Code);
        var badTime = await Lifecycle(s).RecordDepositAsync(firstInput, 60_000, PaymentMethod.BankTransfer, default,
            evidence with { ActualReceivedAt = s.Clock.Now.AddMinutes(-1), BackdateReason = "DelayedEntry" });
        Assert.Equal("PAY_EVIDENCE_TIME", badTime.Error?.Code);
        var invalidAccount = await Lifecycle(s).RecordDepositAsync(firstInput, 60_000, PaymentMethod.BankTransfer, default,
            evidence with { AccountNumber = "333333" });
        Assert.Equal("PAY_BANK_EVIDENCE", invalidAccount.Error?.Code);

        var manager = await s.Db.Users.SingleAsync(x => x.Username == "manager1");
        var occurred = s.Clock.Now.AddMinutes(-5).ToUniversalTime();
        var historical = evidence with { AccountNumber = "00123456", ActualReceivedAt = occurred, BackdateReason = "ReceiptReconciled" };
        var beforeBooking = await Lifecycle(s, user: manager).RecordDepositAsync(secondInput, 60_000, PaymentMethod.BankTransfer,
            default, historical with { ActualReceivedAt = occurred.AddHours(-1) });
        Assert.Equal("PAY_EVIDENCE_TIME", beforeBooking.Error?.Code);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var branchResource = ManagementStore.Resource("Branch", s.Branch.Id);
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await AeroZone.Infrastructure.Security.SqlAuthenticationService.LockAsync(s.Db, [branchResource], timeout.Token);
        var firstWait = new ObserveLock(branchResource);
        var secondWait = new ObserveLock(branchResource);
        var requests = Task.WhenAll(
            Lifecycle(s, firstWait).RecordDepositAsync(firstInput, 60_000, PaymentMethod.BankTransfer, timeout.Token, evidence),
            Lifecycle(s, secondWait, manager).RecordDepositAsync(secondInput, 60_001, PaymentMethod.BankTransfer, timeout.Token, historical));
        try
        {
            await Task.WhenAll(WaitForSqlLockAsync(s, firstWait, timeout.Token), WaitForSqlLockAsync(s, secondWait, timeout.Token));
        }
        finally
        {
            await blocker.RollbackAsync(CancellationToken.None);
        }
        var outcomes = await requests;
        Assert.Single(outcomes, x => x.IsSuccess);
        Assert.Equal("PAY_DUPLICATE_TRANSFER", Assert.Single(outcomes, x => !x.IsSuccess).Error?.Code);
        var row = Assert.Single(await s.Db.Payments.AsNoTracking().ToArrayAsync());
        Assert.Equal(("123456", "00123456", "FIXTURE-0001"), (row.BankBinSnapshot, row.BankAccountNumberSnapshot, row.ReferenceCode));
        Assert.Null(row.BankTransactionId);
        Assert.Empty(await s.Db.BankTransactions.ToArrayAsync());
        Assert.Equal("PAY_RECEIPT_MISSING", (await Lifecycle(s, user: manager).RecoverDepositAsync(firstInput.BookingId,
            firstInput.RequestKey, default)).Error?.Code);

        var successAudit = await s.Db.AuditLogs.AsNoTracking().SingleAsync(x => x.Operation == "RecordDeposit");
        Assert.DoesNotContain("00123456", successAudit.NewValues!);
        Assert.DoesNotContain("FIXTURE-0001", successAudit.ResultJson!);
        Assert.Equal(s.Clock.Now.DateTime, successAudit.CreatedAt);
        Assert.Equal(row.CreatedByUserId == manager.Id ? occurred.ToOffset(TimeSpan.FromHours(7)).DateTime : s.Clock.Now.DateTime, row.PaymentTime);

        var untouched = row.BookingId == created.Id ? secondInput : firstInput;
        Assert.Equal("PAY_DUPLICATE_TRANSFER", (await Lifecycle(s, user: manager).RecordDepositAsync(untouched,
            20_000, PaymentMethod.BankTransfer, default, historical with { ReferenceCode = " FIXTURE-0001 " })).Error?.Code);
        var backdated = Ok(await Lifecycle(s, user: manager).RecordDepositAsync(untouched with { RequestKey = "managerbackdate" },
            20_000, PaymentMethod.BankTransfer, default, historical with { ReferenceCode = "fixture-0001" }));
        Assert.Equal(occurred.ToOffset(TimeSpan.FromHours(7)).DateTime, backdated.Payment!.ReceivedAt);
        Assert.Equal(new[] { "FIXTURE-0001", "fixture-0001" }, await s.Db.Payments.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => x.ReferenceCode).ToArrayAsync());
    });

    [Fact]
    public Task LifecycleUsesOpenRefundsForNetAndRejectsInconsistentLedger() => WithScenarioAsync(async s =>
    {
        var created = await CreateLifecycleFixtureAsync(s);
        s.Clock.Now = s.Clock.Now.AddMinutes(10);
        var item = await s.Db.Bookings.SingleAsync(x => x.Id == created.Id);
        var recordedAt = s.Clock.Now.DateTime.AddMinutes(-5);
        item.PaidAmount = 50_000;
        s.Db.Payments.Add(new() { BookingId = item.Id, Amount = 50_000, PaymentType = PaymentType.Deposit,
            PaymentMethod = PaymentMethod.Cash, PaymentTime = recordedAt, CreatedByUserId = s.Staff.Id });
        s.Db.RefundRequests.Add(new() { BookingId = item.Id, Amount = 10_000, Status = RefundStatus.Approved,
            Reason = "Fixture open obligation", RequestedAt = recordedAt, RequestedByUserId = s.Staff.Id,
            ApprovedAt = recordedAt.AddMinutes(1), ApprovedByUserId = s.Admin.Id });
        await s.Db.SaveChangesAsync();
        BookingMutation Request(string key) => new(item.Id, Convert.ToBase64String(item.RowVersion), key, Guid.NewGuid());
        Assert.Equal("PAY_EXCEEDS", (await Lifecycle(s).RecordDepositAsync(Request("refundcap"), 148_001,
            PaymentMethod.Cash, default)).Error?.Code);
        item.PaidAmount = 50_001;
        await s.Db.SaveChangesAsync();
        Assert.Equal("PAY_LEDGER_INCONSISTENT", (await Lifecycle(s).RecordDepositAsync(Request("ledgererror"), 20_000,
            PaymentMethod.Cash, default)).Error?.Code);
        var verifier = new DatabaseVerifier(new PasswordHasher());
        var inconsistent = await Assert.ThrowsAsync<InvalidOperationException>(() => verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false));
        Assert.Contains("differs from its payment ledger", inconsistent.Message);
        item.PaidAmount = 50_000;
        await s.Db.SaveChangesAsync();
        var result = Ok(await Lifecycle(s).RecordDepositAsync(Request("netdeposit"), 20_000, PaymentMethod.Cash, default));
        Assert.Equal((BookingStatus.Confirmed, 70_000m, 10_000m, 60_000m),
            (result.Status, result.Balance.PaidAmount, result.Balance.ReservedRefund, result.Balance.NetPaid));
        var refund = Assert.Single(await s.Db.RefundRequests.AsNoTracking().ToArrayAsync());
        Assert.Equal(RefundStatus.Approved, refund.Status);
        Assert.Equal(10_000m, refund.Amount);
        await verifier.VerifyAsync(s.Db, TextWriter.Null, fixtures: false);
    });

    [Fact]
    public Task LifecycleOnlineDeadlineUsesLiveClockAndKeepsHistoricalSnapshots() => WithScenarioAsync(async s =>
    {
        var first = Stored(s, s.Court.Id, 1020, 1080, BookingStatus.Pending);
        first.Channel = BookingChannel.Online;
        first.ContactPhone = "0900000001";
        first.PayRef = "AZ00000001";
        first.BankBinSnapshot = "123456";
        first.BankAccountNumberSnapshot = "00654321";
        first.BankAccountNameSnapshot = "Fixture";
        first.BankNameSnapshot = "Fixture";
        first.OriginalAmount = first.FinalAmount = 198_000;
        first.DepositAmount = 60_000;
        first.DepositDeadlineAt = first.StartTime.AddMinutes(-10);
        first.HoldExpiresAt = first.StartTime.AddMinutes(-5);
        s.Db.Bookings.Add(first);
        await s.Db.SaveChangesAsync();
        var request = new BookingMutation(first.Id, Convert.ToBase64String(first.RowVersion), "online", Guid.NewGuid());
        var deadline = first.DepositDeadlineAt!.Value;
        var evidence = new DepositEvidence(true, first.BankBinSnapshot, first.BankAccountNumberSnapshot, "WIREREF-1", null, null);
        s.Clock.Now = new(deadline, TimeSpan.FromHours(7));
        Assert.Equal("PAY_INVALID_STATE", (await Lifecycle(s).RecordDepositAsync(request, 60_000,
            PaymentMethod.BankTransfer, default, evidence)).Error?.Code);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        var backdated = new DepositEvidence(true, null, null, "CASH-REC-1", s.Clock.Now.AddMinutes(-1), "DelayedEntry");
        Assert.Equal("PAY_INVALID_STATE", (await Lifecycle(s, user: s.Admin).RecordDepositAsync(request, 60_000,
            PaymentMethod.Cash, default, backdated)).Error?.Code);
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
        Assert.Equal(BookingStatus.Pending, (await s.Db.Bookings.AsNoTracking().SingleAsync()).Status);
        s.Clock.Now = new(deadline, TimeSpan.FromHours(7));
        Assert.Equal(BookingStatus.Confirmed, Ok(await Lifecycle(s).RecordDepositAsync(request, 60_000, PaymentMethod.Cash, default)).Status);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal((first.DepositDeadlineAt, first.HoldExpiresAt), (stored.DepositDeadlineAt, stored.HoldExpiresAt));
    });

    private static SqlBookingLifecycleService Lifecycle(Scenario s, IInterceptor? interceptor = null,
        AeroZone.Domain.Entities.User? user = null)
    {
        var actor = Identity(user ?? s.Staff);
        return new(s.Management(actor, interceptor), actor, s.Clock, NullLogger<SqlBookingLifecycleService>.Instance);
    }

    private static async Task<AeroZone.Domain.Entities.Booking> CreateLifecycleFixtureAsync(Scenario s, int? courtId = null)
    {
        await s.SetSettingsAsync(("NoShowGraceMinutes", "30"));
        var result = Ok(await s.Booking(s.Staff).CreateCounterAsync(new(courtId ?? s.Court.Id, At(990, 1110)), new(s.Customer.Id),
            CounterContact, NewBookingKey(), Guid.NewGuid(), default));
        return await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == result.Id);
    }
}
