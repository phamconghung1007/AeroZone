using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task OnlineHardExpiryReleasesSlotAndCreatesOnlyMissingRefund() => WithScenarioAsync(async s =>
    {
        var created = Ok(await s.Booking(s.CustomerUser, s.Customer.Id).CreateOnlinePayAtCounterAsync(new(s.Court.Id, At(600, 660)),
            OnlineContact, "onlineexpiry", Guid.NewGuid(), default));
        var booking = await s.Db.Bookings.SingleAsync(x => x.Id == created.Id);
        await AddMaintenancePaymentAsync(s, booking, 20_000, reserve: 7_000);
        var notifier = new RecordingMaintenanceNotifier(s, booking.Id, BookingStatus.Cancelled);
        var worker = Maintenance(s, notifier: notifier);
        s.Clock.Now = AtVietnam(booking.HoldExpiresAt!.Value.AddSeconds(-1));
        Assert.Empty(await worker.FindDueAsync(0, 64, default));
        Assert.False((await worker.ProcessAsync(booking.Id, default)).Data);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.Equal([booking.Id], await worker.FindDueAsync(0, 64, default));
        Assert.True((await worker.ProcessAsync(booking.Id, default)).Data);
        Assert.False((await worker.ProcessAsync(booking.Id, default)).Data);
        var cancelled = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id);
        Assert.Equal((BookingStatus.Cancelled, s.Clock.Now.DateTime, 20_000m),
            (cancelled.Status, cancelled.CancelledAt, cancelled.PaidAmount));
        Assert.Equal(new[] { 7000m, 13000m }, await s.Db.RefundRequests.OrderBy(x => x.Amount).Select(x => x.Amount).ToArrayAsync());
        Assert.Single(await s.Db.Payments.ToArrayAsync());
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == booking.Id));
        var audit = Assert.Single(await s.Db.AuditLogs.Where(x => x.Action == SqlBookingMaintenance.ExpiryAction).ToArrayAsync());
        Assert.Equal(("System", "Hệ thống", (int?)s.Branch.Id, (int?)null), (audit.ActorRole, audit.Username, audit.ActorBranchId, audit.UserId));
        Assert.Equal(new ScheduleChange(s.Branch.Id, DateOnly.FromDateTime(booking.StartTime)), Assert.Single(notifier.Changes));
        Assert.True(notifier.SawCommittedState);
        Assert.True((await s.Booking(s.Staff).PreviewCounterAsync(new(s.Court.Id, At(600, 660)), new(s.Customer.Id), default)).IsSuccess);
    });

    [Fact]
    public Task FixedExpiryAndNoShowKeepParentAndHistoricalPayments() => WithScenarioAsync(async s =>
    {
        var batch = Ok(await Fixed(s).CreateAsync(FixedInput(s), "fixexpiry", Guid.NewGuid(), default));
        var first = await s.Db.Bookings.SingleAsync(x => x.Id == batch.Weeks[0].BookingId);
        var next = await s.Db.Bookings.SingleAsync(x => x.Id == batch.Weeks[1].BookingId);
        await AddMaintenancePaymentAsync(s, next, next.DepositAmount + 4_000, reserve: 1_000);
        next.Status = BookingStatus.Confirmed;
        await s.Db.SaveChangesAsync();
        var worker = Maintenance(s);
        s.Clock.Now = AtVietnam(first.StartTime);
        Assert.True((await worker.ProcessAsync(first.Id, default)).Data);
        Assert.True(await s.Db.FixedSchedules.Where(x => x.Id == batch.ScheduleId).Select(x => x.IsActive).SingleAsync());
        Assert.Equal(3, await s.Db.Bookings.CountAsync(x => x.FixedScheduleId == batch.ScheduleId && x.Status != BookingStatus.Cancelled));
        s.Clock.Now = AtVietnam(next.StartTime.AddMinutes(next.NoShowGraceMinutesSnapshot));
        Assert.False((await worker.ProcessAsync(next.Id, default)).Data);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.True((await worker.ProcessAsync(next.Id, default)).Data);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == next.Id);
        Assert.Equal(BookingStatus.NoShow, stored.Status);
        Assert.Null(stored.CancelledAt);
        Assert.Null(stored.CheckedInAt);
        Assert.Equal(next.DepositAmount + 4_000, stored.PaidAmount);
        Assert.Equal(new[] { 1000m, 3000m }, await s.Db.RefundRequests.Where(x => x.BookingId == next.Id)
            .OrderBy(x => x.Amount).Select(x => x.Amount).ToArrayAsync());
        var schedule = new SqlScheduleService(s.Management(Identity(s.Staff)), s.Clock, NullLogger<SqlScheduleService>.Instance);
        var grid = Ok(await schedule.ReadAsync(s.Branch.Id, DateOnly.FromDateTime(next.StartTime), default));
        Assert.Contains(grid.Bookings, x => x.Id == next.Id && x.Status == BookingStatus.NoShow);
    });

    [Fact]
    public Task OnlineStoredGraceExpiresAtHAndNoShowAtEnd() => WithScenarioAsync(async s =>
    {
        var online = Stored(s, s.Court.Id, 600, 660, BookingStatus.Pending);
        online.Channel = BookingChannel.Online;
        online.ContactPhone = "0900000001";
        online.DepositDeadlineAt = online.StartTime.AddMinutes(-30);
        online.HoldExpiresAt = online.DepositDeadlineAt.Value.AddMinutes(10);
        online.PayRef = "AZ12345678";
        online.BankBinSnapshot = "970436";
        online.BankAccountNumberSnapshot = "1234";
        online.BankAccountNameSnapshot = "Fixture";
        online.BankNameSnapshot = "Fixture";
        var confirmed = Stored(s, s.Court.Id, 660, 720, BookingStatus.Confirmed);
        confirmed.NoShowGraceMinutesSnapshot = 120;
        s.Db.Bookings.AddRange(online, confirmed);
        await s.Db.SaveChangesAsync();
        var worker = Maintenance(s);
        foreach (var date in new[] { online.DepositDeadlineAt.Value, online.HoldExpiresAt.Value.AddSeconds(-1) })
        {
            s.Clock.Now = AtVietnam(date);
            Assert.Empty(await worker.FindDueAsync(0, 64, default));
            Assert.False((await worker.ProcessAsync(online.Id, default)).Data);
        }
        s.Clock.Now = AtVietnam(online.HoldExpiresAt.Value);
        Assert.True((await worker.ProcessAsync(online.Id, default)).Data);
        s.Clock.Now = AtVietnam(confirmed.EndTime.AddSeconds(-1));
        Assert.False((await worker.ProcessAsync(confirmed.Id, default)).Data);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.True((await worker.ProcessAsync(confirmed.Id, default)).Data);
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task WorkerSerializesAgainstCancellationAtSqlLock(bool fixedChain, bool workerFirst) => WithScenarioAsync(async s =>
    {
        var id = fixedChain ? Ok(await Fixed(s).CreateAsync(FixedInput(s), "fixedworkercancel", Guid.NewGuid(), default)).Weeks[0].BookingId!.Value
            : Ok(await s.Booking(s.Staff).CreateCounterAsync(new(s.Court.Id, At(600, 660)), new(s.Customer.Id),
                CounterContact, "bookworkercancel", Guid.NewGuid(), default)).Id;
        var booking = await s.Db.Bookings.SingleAsync(x => x.Id == id);
        await AddMaintenancePaymentAsync(s, booking, 5000);
        s.Clock.Now = AtVietnam(booking.StartTime.AddSeconds(-1));
        var fixedPreview = fixedChain ? Ok(await Fixed(s).DetailAsync(booking.FixedScheduleId!.Value, default)) : null;
        var holder = new HoldBeforeSave();
        var waiter = new ObserveLock(ManagementStore.Resource("Customer", booking.CustomerId));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = deadline.Token;
        const string reason = "Xác nhận hủy từ quầy";
        async Task<string?> Automatic(IInterceptor observer)
        {
            var result = await Maintenance(s, observer).ProcessAsync(id, ct);
            return result.Data ? null : result.Error?.Code ?? "NO_OP";
        }
        async Task<string?> Operator(IInterceptor observer) => fixedPreview is { } preview
            ? (await Fixed(s, observer).CancelAsync(preview.Schedule.Id, preview.Version, preview.Confirmation, reason,
                "workerfixedcancel", Guid.NewGuid(), ct)).Error?.Code
            : (await Reversals(s, s.Admin, observer).CancelAsync(Mutation(booking, "workersinglecancel"),
                BookingChannel.Counter, reason, ct)).Error?.Code;
        if (workerFirst) s.Clock.Now = AtVietnam(booking.StartTime);
        var first = workerFirst ? Automatic(holder) : Operator(holder);
        await holder.Entered.Task.WaitAsync(ct);
        s.Clock.Now = AtVietnam(booking.StartTime);
        var second = workerFirst ? Operator(waiter) : Automatic(waiter);
        try { await WaitForSqlLockAsync(s, waiter, ct); }
        finally { holder.Release.TrySetResult(); await Task.WhenAll(first, second); }
        Assert.Null(await first);
        Assert.NotNull(await second);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(workerFirst, stored.CancelReason != reason);
        Assert.Single(await s.Db.Payments.ToArrayAsync(ct));
        var refunds = await s.Db.RefundRequests.ToArrayAsync(ct);
        if (workerFirst) Assert.Equal(5000m, Assert.Single(refunds).Amount);
        else Assert.Empty(refunds);
        if (workerFirst && fixedPreview is not null)
        {
            Assert.Equal("BKG_STALE", await second);
            var refreshed = Ok(await Fixed(s).DetailAsync(fixedPreview.Schedule.Id, ct));
            var remaining = Ok(await Fixed(s).CancelAsync(refreshed.Schedule.Id, refreshed.Version, refreshed.Confirmation,
                reason, "workerfixedcancel", Guid.NewGuid(), ct));
            Assert.Equal(3, remaining.CancelledCount);
            Assert.Equal(5000m, (await s.Db.RefundRequests.SingleAsync(ct)).Amount);
        }
    });

    [Theory]
    [InlineData("deposit", true)]
    [InlineData("deposit", false)]
    [InlineData("check-in", true)]
    [InlineData("check-in", false)]
    [InlineData("worker", true)]
    public Task WorkerSerializesAgainstLifecycleAtSqlLock(string operation, bool workerFirst) => WithScenarioAsync(async s =>
    {
        var created = Ok(await s.Booking(s.Staff).CreateCounterAsync(new(s.Court.Id, At(600, 660)), new(s.Customer.Id),
            CounterContact, "bookworkerrace", Guid.NewGuid(), default));
        var booking = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        if (operation == "check-in")
        {
            Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "raceseeddeposit"), booking.DepositAmount, PaymentMethod.Cash, default));
            booking = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        }
        var boundary = operation == "check-in" ? booking.StartTime.AddMinutes(booking.NoShowGraceMinutesSnapshot).AddSeconds(1) : booking.StartTime;
        s.Clock.Now = AtVietnam(workerFirst ? boundary : boundary.AddSeconds(-1));
        var holder = new HoldBeforeSave();
        var waiter = new ObserveLock(ManagementStore.Resource("Customer", booking.CustomerId));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = deadline.Token;
        async Task<bool> Automatic(IInterceptor observer) => (await Maintenance(s, observer).ProcessAsync(booking.Id, ct)).Data;
        async Task<bool> Operator(IInterceptor observer)
        {
            var lifecycle = Lifecycle(s, observer, user: s.Admin);
            var request = Mutation(booking, "raceoperatorkey");
            return operation == "check-in" ? (await lifecycle.CheckInAsync(request, ct)).IsSuccess
                : (await lifecycle.RecordDepositAsync(request, booking.DepositAmount, PaymentMethod.Cash, ct)).IsSuccess;
        }
        var first = workerFirst ? Automatic(holder) : Operator(holder);
        await holder.Entered.Task.WaitAsync(ct);
        s.Clock.Now = AtVietnam(boundary);
        var second = workerFirst && operation != "worker" ? Operator(waiter) : Automatic(waiter);
        try { await WaitForSqlLockAsync(s, waiter, ct); }
        finally { holder.Release.TrySetResult(); await Task.WhenAll(first, second); }
        Assert.True(await first);
        Assert.False(await second);
        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id, ct);
        var expected = workerFirst ? operation == "check-in" ? BookingStatus.NoShow : BookingStatus.Cancelled
            : operation == "check-in" ? BookingStatus.CheckedIn : BookingStatus.Confirmed;
        Assert.Equal(expected, stored.Status);
        Assert.Equal(workerFirst ? 1 : 0, await s.Db.AuditLogs.CountAsync(x => x.Action == SqlBookingMaintenance.ExpiryAction ||
            x.Action == SqlBookingMaintenance.NoShowAction, ct));
        Assert.Equal(operation == "check-in" || !workerFirst ? 1 : 0, await s.Db.Payments.CountAsync(ct));
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync(ct));
    });

    [Fact]
    public Task WorkerRollbackAndLostCommitAreSafeAndPublishOnce() => WithScenarioAsync(async s =>
    {
        var created = Ok(await s.Booking(s.Staff).CreateCounterAsync(new(s.Court.Id, At(600, 660)), new(s.Customer.Id),
            CounterContact, "faultworker", Guid.NewGuid(), default));
        var booking = await s.Db.Bookings.SingleAsync(x => x.Id == created.Id);
        await AddMaintenancePaymentAsync(s, booking, 5_000);
        s.Clock.Now = AtVietnam(booking.StartTime);
        var notifier = new RecordingMaintenanceNotifier(s, booking.Id, BookingStatus.Cancelled, fail: true);
        foreach (var fault in new IInterceptor[] { new SqlFailureAfterSave(1), new SqlFailureAfterSave(2), new AcknowledgementFault(false) })
        {
            Assert.False((await Maintenance(s, fault, notifier).ProcessAsync(booking.Id, default)).IsSuccess);
            Assert.Equal(BookingStatus.Pending, await s.Db.Bookings.Where(x => x.Id == booking.Id).Select(x => x.Status).SingleAsync());
            Assert.False(await s.Db.RefundRequests.AnyAsync());
            Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Action == SqlBookingMaintenance.ExpiryAction));
            Assert.Empty(notifier.Changes);
        }
        Assert.True((await Maintenance(s, new AcknowledgementFault(true), notifier).ProcessAsync(booking.Id, default)).Data);
        Assert.False((await Maintenance(s, notifier: notifier).ProcessAsync(booking.Id, default)).Data);
        Assert.True(notifier.SawCommittedState);
        Assert.Single(notifier.Changes);
        Assert.Equal(5_000m, (await s.Db.RefundRequests.SingleAsync()).Amount);
    });

    [Fact]
    public Task WorkerCancellationBeforeAndAfterCommitPreservesAtomicEffects() => WithScenarioAsync(async s =>
    {
        var created = Ok(await s.Booking(s.Staff).CreateCounterAsync(new(s.Court.Id, At(600, 660)), new(s.Customer.Id),
            CounterContact, "cancelworkerscan", Guid.NewGuid(), default));
        var booking = await s.Db.Bookings.SingleAsync(x => x.Id == created.Id);
        await AddMaintenancePaymentAsync(s, booking, 5000);
        s.Clock.Now = AtVietnam(booking.StartTime);
        using var before = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var holder = new HoldBeforeSave();
        var worker = Maintenance(s, holder);
        var run = worker.ProcessAsync(booking.Id, before.Token);
        await holder.Entered.Task.WaitAsync(before.Token);
        before.Cancel();
        holder.Release.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await run);
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.Equal(BookingStatus.Pending, await s.Db.Bookings.Where(x => x.Id == booking.Id).Select(x => x.Status).SingleAsync());
        using var after = new CancellationTokenSource();
        var notifier = new RecordingMaintenanceNotifier(s, booking.Id, BookingStatus.Cancelled);
        Assert.True((await Maintenance(s, new CancelAfterCommit(after), notifier).ProcessAsync(booking.Id, after.Token)).Data);
        Assert.True(notifier.SawCommittedState);
        Assert.Single(notifier.Changes);
        Assert.Equal(5000m, (await s.Db.RefundRequests.SingleAsync()).Amount);
    });

    [Fact]
    public Task FixedInvalidationUsesOnlyCommittedAffectedDays() => WithScenarioAsync(async s =>
    {
        var occupied = Stored(s, s.Court.Id, 600, 660, BookingStatus.Confirmed, days: 7);
        s.Db.Bookings.Add(occupied);
        await s.Db.SaveChangesAsync();
        var identity = Identity(s.Staff);
        var notifier = new BatchNotifier(s);
        SqlFixedScheduleService Service(IInterceptor? fault = null) => new(s.Management(identity, fault), s.Booking(s.Staff), identity,
            s.Clock, new BookingNotifications(notifier, NullLogger<BookingNotifications>.Instance));
        var input = FixedInput(s);
        Assert.False((await Service(new SqlFailureAfterSave(3)).CreateAsync(input, "notifyfixed", Guid.NewGuid(), default)).IsSuccess);
        Assert.Empty(notifier.Changes);
        var service = Service();
        var created = Ok(await service.CreateAsync(input, "notifyfixed", Guid.NewGuid(), default));
        Assert.True(notifier.SawCommittedParent);
        var expected = created.Weeks.Where(x => x.BookingId.HasValue).Select(x => new ScheduleChange(s.Branch.Id, x.Date)).ToArray();
        Assert.Equal(expected, notifier.Changes);
        notifier.Changes.Clear();
        Assert.True(Ok(await service.CreateAsync(input, "notifyfixed", Guid.NewGuid(), default)).IsReplay);
        Assert.Empty(notifier.Changes);
        var before = Ok(await service.DetailAsync(created.ScheduleId, default));
        Assert.Equal(3, Ok(await service.CancelAsync(created.ScheduleId, before.Version, before.Confirmation, "Hủy lịch thử",
            "notifyfixedcancel", Guid.NewGuid(), default)).CancelledCount);
        Assert.Equal(expected, notifier.Changes);

        var zero = Ok(await service.CreateAsync(input, "notifyzero", Guid.NewGuid(), default));
        notifier.Changes.Clear();
        s.Clock.Now = AtVietnam(Wednesday.AddDays(21).AddHours(10));
        var zeroPreview = Ok(await service.DetailAsync(zero.ScheduleId, default));
        Assert.Equal(0, Ok(await service.CancelAsync(zero.ScheduleId, zeroPreview.Version, zeroPreview.Confirmation, "Ngừng lịch thử",
            "notifyzerocancel", Guid.NewGuid(), default)).CancelledCount);
        Assert.Empty(notifier.Changes);
    });

    private static SqlBookingMaintenance Maintenance(Scenario s, IInterceptor? interceptor = null, IBookingNotifier? notifier = null) =>
        new(s.Management(Identity(null), interceptor), s.Clock, new(notifier ?? new NoBookingNotifier(), NullLogger<BookingNotifications>.Instance));

    private static async Task AddMaintenancePaymentAsync(Scenario s, Booking booking, decimal paid, decimal reserve = 0)
    {
        booking.PaidAmount = paid;
        s.Db.Payments.Add(new Payment { BookingId = booking.Id, Amount = paid, PaymentType = PaymentType.Deposit,
            PaymentMethod = PaymentMethod.Cash, PaymentTime = booking.CreatedAt, CreatedByUserId = s.Staff.Id });
        if (reserve > 0)
            s.Db.RefundRequests.Add(new RefundRequest { BookingId = booking.Id, Amount = reserve, Status = RefundStatus.Pending,
                RequestedAt = booking.CreatedAt, Reason = "Khoản hoàn hiện có" });
        await s.Db.SaveChangesAsync();
    }

    private sealed class RecordingMaintenanceNotifier(Scenario s, int bookingId, BookingStatus expected, bool fail = false) : IBookingNotifier
    {
        public List<ScheduleChange> Changes { get; } = [];
        public bool SawCommittedState { get; private set; }
        public async Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct)
        {
            Changes.AddRange(changes);
            SawCommittedState = await s.Db.Bookings.AnyAsync(x => x.Id == bookingId && x.Status == expected, ct);
            if (fail) throw new InvalidOperationException("Fixture notifier failed.");
        }
    }

    private sealed class BatchNotifier(Scenario s) : IBookingNotifier
    {
        public List<ScheduleChange> Changes { get; } = [];
        public bool SawCommittedParent { get; private set; }
        public async Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct)
        {
            Changes.AddRange(changes);
            SawCommittedParent = await s.Db.FixedSchedules.AnyAsync(ct);
        }
    }
}
