using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed partial class BookingSqlTests
{
    [Fact]
    public Task FiftyIndependentSameSlotRequestsCommitOnlyOneBooking() => ExerciseSameSlotAsync(50);

    [Fact]
    public Task ThousandIndependentSameSlotRequestsCommitOnlyOneBooking() => ExerciseSameSlotAsync(1000);

    private Task ExerciseSameSlotAsync(int requested) => WithScenarioAsync(async s =>
    {
        const int poolLimit = 16;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct = timeout.Token;
        var connection = new SqlConnectionStringBuilder(s.Runtime)
        {
            Pooling = true, MaxPoolSize = poolLimit, MinPoolSize = 0, ConnectTimeout = 120,
            ApplicationName = $"AeroZone.SameSlot.{requested}"
        };
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new ServiceEntry(requested);
        var inService = new PeakCounter();
        var activeSql = new PeakCounter();
        var slot = new BookingSlot(s.Court.Id, At(540, 600));
        var secondStaff = await s.Db.Users.SingleAsync(x => x.Username == "staff1_2", ct);
        var secondCustomer = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002", ct);
        var thirdCustomer = await s.Db.Customers.SingleAsync(x => x.PhoneNumber == "0900000003", ct);
        secondCustomer.OriginBranchId = s.Branch.Id;
        thirdCustomer.OriginBranchId = s.Branch.Id;
        await s.Db.SaveChangesAsync(ct);
        var candidates = new[] { (s.Staff, s.Customer.Id), (secondStaff, secondCustomer.Id), (s.Admin, thirdCustomer.Id) };
        var launched = 0;
        var attempts = Enumerable.Range(1, requested).Select(RaceAsync).ToArray();
        Assert.Equal(requested, Volatile.Read(ref launched));
        var elapsed = Stopwatch.StartNew();
        barrier.SetResult();
        var results = await Task.WhenAll(attempts).WaitAsync(ct);
        elapsed.Stop();
        using (var pool = new SqlConnection(connection.ConnectionString))
            SqlConnection.ClearPool(pool);

        Assert.Equal(requested, entry.Count);
        Assert.Equal(requested, inService.Maximum);
        Assert.InRange(activeSql.Maximum, 2, poolLimit);
        Assert.Equal(0, activeSql.Current);
        var winner = Assert.Single(results, x => x.Result.IsSuccess);
        Assert.False(Ok(winner.Result).IsReplay);
        var losers = results.Where(x => !x.Result.IsSuccess).ToArray();
        Assert.Equal(requested - 1, losers.Length);
        Assert.All(losers, x => Assert.Contains(x.Result.Error?.Code, new[] { "BKG_OVERLAP", "BKG_CONCURRENCY" }));
        Assert.All(results, x => Assert.InRange(x.Transactions, 1, 4));
        await AssertSingleCreationAsync(s, slot);
        await using var sql = new SqlConnection(s.Runtime);
        await sql.OpenAsync(ct);
        await using var command = sql.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM dbo.Bookings a JOIN dbo.Bookings b
                ON a.Id < b.Id AND a.CourtId = b.CourtId
                AND a.StartTime < b.EndTime AND b.StartTime < a.EndTime
            WHERE a.Status <> 'Cancelled' AND b.Status <> 'Cancelled';
            """;
        Assert.Equal(0, await command.ExecuteScalarAsync(ct));
        var outcomeHistogram = string.Join(", ", results.GroupBy(r => r.Result.Error?.Code ?? "Created")
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Count()}"));
        var retryHistogram = string.Join(", ", results.GroupBy(r => r.Transactions - 1).OrderBy(g => g.Key)
            .Select(g => $"{g.Key}={g.Count()}"));
        output.WriteLine($"database={connection.InitialCatalog}; requested={requested}; launched={launched}; entered={entry.Count}; " +
            $"actorCustomerPairs={candidates.Length}; peakInService={inService.Maximum}; peakActiveSql={activeSql.Maximum}; " +
            $"poolMax={poolLimit}; admission=SqlClient OpenAsync; elapsedMs={elapsed.ElapsedMilliseconds}; " +
            $"outcomes=[{outcomeHistogram}]; retries=[{retryHistogram}]; " +
            "overlappingPairs=0; bookings=1; priceBlocks=2; receipts=1; sequence=1; ledgerUnchanged=true");

        async Task<(Result<CreatedBooking> Result, int Transactions)> RaceAsync(int number)
        {
            Interlocked.Increment(ref launched);
            await barrier.Task.WaitAsync(ct);
            inService.Enter();
            try
            {
                var (actor, customerId) = candidates[number % candidates.Length];
                var current = Identity(actor);
                var observer = new TransactionCounter(activeSql);
                var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection.ConnectionString)
                    .AddInterceptors(observer, new TransactionConnectionCounter(observer)).Options;
                var booking = new SqlBookingService(new ManagementStore(new IndependentFactory(options, entry), current, s.Clock),
                    current, s.Clock, s.Proofs);
                var result = await booking.CreateCounterAsync(
                    slot, new(customerId), CounterContact, number.ToString(CultureInfo.InvariantCulture), Guid.NewGuid(), ct);
                return (result, observer.Started);
            }
            finally
            {
                inService.Exit();
            }
        }
    });

    private static async Task AssertSingleCreationAsync(Scenario s, BookingSlot slot)
    {
        var booking = Assert.Single(await s.Db.Bookings.AsNoTracking().ToArrayAsync());
        Assert.Equal((slot.CourtId, slot.Times.Start, slot.Times.End), (booking.CourtId, booking.StartTime, booking.EndTime));
        Assert.Equal(1, (await s.Db.BookingCodeSequences.AsNoTracking().SingleAsync()).LastSequence);
        var blocks = await s.Db.BookingPriceDetails.AsNoTracking().OrderBy(x => x.StartTime).ToArrayAsync();
        Assert.Equal(2, blocks.Length);
        Assert.All(blocks, x => Assert.Equal(booking.Id, x.BookingId));
        Assert.Equal((booking.StartTime, booking.StartTime.AddMinutes(30), booking.EndTime),
            (blocks[0].StartTime, blocks[0].EndTime, blocks[1].EndTime));
        Assert.Equal(blocks[0].EndTime, blocks[1].StartTime);
        var receipt = await s.Db.AuditLogs.AsNoTracking().SingleAsync(x => x.RequestKey != null);
        Assert.Equal(AuditOutcome.Succeeded, receipt.Outcome);
        Assert.Equal(booking.Id.ToString(CultureInfo.InvariantCulture), receipt.EntityId);
        await AssertNoLedgerAsync(s.Db);
    }

    private static SqlBookingService IndependentBooking(Scenario s, AeroZone.Domain.Entities.User actor,
        string? connection = null, params IInterceptor[] interceptors)
    {
        var current = Identity(actor);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection ?? s.Runtime)
            .AddInterceptors(interceptors).Options;
        return new(new ManagementStore(new IndependentFactory(options), current, s.Clock), current, s.Clock, s.Proofs);
    }

    private sealed class IndependentFactory(DbContextOptions<AppDbContext> options, ServiceEntry? entry = null)
        : IDbContextFactory<AppDbContext>
    {
        private bool first = true;

        public AppDbContext CreateDbContext() => new(options);

        public async Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            // Synchronize once inside each service's first context acquisition. After all requests
            // arrive, only SqlClient's connection pool limits SQL admission.
            if (first && entry is not null)
            {
                first = false;
                await entry.ArriveAsync(cancellationToken);
            }
            return CreateDbContext();
        }
    }

    private sealed class ServiceEntry(int expected)
    {
        private readonly TaskCompletionSource allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int count;
        internal int Count => Volatile.Read(ref count);

        internal Task ArriveAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref count) == expected)
                allEntered.SetResult();
            return allEntered.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class TransactionCounter(PeakCounter? activeSql = null) : DbTransactionInterceptor
    {
        private bool active;
        internal int Started { get; private set; }

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection,
            TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            Started++;
            active = true;
            activeSql?.Enter();
            return ValueTask.FromResult(result);
        }

        internal void End()
        {
            if (!active)
                return;
            active = false;
            activeSql?.Exit();
        }
    }

    private sealed class TransactionConnectionCounter(TransactionCounter transaction) : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionClosingAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result)
        {
            transaction.End();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class PeakCounter
    {
        private int current;
        private int maximum;
        internal int Current => Volatile.Read(ref current);
        internal int Maximum => Volatile.Read(ref maximum);

        internal void Enter()
        {
            var observed = Interlocked.Increment(ref current);
            for (var prior = Maximum; observed > prior; prior = Maximum)
                if (Interlocked.CompareExchange(ref maximum, observed, prior) == prior)
                    break;
        }

        internal void Exit() => Interlocked.Decrement(ref current);
    }
}
