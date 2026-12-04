using AeroZone.Application;
using AeroZone.Domain;
using Xunit;
using static AeroZone.Domain.BookingStatus;

namespace AeroZone.UnitTests;

public sealed class BookingLifecycleRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 17, 0, 0, TimeSpan.FromHours(7));

    public static TheoryData<BookingStatus, BookingStatus, bool> StateMatrix()
    {
        // SRS §6.2, ordered Pending, Confirmed, CheckedIn, Completed, Cancelled, NoShow.
        BookingStatus[] states = [Pending, Confirmed, CheckedIn, Completed, Cancelled, NoShow];
        string[] transitions = ["010010", "101011", "000100", "000000", "000000", "000000"];
        var cases = new TheoryData<BookingStatus, BookingStatus, bool>();
        for (var source = 0; source < states.Length; source++)
            for (var target = 0; target < states.Length; target++)
                cases.Add(states[source], states[target], transitions[source][target] == '1');
        return cases;
    }

    [Theory]
    [MemberData(nameof(StateMatrix))]
    public void StateChangingEdgesMatchSrsMatrix(BookingStatus source, BookingStatus target, bool expected)
    {
        var outcomes = Enum.GetValues<BookingLifecycleOperation>()
            .Select(operation => BookingLifecycleRules.Transition(operation, BookingType.Single, source, target)).ToArray();

        if (source != target)
            Assert.Equal(expected, outcomes.Any(outcome => outcome.IsSuccess));
        else
            Assert.Equal(source switch { Pending => 2, Confirmed or Completed => 1, _ => 0 }, outcomes.Count(x => x.IsSuccess));
        Assert.All(outcomes.Where(x => x.IsSuccess), result => Assert.Equal(target, result.Data));
        Assert.All(outcomes.Where(x => !x.IsSuccess), result => Assert.Equal("BKG_INVALID_STATE", result.Error?.Code));
    }

    [Fact]
    public void ConfirmedCanReturnToPendingOnlyThroughSingleReschedule()
    {
        foreach (var operation in Enum.GetValues<BookingLifecycleOperation>())
        {
            var expected = operation == BookingLifecycleOperation.Reschedule;
            Assert.Equal(expected, BookingLifecycleRules.Transition(operation, BookingType.Single, Confirmed, Pending).IsSuccess);
            Assert.False(BookingLifecycleRules.Transition(operation, BookingType.Fixed, Confirmed, Pending).IsSuccess);
            Assert.False(BookingLifecycleRules.Transition(operation, BookingType.WalkIn, Confirmed, Pending).IsSuccess);
        }

        Assert.True(BookingLifecycleRules.Transition(BookingLifecycleOperation.Reschedule, BookingType.Single, Confirmed, Confirmed).IsSuccess);
        Assert.False(BookingLifecycleRules.Transition(BookingLifecycleOperation.Reschedule, BookingType.Fixed, Pending, Pending).IsSuccess);
        Assert.True(BookingLifecycleRules.Transition(BookingLifecycleOperation.AdjustCompleted, BookingType.Single, Completed, Completed).IsSuccess);
        Assert.False(BookingLifecycleRules.Transition(0, BookingType.Single, Pending, Pending).IsSuccess);
        Assert.False(BookingLifecycleRules.Transition(BookingLifecycleOperation.CheckIn, 0, Confirmed, CheckedIn).IsSuccess);
        Assert.False(BookingLifecycleRules.Transition(BookingLifecycleOperation.CheckIn, BookingType.Single, 0, CheckedIn).IsSuccess);
    }

    [Theory]
    [InlineData(0, 0, 20_000, 20_000, Pending, 40_000, 178_000)]
    [InlineData(20_000, 0, 40_000, 60_000, Confirmed, 0, 138_000)]
    [InlineData(0, 0, 198_000, 198_000, Confirmed, 0, 0)]
    [InlineData(50_000, 10_000, 20_000, 70_000, Confirmed, 0, 128_000)]
    [InlineData(50_000, 10_000, 19_999, 69_999, Pending, 1, 128_001)]
    public void DepositAppliesGrossCollectionCapAndNetConfirmation(int paid, int reserved, int amount, int newPaid,
        BookingStatus status, int remainingDeposit, int maximumCollectible)
    {
        var result = BookingLifecycleRules.PlanDeposit(BookingType.Single, Pending,
            new(198_000, 60_000, paid, reserved), paid, amount, PaymentMethod.Cash);

        var plan = Assert.IsType<BookingDepositPlan>(result.Data);
        Assert.Equal(status, plan.Status);
        Assert.Equal(newPaid, plan.Balance.PaidAmount);
        Assert.Equal(reserved, plan.Balance.ReservedRefund);
        Assert.Equal(newPaid - reserved, plan.Balance.NetPaid);
        Assert.Equal(remainingDeposit, plan.Balance.RemainingDeposit);
        Assert.Equal(maximumCollectible, plan.Balance.MaximumCollectible);
    }

    [Fact]
    public void InvalidAmountsStatesAndLedgerFailWithoutAPlan()
    {
        var balance = new BookingDepositBalance(198_000, 60_000, 50_000, 10_000);
        foreach (var amount in new[] { 0m, -1m, 1.5m, 1_000_000_000_000_000_000m })
            Assert.Equal("VAL_FORMAT", Plan(balance, 50_000, amount).Error?.Code);

        Assert.Equal("PAY_EXCEEDS", Plan(balance, 50_000, 148_001).Error?.Code);
        Assert.Equal("PAY_EXCEEDS", Plan(balance with { PaidAmount = 0, ReservedRefund = 0 }, 0, 198_001).Error?.Code);
        Assert.Equal("PAY_LEDGER_INCONSISTENT", Plan(balance, 49_999, 1).Error?.Code);
        Assert.Equal("PAY_LEDGER_INCONSISTENT", Plan(balance with { ReservedRefund = 50_001 }, 50_000, 1).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingLifecycleRules.PlanDeposit(BookingType.Single, Pending, balance, 50_000, 1, 0).Error?.Code);
        Assert.Equal("BKG_INVALID_STATE", BookingLifecycleRules.PlanDeposit(BookingType.Single, Confirmed,
            balance with { DepositAmount = 0 }, 50_000, 1, PaymentMethod.Cash).Error?.Code);
    }

    [Theory]
    [InlineData(BookingChannel.Counter, -1, true)]
    [InlineData(BookingChannel.Counter, 0, false)]
    [InlineData(BookingChannel.System, -1, true)]
    [InlineData(BookingChannel.System, 0, false)]
    public void CounterAndSystemDeadlineIsExclusiveAtStart(BookingChannel channel, int offset, bool expected)
    {
        Assert.Equal(expected, BookingLifecycleRules.CheckDepositDeadline(channel,
            Start.DateTime.AddDays(-1), Start.DateTime, null, null, Start.AddSeconds(offset).ToUniversalTime()) is null);
    }

    [Theory]
    [InlineData(0, -1, true)]
    [InlineData(0, 0, false)]
    [InlineData(30, 0, true)]
    [InlineData(30, 1, false)]
    [InlineData(30, 30, false)]
    public void OnlineDeadlineIsInclusiveAtDAndExclusiveAtH(int holdAfterDeadline, int offset, bool expected)
    {
        var deadline = Start.AddMinutes(-5);
        Assert.Equal(expected, BookingLifecycleRules.CheckDepositDeadline(BookingChannel.Online,
            Start.DateTime.AddDays(-1), Start.DateTime, deadline.DateTime, deadline.DateTime.AddSeconds(holdAfterDeadline),
            deadline.AddSeconds(offset), hasPayRef: holdAfterDeadline > 0) is null);
    }

    [Fact]
    public void MalformedPersistedDeadlineSnapshotsFailClosed()
    {
        var created = Start.DateTime.AddDays(-1);
        var end = Start.DateTime;
        var deadline = end.AddMinutes(-5);
        Assert.All(new (DateTime? Deadline, DateTime? Hold)[]
        {
            (null, null), (deadline, null), (null, deadline), (deadline, deadline.AddSeconds(-1)),
            (deadline, end.AddSeconds(1)), (created.AddSeconds(-1), deadline)
        }, snapshot => Assert.Equal("BKG_INVALID_STATE", BookingLifecycleRules.CheckDepositDeadline(BookingChannel.Online,
            created, end, snapshot.Deadline, snapshot.Hold, Start.AddMinutes(-10))?.Code));
        Assert.Equal("BKG_INVALID_STATE", BookingLifecycleRules.CheckDepositDeadline(BookingChannel.Counter,
            created, end, deadline, deadline, Start.AddMinutes(-10))?.Code);
        Assert.Equal("BKG_INVALID_STATE", BookingLifecycleRules.CheckDepositDeadline(BookingChannel.Online,
            created, end, deadline, deadline.AddSeconds(1), Start.AddMinutes(-10))?.Code);
    }

    [Fact]
    public void LifecycleRequestUsesCanonicalEightByteRowVersionAndEvidenceHash()
    {
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, BookingLifecycleRequest.ParseVersion("AQIDBAUGBwg="));
        Assert.All(new[] { null, "", "abcdefgh=", "AQIDBAUGBwh=", "AQIDBAUGBw==", "AQIDBAUGBwgA", " AQIDBAUGBwg=" },
            value => Assert.Null(BookingLifecycleRequest.ParseVersion(value)));
        var evidence = new AeroZone.Application.Abstractions.DepositEvidence(true, " 123456 ", "00-12 34", " Ref-01 ", Start, "DelayedEntry");
        var canonical = BookingLifecycleRequest.NormalizeEvidence(evidence);
        var equivalent = BookingLifecycleRequest.NormalizeEvidence(evidence with { BankBin = "123456", AccountNumber = "001234",
            ReferenceCode = "Ref-01", ActualReceivedAt = Start.ToUniversalTime().AddMilliseconds(500) });
        var hash = BookingLifecycleRequest.HashDeposit(8, 25_000m, PaymentMethod.BankTransfer, canonical);
        Assert.Equal(hash, BookingLifecycleRequest.HashDeposit(8, 25_000.00m, PaymentMethod.BankTransfer, equivalent));
        Assert.NotEqual(hash, BookingLifecycleRequest.HashDeposit(8, 25_001m, PaymentMethod.BankTransfer, canonical));
        Assert.NotEqual(hash, BookingLifecycleRequest.HashDeposit(8, 25_000m, PaymentMethod.BankTransfer, canonical! with { ReferenceCode = "Ref-02" }));
        Assert.NotEqual(BookingLifecycleRequest.HashCheckIn(8), BookingLifecycleRequest.HashCheckIn(9));
    }

    [Theory]
    [InlineData(30, -1801, false)]
    [InlineData(30, -1800, true)]
    [InlineData(30, 1800, true)]
    [InlineData(30, 1801, false)]
    [InlineData(0, 0, true)]
    [InlineData(0, 1, false)]
    [InlineData(120, 3599, true)]
    [InlineData(120, 3600, false)]
    [InlineData(120, 3601, false)]
    public void CheckInUsesSnapshotGraceAndExclusiveEnd(int grace, int secondsFromStart, bool expected)
    {
        var now = Start.AddSeconds(secondsFromStart);
        var result = BookingLifecycleRules.PlanCheckIn(BookingType.Single, Confirmed, Start.DateTime,
            Start.DateTime.AddHours(1), grace, now.ToUniversalTime().AddMilliseconds(500));
        Assert.Equal(expected, result.IsSuccess);
        if (result.IsSuccess)
            Assert.Equal(now.DateTime, result.Data);
    }

    [Fact]
    public void CheckInHandlesMidnightAndDeniesEveryOtherStateEvenInsideTheWindow()
    {
        var lateStart = Start.AddHours(6);
        var midnight = lateStart.AddHours(1);
        Assert.True(BookingLifecycleRules.PlanCheckIn(BookingType.Single, Confirmed, lateStart.DateTime,
            midnight.DateTime, 120, midnight.AddSeconds(-1).ToUniversalTime()).IsSuccess);
        Assert.False(BookingLifecycleRules.PlanCheckIn(BookingType.Single, Confirmed, lateStart.DateTime,
            midnight.DateTime, 120, midnight.ToUniversalTime()).IsSuccess);
        Assert.All(new[] { Pending, CheckedIn, Completed, Cancelled, NoShow, (BookingStatus)0 }, state =>
            Assert.Equal("BKG_INVALID_STATE", BookingLifecycleRules.PlanCheckIn(BookingType.Single, state, lateStart.DateTime,
                midnight.DateTime, 120, lateStart).Error?.Code));
    }

    private static AeroZone.Application.Common.Result<BookingDepositPlan> Plan(BookingDepositBalance balance,
        decimal ledgerPaid, decimal amount) =>
        BookingLifecycleRules.PlanDeposit(BookingType.Single, Pending, balance, ledgerPaid, amount, PaymentMethod.Cash);
}
