using System.Data.Common;
using System.Diagnostics;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Bookings;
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
    public Task WalkInCreatesCheckedInAndReplaysAfterTimeMoves() => WithScenarioAsync(async s =>
    {
        s.Clock.Now = AtVietnam(Wednesday.AddHours(17).AddMinutes(18));
        var booking = s.Booking(s.Staff);
        var availability = Ok(await booking.ReadWalkInAsync(s.Branch.Id, 60, default));
        Assert.Equal(At(1020, 1080), availability.Times);
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        var slot = new WalkInSlot(s.Court.Id, availability.Times.End, availability.Times.Start);
        var contact = new BookingContact("Khách đã xác nhận", null, null);
        var customer = new CounterCustomerSelection(s.Customer.Id);
        var created = Ok(await booking.CreateWalkInAsync(slot, customer, contact, "walkmember", Guid.NewGuid(), default));
        var row = await s.Db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal((BookingType.WalkIn, BookingChannel.Counter, BookingStatus.CheckedIn), (row.BookingType, row.Channel, row.Status));
        Assert.Equal(s.Clock.Now.DateTime, row.CreatedAt);
        Assert.Equal(row.CreatedAt, row.CheckedInAt);
        Assert.Equal(0m, row.DepositAmount);
        Assert.True(row.DepositPercentSnapshot > 0);
        Assert.True(row.DiscountPercent > 0);
        Assert.Equal(2, await s.Db.BookingPriceDetails.CountAsync());
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == row.Id));
        s.Clock.Now = s.Clock.Now.AddHours(2);
        Assert.Equal(created.Id, Ok(await booking.CreateWalkInAsync(slot, customer, contact, "walkmember", Guid.NewGuid(), default)).Id);
        Assert.Equal(created.Id, Ok(await booking.RecoverWalkInAsync("walkmember", default)).Id);
        var completed = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(row, "walkcomplete", row.FinalAmount),
            SettlementOperation.CompleteBooking, default));
        Assert.Equal(BookingStatus.Completed, completed.Status);
        Assert.Equal((int)(row.FinalAmount / 10_000), completed.Settlement!.PointDelta);
    });

    [Fact]
    public Task WalkInAnonymousSingletonHasNoDiscountOrPoints() => WithScenarioAsync(async s =>
    {
        s.Clock.Now = AtVietnam(Wednesday.AddHours(17).AddMinutes(18));
        var count = await s.Db.Customers.CountAsync();
        var singleton = await s.Db.Customers.SingleAsync(x => x.IsWalkIn);
        var contact = new BookingContact(null, null, null);
        var time = At(1020, 1080);
        var service = s.Booking(s.Staff);
        Assert.Equal("BKG_FORBIDDEN", (await service.PreviewWalkInAsync(new(s.Court.Id, time.End, time.Start), new(singleton.Id), default)).Error?.Code);
        var result = Ok(await service.CreateWalkInAsync(new(s.Court.Id, time.End, time.Start), null, contact, "anonymous", Guid.NewGuid(), default));
        var row = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == result.Id);
        Assert.Equal(singleton.Id, row.CustomerId);
        Assert.Equal("Khách lẻ", row.ContactName);
        Assert.Null(row.ContactPhone);
        Assert.Equal(0, row.DiscountPercent);
        s.Clock.Now = s.Clock.Now.AddHours(1);
        var complete = Ok(await Lifecycle(s).SettleAsync(SettlementRequest(row, "anonymouspaid", row.FinalAmount),
            SettlementOperation.CompleteBooking, default));
        Assert.Equal(0, complete.Settlement!.PointDelta);
        Assert.Equal(count, await s.Db.Customers.CountAsync());
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.CustomerId == singleton.Id));
        await new DatabaseVerifier(new PasswordHasher()).VerifyAsync(s.Db, TextWriter.Null, fixtures: false);
    });

    [Fact]
    public Task WalkInChecksElapsedOccupancyAndFreshTimeAfterSequenceWait() => WithScenarioAsync(async s =>
    {
        var elapsed = Stored(s, s.Court.Id, 990, 1050, BookingStatus.Pending);
        s.Db.Bookings.Add(elapsed);
        await s.Db.SaveChangesAsync();
        s.Clock.Now = AtVietnam(Wednesday.AddHours(17).AddMinutes(29).AddSeconds(59));
        var availability = Ok(await s.Booking(s.Staff).ReadWalkInAsync(s.Branch.Id, 60, default));
        Assert.Equal("BKG_OVERLAP", Assert.Single(availability.Courts, x => x.Court.Id == s.Court.Id).Conflict?.Code);
        var free = availability.Courts.First(x => x.Conflict is null).Court.Id;
        var resource = SqlBookingService.SequenceResource(DateOnly.FromDateTime(Wednesday));
        var observer = new ObserveLock(resource);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var blocker = await s.Db.Database.BeginTransactionAsync(timeout.Token);
        await LockAsync(s.Db, [resource], timeout.Token);
        var create = s.Booking(s.Staff, interceptor: observer).CreateWalkInAsync(
            new(free, availability.Times.End, availability.Times.Start), null, new(null, null, null),
            "boundary", Guid.NewGuid(), timeout.Token);
        await WaitForSqlLockAsync(s, observer, timeout.Token);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        await blocker.CommitAsync(timeout.Token);
        Assert.Equal("BKG_WALKIN_CHANGED", (await create).Error?.Code);
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.Equal(1, await s.Db.Bookings.CountAsync());
    });

    [Fact]
    public Task FixedGenerationPersistsOriginalPartialOutcomeAndRejectsDuplicateChain() => WithScenarioAsync(async s =>
    {
        var blocking = Stored(s, s.Court.Id, 600, 660, BookingStatus.Confirmed, days: 7);
        s.Db.Bookings.Add(blocking);
        await s.Db.SaveChangesAsync();
        var service = Fixed(s);
        var input = FixedInput(s);
        var preview = Ok(await service.PreviewAsync(input, default));
        Assert.Equal(4, preview.Weeks.Count);
        Assert.Equal("BKG_OVERLAP", preview.Weeks[1].Skip?.Code);
        Assert.Empty(await s.Db.FixedSchedules.ToArrayAsync());
        var commands = new FixedBatchCommandCount();
        var timer = Stopwatch.StartNew();
        var created = Ok(await Fixed(s, commands).CreateAsync(input, "fixedpartial", Guid.NewGuid(), default));
        timer.Stop();
        output.WriteLine(FormattableString.Invariant(
            $"fixed batch; candidates={created.Weeks.Count}; created={created.Weeks.Count(x => x.BookingId.HasValue)}; sqlCommands={commands.Count}; elapsedMs={timer.Elapsed.TotalMilliseconds:F2}"));
        Assert.Equal(new[] { 0, 7, 14, 21 }, created.Weeks.Select(x => x.Date.DayNumber - input.Slot.StartDate.DayNumber));
        Assert.Equal("BKG_OVERLAP", created.Weeks[1].SkipCode);
        Assert.Null(created.Weeks[1].BookingId);
        Assert.Equal("FIX_DUPLICATE", (await service.CreateAsync(input, "fixedduplicate", Guid.NewGuid(), default)).Error?.Code);
        var generated = await s.Db.Bookings.AsNoTracking().Where(x => x.FixedScheduleId == created.ScheduleId).ToArrayAsync();
        Assert.Equal(3, generated.Length);
        Assert.All(generated, row =>
        {
            Assert.Equal(BookingType.Fixed, row.BookingType);
            Assert.Equal(BookingChannel.System, row.Channel);
            Assert.Equal(BookingStatus.Pending, row.Status);
            Assert.Null(row.DepositDeadlineAt);
            Assert.Null(row.PayRef);
        });
        Assert.Equal(6, await s.Db.BookingPriceDetails.CountAsync());
        Assert.Equal(3, await s.Db.BookingCodeSequences.CountAsync());
        Assert.Equal(input.Slot.StartDate.AddDays(21), (await s.Db.FixedSchedules.AsNoTracking().SingleAsync()).EndDate);
        blocking.Status = BookingStatus.Cancelled;
        blocking.CancelledAt = s.Clock.Now.DateTime;
        blocking.CancelReason = "Đã hủy";
        await s.Db.SaveChangesAsync();
        var replay = Ok(await Fixed(s).CreateAsync(input, "fixedpartial", Guid.NewGuid(), default));
        Assert.True(replay.IsReplay);
        Assert.Equal(created.Weeks, replay.Weeks);
        Assert.Equal(created.Weeks, Ok(await service.RecoverCreationAsync("fixedpartial", default)).Weeks);
        var cancellation = Ok(await service.DetailAsync(created.ScheduleId, default));
        Assert.Equal(3, Ok(await service.CancelAsync(created.ScheduleId, cancellation.Version, cancellation.Confirmation,
            "Đóng lịch cũ", "stopold", Guid.NewGuid(), default)).CancelledCount);
        var replacement = Ok(await service.CreateAsync(input, "replaceinactive", Guid.NewGuid(), default));
        Assert.Equal(4, replacement.Weeks.Count(x => x.BookingId.HasValue));
        Assert.False(await s.Db.FixedSchedules.Where(x => x.Id == created.ScheduleId).Select(x => x.IsActive).SingleAsync());
        Assert.Equal(created.Weeks, Ok(await service.RecoverCreationAsync("fixedpartial", default)).Weeks);
    });

    [Fact]
    public Task FixedAllConflictDoesNotAllocateScheduleSequenceOrReceipt() => WithScenarioAsync(async s =>
    {
        s.Db.Bookings.AddRange(Enumerable.Range(0, 4).Select(week => Stored(s, s.Court.Id, 600, 660, BookingStatus.Confirmed, week * 7)));
        await s.Db.SaveChangesAsync();
        Assert.Equal("FIX_ALL_CONFLICT", (await Fixed(s).CreateAsync(FixedInput(s), "allconflict", Guid.NewGuid(), default)).Error?.Code);
        Assert.Empty(await s.Db.FixedSchedules.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CreateFixedSchedule"));
    });

    [Fact]
    public Task FixedConcurrentKeysAndPartiallyOverlappingTimeUseActualOccupancy() => WithScenarioAsync(async s =>
    {
        var input = FixedInput(s);
        var attempts = await Task.WhenAll(
            Fixed(s).CreateAsync(input, "sharedbatch", Guid.NewGuid(), default),
            Fixed(s).CreateAsync(input, "sharedbatch", Guid.NewGuid(), default));
        Assert.All(attempts, x => Assert.True(x.IsSuccess, x.Error?.Code));
        Assert.Single(attempts, x => x.Data!.IsReplay);
        Assert.Equal(attempts[0].Data!.Weeks, attempts[1].Data!.Weeks);
        var later = input with { Slot = input.Slot with { StartDate = input.Slot.StartDate.AddDays(28) } };
        var distinct = await Task.WhenAll(
            Fixed(s).CreateAsync(later, "differentkey1", Guid.NewGuid(), default),
            Fixed(s).CreateAsync(later, "differentkey2", Guid.NewGuid(), default));
        Assert.Single(distinct, x => x.IsSuccess);
        Assert.Single(distinct, x => x.Error?.Code == "FIX_DUPLICATE");
        var partial = input with { Slot = input.Slot with { StartMinute = 630, EndMinute = 690 } };
        Assert.Equal("FIX_ALL_CONFLICT", (await Fixed(s).CreateAsync(partial, "overlappingwindow", Guid.NewGuid(), default)).Error?.Code);
        s.Clock.Now = AtVietnam(Wednesday.AddDays(21).AddHours(8));
        var endBoundary = input with { Slot = input.Slot with { StartDate = input.Slot.StartDate.AddDays(21) } };
        Assert.Equal("FIX_DUPLICATE", (await Fixed(s).CreateAsync(endBoundary, "inclusiveend", Guid.NewGuid(), default)).Error?.Code);
        s.Clock.Now = AtVietnam(Wednesday.AddDays(22).AddHours(8));
        Assert.Equal("FIX_ALL_CONFLICT", (await Fixed(s).CreateAsync(input, "expiredchain", Guid.NewGuid(), default)).Error?.Code);
        Assert.All(await s.Db.FixedSchedules.AsNoTracking().ToArrayAsync(), x => Assert.True(x.IsActive));
        Assert.Equal(8, await s.Db.Bookings.CountAsync());
    });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(14)]
    public Task FixedBatchRollsBackAtEveryWriteBoundary(int stage) => WithScenarioAsync(async s =>
    {
        var result = await Fixed(s, new SqlFailureAfterSave(stage)).CreateAsync(FixedInput(s), "fixedrollback", Guid.NewGuid(), default);
        Assert.Equal("BKG_UNEXPECTED", result.Error?.Code);
        Assert.Empty(await s.Db.FixedSchedules.ToArrayAsync());
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Operation == "CreateFixedSchedule"));
    });

    [Fact]
    public Task FixedBatchRecoversTrueCommitAndZeroEligibleCancellationPreservesHistory() => WithScenarioAsync(async s =>
    {
        var creation = Ok(await Fixed(s, new AcknowledgementFault(afterCommit: true))
            .CreateAsync(FixedInput(s), "fixedcommit", Guid.NewGuid(), default));
        Assert.True(creation.IsReplay);
        Assert.Equal(4, creation.Weeks.Count(x => x.BookingId.HasValue));
        var rows = await s.Db.Bookings.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        s.Clock.Now = AtVietnam(rows[^1].StartTime);
        var service = Fixed(s);
        var preview = Ok(await service.DetailAsync(creation.ScheduleId, default));
        Assert.All(preview.Weeks, week => Assert.False(week.Eligible));
        var result = Ok(await service.CancelAsync(creation.ScheduleId, preview.Version, preview.Confirmation, "Đóng lịch",
            "stopzero", Guid.NewGuid(), default));
        Assert.Equal(0, result.CancelledCount);
        Assert.False((await s.Db.FixedSchedules.AsNoTracking().SingleAsync()).IsActive);
        var after = await s.Db.Bookings.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(rows.Select(x => (x.Id, x.Status)), after.Select(x => (x.Id, x.Status)));
        Assert.Equal(rows.Select(x => Convert.ToBase64String(x.RowVersion)), after.Select(x => Convert.ToBase64String(x.RowVersion)));
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.Empty(await s.Db.Payments.ToArrayAsync());
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId != null));
        Assert.Equal(result.Weeks, Ok(await Fixed(s).RecoverCancellationAsync(creation.ScheduleId, "stopzero", default)).Weeks);
        Assert.True(Ok(await service.CancelAsync(creation.ScheduleId, preview.Version, preview.Confirmation, "Đóng lịch",
            "stopzero", Guid.NewGuid(), default)).IsReplay);
        Assert.Equal("FIX_INACTIVE", (await service.CancelAsync(creation.ScheduleId, preview.Version, preview.Confirmation, "Đóng lịch",
            "stopagain", Guid.NewGuid(), default)).Error?.Code);
        Assert.Single(await s.Db.AuditLogs.Where(x => x.Operation == "CancelFixedSchedule").ToArrayAsync());
    });

    [Fact]
    public Task FixedCancellationRechecksCutoffCreatesObligationAndRollsBack() => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("FreeCancelHours", "1"));
        var service = Fixed(s);
        var created = Ok(await service.CreateAsync(FixedInput(s), "fixedmoney", Guid.NewGuid(), default));
        var first = await s.Db.Bookings.AsNoTracking().OrderBy(x => x.StartTime).FirstAsync();
        var paid = Ok(await Lifecycle(s).RecordDepositAsync(Mutation(first, "fixeddeposit"), first.DepositAmount,
            PaymentMethod.Cash, default));
        Assert.Equal(BookingStatus.Confirmed, paid.Status);
        s.Clock.Now = AtVietnam(first.StartTime.AddHours(-1));
        var preview = Ok(await service.DetailAsync(created.ScheduleId, default));
        Assert.Equal(first.DepositAmount, preview.Weeks[0].Amounts!.NewRefund);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        Assert.Equal("BKG_STALE", (await service.CancelAsync(created.ScheduleId, preview.Version, preview.Confirmation,
            "Quá mốc", "stale", Guid.NewGuid(), default)).Error?.Code);
        s.Clock.Now = s.Clock.Now.AddMinutes(-5);
        preview = Ok(await service.DetailAsync(created.ScheduleId, default));
        Assert.Equal("BKG_UNEXPECTED", (await Fixed(s, new SqlFailureAfterSave(2)).CancelAsync(created.ScheduleId, preview.Version,
            preview.Confirmation, "Hủy lịch", "fixedcancelfault", Guid.NewGuid(), default)).Error?.Code);
        Assert.True((await s.Db.FixedSchedules.AsNoTracking().SingleAsync()).IsActive);
        Assert.Empty(await s.Db.RefundRequests.ToArrayAsync());
        Assert.False(await s.Db.Bookings.AnyAsync(x => x.Status == BookingStatus.Cancelled));
        var cancelled = Ok(await service.CancelAsync(created.ScheduleId, preview.Version, preview.Confirmation,
            "Hủy lịch", "fixedcancelmoney", Guid.NewGuid(), default));
        Assert.Equal(4, cancelled.CancelledCount);
        var refund = await s.Db.RefundRequests.SingleAsync();
        Assert.Equal(first.DepositAmount, refund.Amount);
        Assert.Equal(first.DepositAmount, (await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == first.Id)).PaidAmount);
        Assert.Single(await s.Db.Payments.ToArrayAsync());
        var refunds = Reversals(s, s.Admin);
        var requested = Ok(await refunds.DetailAsync(refund.Id, default));
        Ok(await refunds.ProcessRefundAsync(RefundChange(requested, RefundStatus.Approved, "fixedapprove"), default));
        var approved = Ok(await refunds.DetailAsync(refund.Id, default));
        Ok(await refunds.ProcessRefundAsync(RefundChange(approved, RefundStatus.Completed, "fixedpayout", "Đã trả tiền",
            CashPayout("FIXED-CASH") with { ActualPaidAt = s.Clock.Now }), default));
        Assert.Equal(0m, (await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == first.Id)).PaidAmount);
        Assert.Equal(first.DepositAmount, (await s.Db.Payments.SingleAsync(x => x.PaymentType == PaymentType.Refund)).Amount);
        Assert.False(await s.Db.PointTransactions.AnyAsync(x => x.BookingId == first.Id));
        await new DatabaseVerifier(new PasswordHasher()).VerifyAsync(s.Db, TextWriter.Null, fixtures: false);
    });

    private static DateTimeOffset AtVietnam(DateTime time) => new(time, TimeSpan.FromHours(7));

    private static FixedScheduleInput FixedInput(Scenario s) => new(
        new(s.Court.Id, Wednesday.DayOfWeek, 600, 660, DateOnly.FromDateTime(Wednesday)),
        new(s.Customer.Id), new("Khách lịch cố định", null, null));

    private static SqlFixedScheduleService Fixed(Scenario s, IInterceptor? interceptor = null)
    {
        var identity = Identity(s.Staff);
        return new(s.Management(identity, interceptor), s.Booking(s.Staff), identity, s.Clock);
    }

    private sealed class FixedBatchCommandCount : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
