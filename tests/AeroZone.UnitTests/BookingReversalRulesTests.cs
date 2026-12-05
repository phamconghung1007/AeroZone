using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class BookingReversalRulesTests
{
    [Theory]
    [InlineData(BookingTermination.Voluntary, true, 198000, 0, 0, 198000)]
    [InlineData(BookingTermination.Voluntary, false, 198000, 0, 60000, 138000)]
    [InlineData(BookingTermination.Voluntary, false, 20000, 0, 20000, 0)]
    [InlineData(BookingTermination.Voluntary, false, 0, 0, 0, 0)]
    [InlineData(BookingTermination.Voluntary, false, 198000, 150000, 60000, 0)]
    [InlineData(BookingTermination.Voluntary, true, 88000, 40000, 0, 48000)]
    [InlineData(BookingTermination.Voluntary, true, 210000, 0, 0, 210000)]
    [InlineData(BookingTermination.DepositExpired, false, 198000, 10000, 0, 188000)]
    [InlineData(BookingTermination.NoShow, true, 198000, 10000, 60000, 128000)]
    public void PolicyUsesNetActualLedgerAndReservesOnlyTheShortfall(BookingTermination kind, bool early, int paid, int reserved,
        int retain, int newRefund)
    {
        var result = BookingReversalRules.Terminate(kind, new(198000, 60000, paid, reserved), paid, early);
        Assert.Equal(new CancellationAmounts(paid, reserved, retain, newRefund), result.Data);
        Assert.Equal(paid - reserved - newRefund, result.Data!.RemainingAfterObligations);
    }

    [Theory]
    [InlineData(BookingStatus.Pending, true)]
    [InlineData(BookingStatus.Confirmed, true)]
    [InlineData(BookingStatus.CheckedIn, false)]
    [InlineData(BookingStatus.Completed, false)]
    [InlineData(BookingStatus.Cancelled, false)]
    [InlineData(BookingStatus.NoShow, false)]
    public void VoluntaryCancellationRequiresEligibleStatusAndStrictlyFutureStart(BookingStatus status, bool eligible)
    {
        var start = new DateTime(2026, 12, 5, 18, 0, 0);
        Assert.Equal(eligible, BookingReversalRules.CanCancel(status, start, start.AddSeconds(-1)));
        Assert.False(BookingReversalRules.CanCancel(status, start, start));
        Assert.False(BookingReversalRules.CanCancel(status, start, start.AddSeconds(1)));
    }

    [Theory]
    [InlineData(Role.Staff, BookingStatus.Pending, 12000)]
    [InlineData(Role.Staff, BookingStatus.Confirmed, 12000)]
    [InlineData(Role.Staff, BookingStatus.CheckedIn, 12000)]
    [InlineData(Role.Staff, BookingStatus.Completed, 0)]
    [InlineData(Role.Staff, BookingStatus.Cancelled, 5000)]
    [InlineData(Role.Staff, BookingStatus.NoShow, 5000)]
    [InlineData(Role.Manager, BookingStatus.Completed, 210000)]
    [InlineData(Role.Admin, BookingStatus.Cancelled, 210000)]
    [InlineData(Role.Customer, BookingStatus.Cancelled, 0)]
    public void DirectRequestCannotReserveProtectedMoney(Role role, BookingStatus status, int expected)
    {
        Assert.Equal(expected, BookingReversalRules.DirectBookingLimit(role, status, new(198000, 60000, 220000, 10000), 5000));
    }

    [Fact]
    public void RefundStateMachineCoversEveryEdgeAndRejectsTerminalReopening()
    {
        var allowed = new HashSet<(RefundStatus, RefundStatus)>
        {
            (RefundStatus.Pending, RefundStatus.Approved), (RefundStatus.Pending, RefundStatus.Rejected),
            (RefundStatus.Approved, RefundStatus.Completed), (RefundStatus.Approved, RefundStatus.Rejected)
        };
        foreach (var from in Enum.GetValues<RefundStatus>())
        foreach (var to in Enum.GetValues<RefundStatus>())
            Assert.Equal(allowed.Contains((from, to)), BookingReversalRules.CanMoveRefund(from, to));
    }

    [Fact]
    public void ValidatesXorMoneyAndSeparateOutsideBalance()
    {
        Assert.True(new RefundSource(1, null).IsValid);
        Assert.True(new RefundSource(null, (long)int.MaxValue + 1).IsValid);
        Assert.False(new RefundSource(null, null).IsValid);
        Assert.False(new RefundSource(1, 1).IsValid);
        Assert.False(new RefundSource(0, null).IsValid);
        Assert.False(BookingReversalRules.PositiveMoney(0));
        Assert.False(BookingReversalRules.PositiveMoney(1.5m));
        Assert.True(BookingReversalRules.PositiveMoney(1));
        Assert.Null(BookingReversalRules.OutsideBalance(10000, 6000, 2000, 3000));
        Assert.Equal(1000m, BookingReversalRules.OutsideBalance(10000, 6000, 2000, 1000));
        Assert.False(BookingReversalRules.ValidBalance(new(10000, 6000, 5000, 5100), 5000));
        Assert.False(BookingReversalRules.ValidBalance(new(10000, 6000, 5000, 2000), 6000));
    }

    [Fact]
    public void InvoicePreservesHalfDongAndNeverShowsPostCompletionRefundAsDue()
    {
        var start = new DateTime(2026, 12, 5, 23, 0, 0);
        var half = start.AddMinutes(30);
        var end = start.AddHours(1);
        BookingBlockSnapshot[] blocks = [new(start, half, 80001, 40000.5m), new(half, end, 120000, 60000)];
        Assert.True(InvoiceRules.ValidPriceSnapshot(start, end, blocks, 100001, 10, 90001));
        Assert.False(InvoiceRules.ValidPriceSnapshot(start, end, blocks, 100000, 10, 90000));
        Assert.False(InvoiceRules.ValidPriceSnapshot(start, end, [blocks[1], blocks[0]], 100001, 10, 90001));
        Assert.False(InvoiceRules.ValidPriceSnapshot(start, end, [], 0, 0, 0));
        var balance = new BookingDepositBalance(90001, 28000, 70000, 5000);
        Assert.Equal(0, InvoiceRules.Remaining(BookingStatus.Completed, balance));
        Assert.Equal(0, InvoiceRules.Remaining(BookingStatus.Cancelled, balance));
        Assert.Equal(25001, InvoiceRules.Remaining(BookingStatus.CheckedIn, balance));
    }
}
