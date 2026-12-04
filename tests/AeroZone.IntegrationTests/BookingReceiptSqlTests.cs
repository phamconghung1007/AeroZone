using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task ConcurrentSameKeyEquivalentPayloadCreatesOnceAndReplays() => WithScenarioAsync(async s =>
    {
        const string key = "onlinesamekey";
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var submissions = Enumerable.Range(0, 12).Select(async n =>
        {
            await start.Task.WaitAsync(timeout.Token);
            var contact = (n % 3) switch
            {
                0 => OnlineContact,
                1 => new BookingContact("  Khách trực tuyến ", "0987654321", " "),
                _ => OnlineContact with { Phone = "84987654321" }
            };
            return Ok(await IndependentBooking(s, s.CustomerUser).CreateOnlinePayAtCounterAsync(
                slot, contact, key, Guid.NewGuid(), timeout.Token));
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(submissions);
        var created = Assert.Single(results, x => !x.IsReplay);
        Assert.All(results, x =>
        {
            Assert.Equal((created.Id, created.Code, created.DepositDeadlineAt), (x.Id, x.Code, x.DepositDeadlineAt));
            Assert.Equal(created.Snapshot.Quote.Blocks, x.Snapshot.Quote.Blocks);
        });
        await AssertSingleCreationAsync(s, slot);
        var receipt = await s.Db.AuditLogs.SingleAsync(x => x.RequestKey == key);
        Assert.Equal(($"U:{s.CustomerUser.Id}", "CreateBooking", "Booking.Created"), (receipt.ActorKey, receipt.Operation, receipt.Action));
        Assert.Matches("^[0-9A-F]{64}$", receipt.RequestHash!);
        using var persisted = JsonDocument.Parse(receipt.ResultJson!);
        Assert.Equal(created.Id, Assert.Single(persisted.RootElement.EnumerateObject()).Value.GetInt32());
        Assert.DoesNotContain("0987654321", receipt.NewValues);
        Assert.DoesNotContain(OnlineContact.Name!, receipt.NewValues);
        output.WriteLine($"submissions={results.Length}; created=1; replayed={results.Count(x => x.IsReplay)}; receipts=1");
    });

    [Fact]
    public Task ConcurrentDifferentPayloadConflictsAndSameKeyAcrossActorsIsIndependent() => WithScenarioAsync(async s =>
    {
        const string key = "scopekey";
        var left = new BookingSlot(s.Court.Id, At(540, 600));
        var right = left with { Times = At(540, 600, 1) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new[] { left, right }.Select(async slot =>
        {
            await start.Task.WaitAsync(timeout.Token);
            return await IndependentBooking(s, s.Staff).CreateCounterAsync(slot, new(s.Customer.Id),
                CounterContact, key, Guid.NewGuid(), timeout.Token);
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(tasks);
        var winner = Ok(Assert.Single(results, x => x.IsSuccess));
        var conflict = Assert.Single(results, x => !x.IsSuccess);
        Assert.Equal("IDEMPOTENCY_CONFLICT", conflict.Error?.Code);
        Assert.Null(conflict.Data);
        var originalSlot = winner.Snapshot.Quote.Times == left.Times ? left : right;
        var unbookedSlot = originalSlot == left ? right : left;
        var independent = Ok(await IndependentBooking(s, s.Admin).CreateCounterAsync(unbookedSlot, new(s.Customer.Id),
            CounterContact, key, Guid.NewGuid(), timeout.Token));
        Assert.False(independent.IsReplay);
        Assert.NotEqual(winner.Id, independent.Id);
        var unrelatedKey = await s.Booking(s.Staff).CreateCounterAsync(originalSlot, new(s.Customer.Id), CounterContact,
            "differentkey", Guid.NewGuid(), timeout.Token);
        Assert.Equal("BKG_OVERLAP", unrelatedKey.Error?.Code);
        foreach (var invalidKey in new[] { "SCOPEKEY", key + " ", key + "-", new string('a', 65) })
        {
            var invalid = await s.Booking(s.Staff).CreateCounterAsync(originalSlot, new(s.Customer.Id), CounterContact,
                invalidKey, Guid.NewGuid(), timeout.Token);
            Assert.Equal(("VAL_FORMAT", "requestKey"), (invalid.Error?.Code, invalid.Error?.Field));
            Assert.Null(invalid.Data);
        }
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.RequestKey == key, timeout.Token));
        Assert.Equal(2, await s.Db.Bookings.CountAsync(timeout.Token));
        Assert.Equal(2, await s.Db.BookingCodeSequences.SumAsync(x => x.LastSequence, timeout.Token));
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task ReplayIgnoresCreateOnlyChecksButRequiresCurrentAuthorizationAndUsesPersistedState() => WithScenarioAsync(async s =>
    {
        const string key = "customerrepeat";
        var service = s.Booking(s.CustomerUser);
        var slot = new BookingSlot(s.OtherCourt.Id, At(540, 600));
        var fresh = Ok(await service.CreateOnlinePayAtCounterAsync(slot, OnlineContact, key, Guid.NewGuid(), default));
        var booking = await s.Db.Bookings.SingleAsync(x => x.Id == fresh.Id);
        var price = await s.Db.PriceRules.SingleAsync(x => x.IsActive && x.DayType == DayType.Weekday && x.StartMinute == 360);
        price.PricePerHour += 99_000m;
        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = Wednesday.AddHours(12);
        booking.CancelReason = "Fixture hủy hợp lệ";
        await s.Db.SaveChangesAsync();
        await s.SetSettingsAsync(("DepositPercent", "0"), ("MaxPendingPerCustomer", "1"));
        s.Clock.Now = new(Wednesday.AddDays(1), TimeSpan.FromHours(7));
        var replay = Ok(await service.CreateOnlinePayAtCounterAsync(slot, OnlineContact, key, Guid.NewGuid(), default));
        Assert.True(replay.IsReplay);
        Assert.Equal(BookingStatus.Cancelled, replay.Status);
        Assert.Equal((fresh.Id, fresh.Code, fresh.DepositDeadlineAt, fresh.Snapshot.Quote.FinalAmount),
            (replay.Id, replay.Code, replay.DepositDeadlineAt, replay.Snapshot.Quote.FinalAmount));
        Assert.Equal(fresh.Snapshot.Quote.Blocks, replay.Snapshot.Quote.Blocks);

        var user = s.CustomerUser;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await service.CreateOnlinePayAtCounterAsync(slot, OnlineContact, key, Guid.NewGuid(), default)).Error?.Code);
        var refreshed = s.Booking(user);
        user.IsActive = false;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await refreshed.CreateOnlinePayAtCounterAsync(slot, OnlineContact, key, Guid.NewGuid(), default)).Error?.Code);
        user.IsActive = true;
        s.Customer.UserId = null;
        await s.Db.SaveChangesAsync();
        var lostOwner = await refreshed.CreateOnlinePayAtCounterAsync(slot, OnlineContact with { Notes = "khác" }, key, Guid.NewGuid(), default);
        Assert.Equal("BKG_FORBIDDEN", lostOwner.Error?.Code);
        Assert.Null(lostOwner.Data);
        user.Role = Role.Admin;
        await s.Db.SaveChangesAsync();
        Assert.Equal("BKG_FORBIDDEN", (await s.Booking(user).CreateOnlinePayAtCounterAsync(
            slot, OnlineContact, key, Guid.NewGuid(), default)).Error?.Code);
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task CounterReplayDoesNotRequireExpiredLookupButCannotCrossCurrentBranch() => WithScenarioAsync(async s =>
    {
        var other = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002");
        other.OriginBranchId = s.OtherCourt.BranchId;
        await s.Db.SaveChangesAsync();
        var lookup = Ok(await s.Customers(s.Staff).LookupAsync(other.PhoneNumber, Guid.NewGuid(), default));
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        const string key = "counterexact";
        var service = s.Booking(s.Staff);
        var created = Ok(await service.CreateCounterAsync(slot, new(other.Id, lookup.BookingSelectionProof),
            CounterContact, key, Guid.NewGuid(), default));
        s.Clock.Now = s.Clock.Now.AddMinutes(5);
        var same = Ok(await service.CreateCounterAsync(slot, new(other.Id), CounterContact, key, Guid.NewGuid(), default));
        Assert.Equal(created.Id, same.Id);
        Assert.True(same.IsReplay);
        s.Staff.BranchId = s.OtherCourt.BranchId;
        await s.Db.SaveChangesAsync();
        var denied = await s.Booking(s.Staff).CreateCounterAsync(slot, new(other.Id), CounterContact with { Notes = "khác" },
            key, Guid.NewGuid(), default);
        Assert.Equal("BKG_FORBIDDEN", denied.Error?.Code);
        Assert.Null(denied.Data);
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task LostCommitAcknowledgementRecoversReceiptAndRetriesOnlyRead() => WithScenarioAsync(async s =>
    {
        var fault = new AcknowledgementFault(afterCommit: true, recoveryFailures: 1);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var created = Ok(await IndependentBooking(s, s.Staff, null, fault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, "lostack", Guid.NewGuid(), default));
        Assert.True(created.IsReplay);
        Assert.Equal(1, fault.CommitCalls);
        Assert.Equal(3, fault.Contexts.Distinct().Count());
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.Created"));
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task UnresolvedCommitReturnsControlledErrorAndSameKeyCanBeRetried() => WithScenarioAsync(async s =>
    {
        var fault = new AcknowledgementFault(afterCommit: false);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        const string key = "unresolved";
        var unknown = await IndependentBooking(s, s.Staff, null, fault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default);
        Assert.Equal("BKG_COMMIT_UNKNOWN", unknown.Error?.Code);
        Assert.Equal(1, fault.CommitCalls);
        Assert.Equal(2, fault.Contexts.Distinct().Count());
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Action == "Booking.Created"));
        var retried = Ok(await s.Booking(s.Staff).CreateCounterAsync(slot, new(s.Customer.Id), CounterContact,
            key, Guid.NewGuid(), default));
        Assert.False(retried.IsReplay);
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task RecoveryTimeoutPreservesCommittedBookingWithoutFailureAudit() => WithScenarioAsync(async s =>
    {
        const string key = "recoveryexhausted";
        var fault = new AcknowledgementFault(afterCommit: true, recoveryFailures: 3);
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var unknown = await IndependentBooking(s, s.Staff, null, fault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default);
        Assert.Equal("BKG_COMMIT_UNKNOWN", unknown.Error?.Code);
        Assert.Equal(1, fault.CommitCalls);
        Assert.Equal(4, fault.Contexts.Distinct().Count());
        var replay = Ok(await IndependentBooking(s, s.Staff).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default));
        Assert.True(replay.IsReplay);
        Assert.Equal("BK20261209-001", replay.Code);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.Created"));
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task CancellationAfterSqlCommitKeepsDurableSameKeyReplay() => WithScenarioAsync(async s =>
    {
        const string key = "cancelaftercommit";
        using var canceled = new CancellationTokenSource();
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var fault = new CancelAfterCommit(canceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IndependentBooking(s, s.Staff, null, fault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), canceled.Token));
        var replay = Ok(await IndependentBooking(s, s.Staff).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default));
        Assert.True(replay.IsReplay);
        Assert.Equal("BK20261209-001", replay.Code);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.Created"));
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task ReceiptIndexCollisionRollsBackThenReplaysWithFreshContext() => WithScenarioAsync(async s =>
    {
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var service = s.Booking(s.Staff);
        var original = Ok(await service.CreateCounterAsync(slot, new(s.Customer.Id), CounterContact,
            "original", Guid.NewGuid(), default));
        var stored = await s.Db.Bookings.SingleAsync(x => x.Id == original.Id);
        stored.Status = BookingStatus.Cancelled;
        stored.CancelledAt = s.Clock.Now.DateTime;
        stored.CancelReason = "Fixture dùng để kiểm tra receipt";
        await s.Db.SaveChangesAsync();

        const string key = "collision";
        var insert = new InsertCompetingReceipt(async ct =>
        {
            // A writer outside the applock protocol reaches the existing filtered index first.
            // The fixture references a real committed booking and its immutable price blocks.
            var audit = new AuditLog
            {
                UserId = s.Staff.Id, Username = s.Staff.Username, ActorRole = s.Staff.Role.ToString(),
                ActorBranchId = s.Staff.BranchId, Action = "Booking.Created", EntityType = "Booking",
                EntityId = original.Id.ToString(CultureInfo.InvariantCulture), Outcome = AuditOutcome.Succeeded,
                CorrelationId = Guid.NewGuid().ToString("N"), CreatedAt = s.Clock.Now.DateTime
            };
            var contact = new BookingContact(CounterContact.Name!.Trim(), null, CounterContact.Notes!.Trim());
            BookingReceipts.ReceiptScope.Create(s.Staff.Id, key,
                BookingRequest.Hash(slot, s.Customer.Id, BookingChannel.Counter, contact)).Attach(audit, original.Id);
            s.Db.AuditLogs.Add(audit);
            await s.Db.SaveChangesAsync(ct);
        });
        var transactions = new TransactionCounter();
        var replay = Ok(await IndependentBooking(s, s.Staff, null, insert, transactions).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default));
        Assert.True(replay.IsReplay);
        Assert.Equal(original.Id, replay.Id);
        Assert.Equal(original.Code, replay.Code);
        Assert.Equal(2, transactions.Started);
        Assert.Equal(BookingStatus.Cancelled, replay.Status);
        Assert.Single(await s.Db.Bookings.ToArrayAsync());
        Assert.Equal(2, await s.Db.BookingPriceDetails.CountAsync());
        Assert.Equal(1, (await s.Db.BookingCodeSequences.AsNoTracking().SingleAsync()).LastSequence);
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.Created" && x.Outcome == AuditOutcome.Succeeded));
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.RequestKey == key));
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Action == "Booking.Created" && x.Outcome != AuditOutcome.Succeeded));
        await AssertNoLedgerAsync(s.Db);
    });

    [Fact]
    public Task TransientRollbackRetriesFreshContextAndExhaustionAuditsOnce() => WithScenarioAsync(async s =>
    {
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var fault = new TransientSaveFault(4);
        const string key = "rollbackretry";
        var exhausted = await IndependentBooking(s, s.Staff, null, fault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default);
        Assert.Equal("BKG_CONCURRENCY", exhausted.Error?.Code);
        Assert.Equal(4, fault.Contexts.Distinct().Count());
        var audit = await s.Db.AuditLogs.SingleAsync(x => x.Action == "Booking.Created");
        Assert.Equal(AuditOutcome.Failed, audit.Outcome);
        Assert.Null(audit.RequestKey);
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());

        var oneFault = new TransientSaveFault(1);
        var created = Ok(await IndependentBooking(s, s.Staff, null, oneFault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, key, Guid.NewGuid(), default));
        Assert.Equal("BK20261209-001", created.Code);
        Assert.Equal(2, oneFault.Contexts.Distinct().Count());
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(x => x.Action == "Booking.Created"));
        await AssertSingleCreationAsync(s, slot);
    });

    [Fact]
    public Task RetryRevalidatesTimeAndCancellationLeavesNoCommittedWrites() => WithScenarioAsync(async s =>
    {
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        using var canceled = new CancellationTokenSource();
        var cancelFault = new TransientSaveFault(1, () => canceled.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IndependentBooking(s, s.Staff, null, cancelFault).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, "cancelretry", Guid.NewGuid(), canceled.Token));
        Assert.Single(cancelFault.Contexts);
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.Action == "Booking.Created"));

        var moveTime = new TransientSaveFault(1, () => s.Clock.Now = new(Wednesday.AddHours(10), TimeSpan.FromHours(7)));
        var late = await IndependentBooking(s, s.Staff, null, moveTime).CreateCounterAsync(
            slot, new(s.Customer.Id), CounterContact, "freshtime", Guid.NewGuid(), default);
        Assert.Equal("BKG_PAST", late.Error?.Code);
        Assert.Single(moveTime.Contexts);
        Assert.Empty(await s.Db.Bookings.ToArrayAsync());
        Assert.Empty(await s.Db.BookingPriceDetails.ToArrayAsync());
        Assert.Empty(await s.Db.BookingCodeSequences.ToArrayAsync());
        Assert.False(await s.Db.AuditLogs.AnyAsync(x => x.RequestKey != null));
        await AssertNoLedgerAsync(s.Db);
    });

    private sealed class TransientSaveFault(int failures, Action? onFault = null) : SaveChangesInterceptor
    {
        internal List<Guid> Contexts { get; } = [];

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is { } context && context.Database.CurrentTransaction is not null &&
                !Contexts.Contains(context.ContextId.InstanceId))
            {
                Contexts.Add(context.ContextId.InstanceId);
                if (Contexts.Count <= failures)
                {
                    onFault?.Invoke();
                    cancellationToken.ThrowIfCancellationRequested();
                    await context.Database.ExecuteSqlRawAsync("THROW 51020, 'Test transient booking fault.', 1;", cancellationToken);
                }
            }
            return result;
        }
    }

    private sealed class InsertCompetingReceipt(Func<CancellationToken, Task> insert) : SaveChangesInterceptor
    {
        private bool inserted;

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (!inserted && eventData.Context?.Database.CurrentTransaction is not null)
            {
                inserted = true;
                await insert(cancellationToken);
            }
            return result;
        }
    }

    private sealed class AcknowledgementFault(bool afterCommit, int recoveryFailures = 0) : DbTransactionInterceptor
    {
        internal int CommitCalls { get; private set; }
        internal List<Guid> Contexts { get; } = [];
        internal List<DbContextId> Leases { get; } = [];

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        {
            Contexts.Add(eventData.Context!.ContextId.InstanceId);
            Leases.Add(eventData.Context.ContextId);
            if (CommitCalls != 0 && recoveryFailures-- > 0)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "THROW 51020, 'Test transient receipt read fault.', 1;";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            CommitCalls++;
            return afterCommit ? ValueTask.FromResult(result) : throw new IOException("Test missing commit acknowledgement.");
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) => throw new IOException("Test lost acknowledgement after SQL committed.");
    }

    private sealed class CancelAfterCommit(CancellationTokenSource cancellation) : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            return Task.FromCanceled(cancellationToken);
        }
    }
}
