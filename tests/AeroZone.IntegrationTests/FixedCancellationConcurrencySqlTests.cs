using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Theory]
    [InlineData("deposit", true)]
    [InlineData("deposit", false)]
    [InlineData("check-in", true)]
    [InlineData("check-in", false)]
    [InlineData("individual cancellation", true)]
    [InlineData("individual cancellation", false)]
    public Task FixedCancellationSerializesWithChildMutation(string mutation, bool fixedFirst) => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("FreeCancelHours", "1"));
        var fixedService = Fixed(s);
        var batch = Ok(await fixedService.CreateAsync(FixedInput(s), "racebatch", Guid.NewGuid(), default));
        var childId = batch.Weeks[0].BookingId!.Value;
        var booking = await s.Db.Bookings.AsNoTracking().SingleAsync(b => b.Id == childId);
        if (mutation != "deposit")
        {
            Ok(await Lifecycle(s).RecordDepositAsync(Mutation(booking, "initialdeposit"), booking.DepositAmount, PaymentMethod.Cash, default));
            booking = await s.Db.Bookings.AsNoTracking().SingleAsync(b => b.Id == childId);
        }
        if (mutation == "check-in")
            s.Clock.Now = AtVietnam(booking.StartTime.AddMinutes(-10));

        const string chainReason = "Khách hủy cả lịch";
        const string individualReason = "Khách hủy một ngày";
        var before = Ok(await fixedService.DetailAsync(batch.ScheduleId, default));
        var individual = Mutation(booking, "childrace");
        var resource = ManagementStore.Resource("Customer", booking.CustomerId);
        var waiter = new ObserveLock(resource);
        var holder = new HoldBeforeSave();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = deadline.Token;
        Task<Result<FixedCancelled>> CancelBatch(IInterceptor interceptor) => Fixed(s, interceptor).CancelAsync(
            batch.ScheduleId, before.Version, before.Confirmation, chainReason, "chainrace", Guid.NewGuid(), ct);
        async Task<string?> ChangeChild(IInterceptor interceptor)
        {
            var lifecycle = Lifecycle(s, interceptor, user: s.Admin);
            return mutation switch
            {
                "deposit" => (await lifecycle.RecordDepositAsync(individual, booking.DepositAmount, PaymentMethod.Cash, ct)).Error?.Code,
                "check-in" => (await lifecycle.CheckInAsync(individual, ct)).Error?.Code,
                _ => (await Reversals(s, s.Admin, interceptor).CancelAsync(individual, BookingChannel.Counter, individualReason, ct)).Error?.Code
            };
        }

        Task<Result<FixedCancelled>> batchTask;
        Task<string?> childTask;
        if (fixedFirst)
        {
            batchTask = CancelBatch(holder);
            await holder.Entered.Task.WaitAsync(ct);
            childTask = ChangeChild(waiter);
        }
        else
        {
            childTask = ChangeChild(holder);
            await holder.Entered.Task.WaitAsync(ct);
            batchTask = CancelBatch(waiter);
        }
        try
        {
            await WaitForSqlLockAsync(s, waiter, ct);
        }
        finally
        {
            holder.Release.TrySetResult();
            await Task.WhenAll(batchTask, childTask);
        }

        var chain = await batchTask;
        var childError = await childTask;
        if (fixedFirst)
        {
            Assert.Equal(4, Ok(chain).CancelledCount);
            Assert.Equal("BKG_STALE", childError);
        }
        else
        {
            Assert.Null(childError);
            Assert.Equal("BKG_STALE", chain.Error?.Code);
            Assert.True(await s.Db.FixedSchedules.Where(x => x.Id == batch.ScheduleId).Select(x => x.IsActive).SingleAsync(ct));
            Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CancelFixedSchedule", ct));
            var refreshed = Ok(await fixedService.DetailAsync(batch.ScheduleId, ct));
            Assert.Equal(before.Version, refreshed.Version);
            Assert.NotEqual(before.Confirmation, refreshed.Confirmation);
            s.Clock.Now = s.Clock.Now.AddSeconds(1);
            Assert.Equal(mutation == "deposit" ? 4 : 3, Ok(await fixedService.CancelAsync(batch.ScheduleId, refreshed.Version,
                refreshed.Confirmation, chainReason, "chainrace", Guid.NewGuid(), ct)).CancelledCount);
        }

        var stored = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == childId, ct);
        var payments = await s.Db.Payments.AsNoTracking().Where(x => x.BookingId == childId).ToArrayAsync(ct);
        var refunds = await s.Db.RefundRequests.AsNoTracking().ToArrayAsync(ct);
        var actions = await s.Db.AuditLogs.AsNoTracking().Where(x => x.EntityType == "Booking" && x.EntityId == childId.ToString() &&
            x.Outcome == AuditOutcome.Succeeded).ToArrayAsync(ct);
        Assert.False(await s.Db.FixedSchedules.Where(x => x.Id == batch.ScheduleId).Select(x => x.IsActive).SingleAsync(ct));
        var paid = mutation != "deposit" || !fixedFirst;
        Assert.Equal(paid ? booking.DepositAmount : 0, stored.PaidAmount);
        Assert.Equal(paid ? 1 : 0, payments.Length);
        Assert.All(payments, x => Assert.Equal((PaymentType.Deposit, booking.DepositAmount), (x.PaymentType, x.Amount)));
        Assert.Single(await s.Db.AuditLogs.Where(x => x.Operation == "CancelFixedSchedule").ToArrayAsync(ct));
        if (mutation == "check-in" && !fixedFirst)
        {
            Assert.Equal(BookingStatus.CheckedIn, stored.Status);
            Assert.Equal(s.Clock.Now.DateTime.AddSeconds(-1), stored.CheckedInAt);
            Assert.Null(stored.CancelledAt);
            Assert.Empty(refunds);
            Assert.Single(actions, x => x.Operation == "CheckInBooking");
            Assert.DoesNotContain(actions, x => x.Action == "Booking.Cancelled");
        }
        else
        {
            var individualWon = mutation == "individual cancellation" && !fixedFirst;
            Assert.Equal(BookingStatus.Cancelled, stored.Status);
            Assert.Null(stored.CheckedInAt);
            Assert.Equal(individualWon ? individualReason : chainReason, stored.CancelReason);
            Assert.Equal(individualWon ? s.Clock.Now.DateTime.AddSeconds(-1) : s.Clock.Now.DateTime, stored.CancelledAt);
            Assert.Single(actions, x => x.Action == "Booking.Cancelled");
            if (paid && mutation != "check-in")
            {
                var refund = Assert.Single(refunds);
                Assert.Equal((childId, booking.DepositAmount, RefundStatus.Pending), (refund.BookingId, refund.Amount, refund.Status));
                if (individualWon)
                {
                    var replay = Ok(await Reversals(s, s.Admin).CancelAsync(individual, BookingChannel.Counter, individualReason, ct));
                    Assert.True(replay.IsReplay);
                    Assert.Equal(refund.Id, replay.Receipt.RefundId);
                }
            }
            else
                Assert.Empty(refunds);
        }
    });

    [Fact]
    public Task FixedGenerationAndCounterCreateContendOnCourt() => WithScenarioAsync(async s =>
    {
        var other = await s.Db.Customers.Where(x => x.Id != s.Customer.Id && x.IsActive && !x.IsWalkIn).FirstAsync();
        var holder = new HoldBeforeSave();
        var waiter = new ObserveLock(ManagementStore.Resource("Court", s.Court.Id));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = deadline.Token;
        var first = Fixed(s, holder).CreateAsync(FixedInput(s), "fixedcourtrace", Guid.NewGuid(), ct);
        await holder.Entered.Task.WaitAsync(ct);
        var second = s.Booking(s.Admin, interceptor: waiter).CreateCounterAsync(new(s.Court.Id, At(600, 660)),
            new(other.Id), CounterContact, "countercourtrace", Guid.NewGuid(), ct);
        try
        {
            await WaitForSqlLockAsync(s, waiter, ct);
        }
        finally
        {
            holder.Release.TrySetResult();
            await Task.WhenAll(first, second);
        }
        Assert.Equal(4, Ok(await first).Weeks.Count(x => x.BookingId.HasValue));
        Assert.Equal("BKG_OVERLAP", (await second).Error?.Code);
        Assert.Equal(4, await s.Db.Bookings.CountAsync(ct));
        Assert.Equal(4, await s.Db.BookingCodeSequences.CountAsync(ct));
    });

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 5)]
    [InlineData(true, 1)]
    public Task FixedCancellationRollsBackParentChildrenAndReceipt(bool zero, int stage) => WithScenarioAsync(async s =>
    {
        var service = Fixed(s);
        var batch = Ok(await service.CreateAsync(FixedInput(s), "faultsetup", Guid.NewGuid(), default));
        var first = await s.Db.Bookings.AsNoTracking().OrderBy(x => x.StartTime).FirstAsync();
        Ok(await Lifecycle(s).RecordDepositAsync(Mutation(first, "faultdeposit"), first.DepositAmount, PaymentMethod.Cash, default));
        if (zero)
            s.Clock.Now = AtVietnam(first.StartTime.AddDays(21));
        var expected = await s.Db.Bookings.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.RowVersion, x.Status }).ToArrayAsync();
        var preview = Ok(await service.DetailAsync(batch.ScheduleId, default));
        var failed = await Fixed(s, new SqlFailureAfterSave(stage)).CancelAsync(batch.ScheduleId, preview.Version,
            preview.Confirmation, "Hủy thử nghiệm", "faultcancel", Guid.NewGuid(), default);
        Assert.Equal("BKG_UNEXPECTED", failed.Error?.Code);
        Assert.True(await s.Db.FixedSchedules.Select(x => x.IsActive).SingleAsync());
        Assert.Equal(expected.Select(x => (Version(x.RowVersion), x.Status)),
            (await s.Db.Bookings.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.RowVersion, x.Status }).ToArrayAsync())
                .Select(x => (Version(x.RowVersion), x.Status)));
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CancelFixedSchedule" || x.Action == "Booking.Cancelled"));
        var recovered = Ok(await Fixed(s, new AcknowledgementFault(afterCommit: true)).CancelAsync(batch.ScheduleId, preview.Version,
            preview.Confirmation, "Hủy thử nghiệm", "faultcancel", Guid.NewGuid(), default));
        Assert.True(recovered.IsReplay);
        Assert.Equal(zero ? 0 : 4, recovered.CancelledCount);
    });
}
