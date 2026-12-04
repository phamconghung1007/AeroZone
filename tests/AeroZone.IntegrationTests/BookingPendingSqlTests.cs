using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task ConcurrentOnlineRequestsAcrossCourtsAndBranchesRespectGlobalCustomerCapacity() => WithScenarioAsync(async s =>
    {
        const int requests = 8;
        var courts = await s.Db.Courts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Id).Take(requests).ToArrayAsync();
        Assert.Equal(requests, courts.Length);
        Assert.True(courts.Select(x => x.BranchId).Distinct().Count() > 1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var ct = deadline.Token;
        var tasks = courts.Select(async (court, i) =>
        {
            var slot = new BookingSlot(court.Id, At(540, 600, i));
            var key = $"parallel{i}";
            await release.Task.WaitAsync(ct);
            var result = await IndependentBooking(s, s.CustomerUser).CreateOnlinePayAtCounterAsync(
                slot, OnlineContact, key, Guid.NewGuid(), ct);
            return (Slot: slot, Key: key, Result: result);
        }).ToArray();
        release.SetResult();
        var results = await Task.WhenAll(tasks);
        var accepted = results.Where(x => x.Result.IsSuccess).ToArray();
        var rejected = results.Where(x => !x.Result.IsSuccess).ToArray();
        Assert.Equal(3, accepted.Length);
        Assert.Equal(requests - 3, rejected.Length);
        Assert.All(rejected, x => Assert.Equal("BKG_PENDING_LIMIT", x.Result.Error?.Code));
        Assert.Equal(3, await s.Db.Bookings.CountAsync(ct));
        Assert.Equal(3, await s.Db.AuditLogs.CountAsync(x => x.RequestKey != null, ct));
        Assert.Equal(3, await s.Db.BookingCodeSequences.SumAsync(x => x.LastSequence, ct));
        Assert.Equal(6, await s.Db.BookingPriceDetails.CountAsync(ct));
        Assert.All(accepted, x => Assert.Equal(BookingStatus.Pending, x.Result.Data!.Status));

        var original = accepted[0];
        var denied = rejected[0];
        var ownerService = s.Booking(s.CustomerUser);
        var replay = Ok(await ownerService.CreateOnlinePayAtCounterAsync(original.Slot, OnlineContact, original.Key, Guid.NewGuid(), ct));
        Assert.True(replay.IsReplay);
        Assert.Equal(original.Result.Data!.Id, replay.Id);

        var counter = Ok(await s.Booking(s.Admin).CreateCounterAsync(denied.Slot with { Times = At(660, 720, 12) },
            new(s.Customer.Id), CounterContact, "countercapacity", Guid.NewGuid(), ct));
        Assert.Equal(BookingStatus.Pending, counter.Status);
        Assert.Equal("BKG_PENDING_LIMIT", (await ownerService.CreateOnlinePayAtCounterAsync(
            denied.Slot, OnlineContact, denied.Key, Guid.NewGuid(), ct)).Error?.Code);

        var otherCustomerUser = await s.Db.Users.SingleAsync(x => x.Username == "customer2", ct);
        var independent = Ok(await s.Booking(otherCustomerUser).CreateOnlinePayAtCounterAsync(
            denied.Slot, OnlineContact, denied.Key, Guid.NewGuid(), ct));
        Assert.Equal(BookingStatus.Pending, independent.Status);

        await s.SetSettingsAsync(("MaxPendingPerCustomer", "1"));
        var anotherDeniedSlot = rejected[1].Slot;
        Assert.Equal("BKG_PENDING_LIMIT", (await ownerService.CreateOnlinePayAtCounterAsync(
            anotherDeniedSlot, OnlineContact, rejected[1].Key, Guid.NewGuid(), ct)).Error?.Code);
        await s.SetSettingsAsync(("DepositPercent", "0"));
        var confirmed = Ok(await ownerService.CreateOnlinePayAtCounterAsync(
            anotherDeniedSlot, OnlineContact, rejected[1].Key, Guid.NewGuid(), ct));
        Assert.Equal(BookingStatus.Confirmed, confirmed.Status);
        Assert.Equal(0m, confirmed.Snapshot.Quote.DepositAmount);
        Assert.Equal(3, await s.Db.Bookings.CountAsync(x => x.CustomerId == s.Customer.Id &&
            x.Channel == BookingChannel.Online && x.Status == BookingStatus.Pending, ct));
        await AssertNoLedgerAsync(s.Db);
        output.WriteLine($"requests={results.Length}; courts={courts.Length}; branches={courts.Select(x => x.BranchId).Distinct().Count()}; " +
            $"createdPending={accepted.Length}; BKG_PENDING_LIMIT={rejected.Length}");
    });

    [Fact]
    public Task PendingLimitCountsExpiredAndExcludesOtherChannelsAndStatusesAtBoundaries() => WithScenarioAsync(async s =>
    {
        await s.SetSettingsAsync(("MaxPendingPerCustomer", "1"));
        var date = DateOnly.FromDateTime(Wednesday);
        var schedule = new FixedSchedule
        {
            CourtId = s.OtherCourt.Id, CustomerId = s.Customer.Id, DayOfWeek = Wednesday.DayOfWeek,
            StartMinute = 420, EndMinute = 480, StartDate = date, EndDate = date, IsActive = true,
            CreatedByUserId = s.Admin.Id, CreatedAt = Wednesday.AddDays(-2)
        };
        s.Db.FixedSchedules.Add(schedule);
        await s.Db.SaveChangesAsync();
        var system = Stored(s, s.OtherCourt.Id, 420, 480, BookingStatus.Pending);
        system.BookingType = BookingType.Fixed;
        system.Channel = BookingChannel.System;
        system.FixedScheduleId = schedule.Id;
        system.OriginalAmount = system.FinalAmount = 100_000m;
        system.DepositAmount = 30_000m;
        system.DepositPercentSnapshot = 30m;
        var counter = Stored(s, s.OtherCourt.Id, 540, 600, BookingStatus.Pending);
        counter.OriginalAmount = counter.FinalAmount = 100_000m;
        counter.DepositAmount = 30_000m;
        counter.DepositPercentSnapshot = 30m;
        s.Db.Bookings.AddRange(system, counter);
        var excluded = new[]
        {
            (BookingStatus.Confirmed, 1), (BookingStatus.CheckedIn, -1), (BookingStatus.Completed, -2),
            (BookingStatus.Cancelled, 2), (BookingStatus.NoShow, -3)
        };
        s.Db.Bookings.AddRange(excluded.Select(x => OnlineFixture(s, x.Item1, x.Item2)));
        await s.Db.SaveChangesAsync();
        var service = s.Booking(s.CustomerUser);
        var firstSlot = new BookingSlot(s.Court.Id, At(540, 600));
        var nextSlot = new BookingSlot(s.Court.Id, At(720, 780));
        var first = Ok(await service.CreateOnlinePayAtCounterAsync(firstSlot, OnlineContact, "one", Guid.NewGuid(), default));
        Assert.Equal(BookingStatus.Pending, first.Status);
        s.Clock.Now = s.Clock.Now.AddHours(3);
        Assert.True(first.HoldExpiresAt < s.Clock.Now.DateTime);
        Assert.Equal("BKG_PENDING_LIMIT", (await service.CreateOnlinePayAtCounterAsync(
            nextSlot, OnlineContact, "next", Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.RequestKey != null));
        Assert.Equal(2, await s.Db.BookingPriceDetails.CountAsync());
        Assert.Equal(1, await s.Db.BookingCodeSequences.SumAsync(x => x.LastSequence));

        var expiredRow = await s.Db.Bookings.SingleAsync(x => x.Id == first.Id);
        expiredRow.Status = BookingStatus.Cancelled;
        expiredRow.CancelledAt = s.Clock.Now.DateTime;
        expiredRow.CancelReason = "Fixture hết hạn";
        await s.Db.SaveChangesAsync();
        var replacement = Ok(await service.CreateOnlinePayAtCounterAsync(nextSlot, OnlineContact, "next", Guid.NewGuid(), default));
        Assert.Equal(BookingStatus.Pending, replacement.Status);

        await s.SetSettingsAsync(("MaxPendingPerCustomer", "20"));
        s.Db.Bookings.AddRange(Enumerable.Range(8, 18).Select(i => OnlineFixture(s, BookingStatus.Pending, i)));
        await s.Db.SaveChangesAsync();
        var twentieth = Ok(await service.CreateOnlinePayAtCounterAsync(new(s.Court.Id, At(900, 960)), OnlineContact,
            "twentieth", Guid.NewGuid(), default));
        Assert.Equal(BookingStatus.Pending, twentieth.Status);
        Assert.Equal("BKG_PENDING_LIMIT", (await service.CreateOnlinePayAtCounterAsync(new(s.Court.Id, At(1080, 1140)),
            OnlineContact, "pastlimit", Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal(20, await s.Db.Bookings.CountAsync(x => x.CustomerId == s.Customer.Id &&
            x.Channel == BookingChannel.Online && x.Status == BookingStatus.Pending));
        Assert.Equal(3, await s.Db.AuditLogs.CountAsync(x => x.RequestKey != null));
        Assert.Equal(6, await s.Db.BookingPriceDetails.CountAsync());
        Assert.Equal(3, await s.Db.BookingCodeSequences.SumAsync(x => x.LastSequence));
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task PendingCapacityWaitsForSettingsWriterAndUsesLoweredLimit() => WithScenarioAsync(async s =>
    {
        var service = s.Booking(s.CustomerUser);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        _ = Ok(await service.CreateOnlinePayAtCounterAsync(slot, OnlineContact, "existingpending", Guid.NewGuid(), default));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        await using var change = await s.Db.Database.BeginTransactionAsync(ct);
        await AeroZone.Infrastructure.Security.SqlAuthenticationService.LockAsync(s.Db, [SystemConfigurationLocks.Settings], ct);
        await s.SetSettingsAsync(("MaxPendingPerCustomer", "1"));
        var observer = new ObserveLock(SystemConfigurationLocks.Settings);
        var awaiting = IndependentBooking(s, s.CustomerUser, null, observer).CreateOnlinePayAtCounterAsync(
            new(s.OtherCourt.Id, At(540, 600)), OnlineContact, "waitsetting", Guid.NewGuid(), ct);
        try
        {
            await WaitForSqlLockAsync(s, observer, ct);
        }
        finally
        {
            await change.CommitAsync(ct);
        }
        Assert.Equal("BKG_PENDING_LIMIT", (await awaiting).Error?.Code);
        await AssertSingleCreationAsync(s, slot);
    });

    private static Booking OnlineFixture(Scenario s, BookingStatus status, int days)
    {
        var checkIn = status == BookingStatus.CheckedIn;
        var row = Stored(s, s.OtherCourt.Id, checkIn ? 480 : 540, checkIn ? 540 : 600, status, days);
        row.Channel = BookingChannel.Online;
        row.CreatedByUserId = s.CustomerUser.Id;
        row.ContactPhone = "0987654321";
        row.OriginalAmount = 100_000m;
        row.DepositPercentSnapshot = 30m;
        if (status == BookingStatus.Pending)
        {
            row.FinalAmount = 100_000m;
            row.DepositAmount = 30_000m;
            row.DepositDeadlineAt = row.HoldExpiresAt = row.CreatedAt.AddHours(2);
            return row;
        }

        // These lifecycle fixtures are fully discounted, so no deposit or settlement payment exists.
        row.DiscountPercent = 100m;
        row.CreatedAt = row.StartTime.Date.AddDays(-2);
        if (checkIn)
            row.CheckedInAt = row.StartTime;
        if (status == BookingStatus.Cancelled)
            row.CancelledAt = row.StartTime.Date.AddDays(-1);
        if (status == BookingStatus.NoShow)
            row.UpdatedAt = row.EndTime;
        return row;
    }
}
