using System.Data;
using System.Data.Common;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Management;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Theory]
    [InlineData("Branch")]
    [InlineData("Customer")]
    [InlineData("Court")]
    public Task CreateWaitsForRealLifecycleChangeAndRechecksActiveResources(string resource) => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var lifecycle = new HoldBeforeSave();
        var actor = Identity(s.Admin);
        var store = s.Management(actor, lifecycle);
        var writer = resource switch
        {
            "Branch" => new BranchManagement(store).SetActiveAsync(s.Branch.Id, false, s.Branch.RowVersion, Guid.NewGuid(), ct),
            "Court" => new CourtManagement(store).SetActiveAsync(s.Court.Id, false, s.Court.RowVersion, Guid.NewGuid(), ct),
            _ => new CustomerAdministration(store, actor, s.Proofs).DeactivateAsync(s.Customer.Id, s.Customer.RowVersion, Guid.NewGuid(), ct)
        };
        // Court administration takes the branch lock before the court lock.
        var key = resource == "Customer" ? ManagementStore.Resource("Customer", s.Customer.Id) :
            ManagementStore.Resource("Branch", s.Branch.Id);
        var observation = new ObserveLock(key);
        try
        {
            await lifecycle.Entered.Task.WaitAsync(ct);
            var create = s.Booking(s.Staff, interceptor: observation).CreateCounterAsync(
                new(s.Court.Id, At(540, 600)), new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), ct);
            await WaitForSqlLockAsync(s, observation, ct);
            lifecycle.Release.TrySetResult();
            Assert.True((await writer).IsSuccess);
            Assert.Equal(resource == "Customer" ? "BKG_FORBIDDEN" : "VAL_FORMAT", (await create).Error?.Code);
        }
        finally
        {
            lifecycle.Release.TrySetResult();
            await writer;
        }
        Assert.Empty(await s.Db.Bookings.ToArrayAsync(ct));
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync(ct));
    });

    [Theory]
    [InlineData("Tier")]
    [InlineData("Price")]
    [InlineData("Settings")]
    public Task CreateWaitsForConfigurationAndUsesCommittedSnapshot(string kind) => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var slot = new BookingSlot(s.Court.Id, At(990, 1110));
        var pick = new CounterCustomerSelection(s.Customer.Id);
        var preview = Ok(await s.Booking(s.Staff).PreviewCounterAsync(slot, pick, ct)).Quote;
        Assert.Equal(60000m, preview.DepositAmount);
        var resource = kind switch
        {
            "Tier" => SystemConfigurationLocks.Tiers,
            "Price" => SystemConfigurationLocks.Prices,
            _ => SystemConfigurationLocks.Settings
        };
        await using var transaction = await s.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(s.Db, [resource], ct);
        if (kind == "Tier")
        {
            var tier = await s.Db.MembershipTiers.SingleAsync(x => x.Id == s.Customer.MembershipTierId, ct);
            tier.DiscountPercent = 15m;
        }
        else if (kind == "Price")
        {
            var rate = await s.Db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 1020, ct);
            rate.PricePerHour = 140000m;
        }
        else
        {
            var setting = await s.Db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent", ct);
            setting.Value = "0";
        }
        await s.Db.SaveChangesAsync(ct);
        var observation = new ObserveLock(resource);
        var create = s.Booking(s.Staff, interceptor: observation).CreateCounterAsync(slot, pick, CounterContact, NewBookingKey(), Guid.NewGuid(), ct);
        await WaitForSqlLockAsync(s, observation, ct);
        await transaction.CommitAsync(ct);
        var quote = Ok(await create).Snapshot.Quote;
        Assert.Equal(kind switch { "Tier" => (220000m, 187000m, 57000m), "Price" => (250000m, 225000m, 68000m),
            _ => (220000m, 198000m, 0m) }, (quote.OriginalAmount, quote.FinalAmount, quote.DepositAmount));
    });

    [Fact]
    public Task WaitForSequenceUsesFreshOnlineLeadAndRollsBackWithoutAllocation() => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        s.Clock.Now = new(Wednesday.AddHours(8).AddMinutes(30), TimeSpan.FromHours(7));
        var key = "AeroZone:BookingCodeSequence:20261209";
        await using var transaction = await s.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(s.Db, [key], ct);
        var observation = new ObserveLock(key);
        var create = s.Booking(s.CustomerUser, interceptor: observation).CreateOnlinePayAtCounterAsync(
            new(s.OtherCourt.Id, At(540, 600)), OnlineContact, NewBookingKey(), Guid.NewGuid(), ct);
        await WaitForSqlLockAsync(s, observation, ct);
        s.Clock.Now = s.Clock.Now.AddSeconds(1);
        await transaction.CommitAsync(ct);
        Assert.Equal("BKG_PAST", (await create).Error?.Code);
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync(ct));
        Assert.Empty(await s.Db.Bookings.ToArrayAsync(ct));
    });

    [Fact]
    public Task PreviewWaitsForCoherentConfigurationWithoutWriting() => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var audits = await s.Db.AuditLogs.CountAsync(ct);
        await using var transaction = await s.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(s.Db, [SystemConfigurationLocks.Tiers, SystemConfigurationLocks.Prices, SystemConfigurationLocks.Settings], ct);
        (await s.Db.MembershipTiers.SingleAsync(x => x.Id == s.Customer.MembershipTierId, ct)).DiscountPercent = 15m;
        (await s.Db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 1020, ct)).PricePerHour = 140000m;
        (await s.Db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent", ct)).Value = "50";
        await s.Db.SaveChangesAsync(ct);
        var observation = new ObserveLock(SystemConfigurationLocks.Tiers);
        var preview = s.Booking(s.Staff, interceptor: observation)
            .PreviewCounterAsync(new(s.Court.Id, At(990, 1110)), new(s.Customer.Id), ct);
        await WaitForSqlLockAsync(s, observation, ct);
        await transaction.CommitAsync(ct);
        var quote = Ok(await preview).Quote;
        Assert.Equal((250000m, 15m, 212500m, 50m, 107000m),
            (quote.OriginalAmount, quote.DiscountPercent, quote.FinalAmount, quote.DepositPercentSnapshot, quote.DepositAmount));
        Assert.Empty(await s.Db.Bookings.ToArrayAsync(ct));
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync(ct));
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync(ct));
        Assert.Equal(audits, await s.Db.AuditLogs.CountAsync(ct));
    });

    [Fact]
    public Task SequenceWaitAcceptsExactLeadAndUsesSameFinalSecondForDeadline() => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        await s.SetSettingsAsync(("DepositDeadlineHours", "1"), ("MinOnlineLeadMinutes", "120"));
        s.Clock.Now = new(Wednesday.AddHours(6).AddMinutes(59).AddSeconds(59), TimeSpan.FromHours(7));
        var key = "AeroZone:BookingCodeSequence:20261209";
        await using var transaction = await s.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(s.Db, [key], ct);
        var observation = new ObserveLock(key);
        var create = s.Booking(s.CustomerUser, interceptor: observation).CreateOnlinePayAtCounterAsync(
            new(s.OtherCourt.Id, At(540, 600)), OnlineContact, NewBookingKey(), Guid.NewGuid(), ct);
        await WaitForSqlLockAsync(s, observation, ct);
        s.Clock.Now = s.Clock.Now.AddMilliseconds(1999);
        await transaction.CommitAsync(ct);
        var result = Ok(await create);
        var row = await s.Db.Bookings.AsNoTracking().SingleAsync(x => x.Id == result.Id, ct);
        Assert.Equal(Wednesday.AddHours(7), row.CreatedAt);
        Assert.Equal(Wednesday.AddHours(8), row.DepositDeadlineAt);
        Assert.Equal(row.DepositDeadlineAt, row.HoldExpiresAt);
        Assert.Equal(row.CreatedAt, await s.Db.AuditLogs.Where(x => x.Action == "Booking.Created").Select(x => x.CreatedAt).SingleAsync(ct));
    });

    [Fact]
    public Task ContendingSameCourtCreatesCommitExactlyOneBooking() => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        var secondStaff = await s.Db.Users.SingleAsync(x => x.Username == "staff1_2", ct);
        var secondCustomer = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002", ct);
        secondCustomer.OriginBranchId = s.Branch.Id;
        await s.Db.SaveChangesAsync(ct);
        var beforeCommit = new HoldAfterSave(4);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var first = s.Booking(s.Staff, interceptor: beforeCommit).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), ct);
        try
        {
            await beforeCommit.Entered.Task.WaitAsync(ct);
            var observation = new ObserveLock(ManagementStore.Resource("Court", s.Court.Id));
            var second = s.Booking(secondStaff, interceptor: observation).CreateCounterAsync(
                slot, new(secondCustomer.Id), CounterContact, NewBookingKey(), Guid.NewGuid(), ct);
            await WaitForSqlLockAsync(s, observation, ct);
            beforeCommit.Release.TrySetResult();
            Assert.Equal("BK20261209-001", Ok(await first).Code);
            Assert.Equal("BKG_OVERLAP", (await second).Error?.Code);
        }
        finally
        {
            beforeCommit.Release.TrySetResult();
            await first;
        }
        Assert.Single(await s.Db.Bookings.ToArrayAsync(ct));
        Assert.Equal(1, (await s.Db.BookingCodeSequences.SingleAsync(ct)).LastSequence);
        Assert.Equal(2, await s.Db.BookingPriceDetails.CountAsync(ct));
        Assert.Single(await s.Db.AuditLogs.Where(x => x.Action == "Booking.Created" && x.Outcome == AuditOutcome.Succeeded).ToArrayAsync(ct));

        await using var maintenance = new SqlConnection(s.Db.Database.GetConnectionString());
        await maintenance.OpenAsync(ct);
        await using var plan = maintenance.CreateCommand();
        plan.CommandText = """
            SELECT COUNT(*) FROM sys.dm_exec_query_stats AS stats
            CROSS APPLY sys.dm_exec_sql_text(stats.sql_handle) AS txt
            CROSS APPLY sys.dm_exec_query_plan(stats.plan_handle) AS qp
            WHERE qp.dbid = DB_ID() AND txt.text LIKE N'%READCOMMITTEDLOCK, FORCESEEK%'
              AND qp.query_plan.exist('
                  declare default element namespace "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
                  //RelOp[@PhysicalOp="Index Seek"]/IndexScan/Object[@Index="[UX_AuditLogs_ActorKey_Operation_RequestKey]"]
              ') = 1;
            """;
        Assert.True((int)(await plan.ExecuteScalarAsync(ct))! > 0, "Expected a receipt index seek in the executed SQL plan.");
    });

    [Fact]
    public Task SameDateAcrossCourtsContendsOnSequenceWithoutDuplicateCodes() => WithScenarioAsync(async s =>
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        var another = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002", ct);
        var firstSlot = new BookingSlot(s.Court.Id, At(540, 600));
        var otherSlot = new BookingSlot(s.OtherCourt.Id, At(540, 600));
        // Use a different authenticated user/customer for the online request.
        var otherUser = await s.Db.Users.SingleAsync(x => x.Id == another.UserId, ct);
        var beforeInsert = new HoldAfterSave(1);
        var firstKey = NewBookingKey();
        var secondKey = NewBookingKey();
        var first = s.Booking(s.Admin, interceptor: beforeInsert).CreateCounterAsync(
            firstSlot, new(s.Customer.Id), CounterContact, firstKey, Guid.NewGuid(), ct);
        try
        {
            await beforeInsert.Entered.Task.WaitAsync(ct);
            var observation = new ObserveLock("AeroZone:BookingCodeSequence:20261209");
            var second = s.Booking(otherUser, interceptor: observation).CreateOnlinePayAtCounterAsync(otherSlot, OnlineContact, secondKey, Guid.NewGuid(), ct);
            await WaitForSqlLockAsync(s, observation, ct);
            beforeInsert.Release.TrySetResult();
            var left = await first;
            var right = await second;
            Assert.True(left.IsSuccess || right.IsSuccess);
            // One request may lose a Serializable range-lock race. A new caller attempt is safe after the explicit rejection.
            if (!left.IsSuccess)
            {
                Assert.Equal("BKG_CONCURRENCY", left.Error.Code);
                left = await s.Booking(s.Admin).CreateCounterAsync(firstSlot, new(s.Customer.Id), CounterContact, firstKey, Guid.NewGuid(), ct);
            }
            if (!right.IsSuccess)
            {
                Assert.Equal("BKG_CONCURRENCY", right.Error.Code);
                right = await s.Booking(otherUser).CreateOnlinePayAtCounterAsync(otherSlot, OnlineContact, secondKey, Guid.NewGuid(), ct);
            }
            Assert.Equal(new[] { "BK20261209-001", "BK20261209-002" }, new[] { Ok(left).Code, Ok(right).Code }.Order());
        }
        finally
        {
            beforeInsert.Release.TrySetResult();
            await first;
        }
        Assert.Equal(2, await s.Db.Bookings.CountAsync(ct));
        Assert.Equal(2, (await s.Db.BookingCodeSequences.SingleAsync(ct)).LastSequence);
    });

    private static async Task WaitForSqlLockAsync(Scenario s, ObserveLock observer, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var pid = await observer.Session.Task.WaitAsync(timeout.Token);
        await using var maintenance = new SqlConnection(s.Db.Database.GetConnectionString());
        await maintenance.OpenAsync(timeout.Token);
        await using var command = maintenance.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM sys.dm_tran_locks
            WHERE request_session_id=@pid AND resource_type='APPLICATION' AND request_status='WAIT';
            """;
        command.Parameters.Add("@pid", SqlDbType.Int).Value = pid;
        while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
            await Task.Delay(15, timeout.Token);
    }

    private sealed class ObserveLock(string resource) : DbCommandInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.Connection is SqlConnection sql && command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal) &&
                command.Parameters.Cast<DbParameter>().Any(x => Equals(x.Value, resource)))
                Session.TrySetResult(sql.ServerProcessId);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class HoldAfterSave(int target) : SaveChangesInterceptor
    {
        private int saves;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.Database.CurrentTransaction is not null && ++saves == target)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class HoldBeforeSave : SaveChangesInterceptor
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.Database.CurrentTransaction is not null)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
