using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task ConcurrentScheduleReadersReleaseLocksForRealBookingCreate() =>
        WithScheduleAsync(async (db, host, seed, probe) =>
        {
            using var client = NewClient(host);
            await SignInAsync(client, "admin");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var canceledRead = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            var ct = timeout.Token;
            var url = Url(seed.BranchId);
            var actor = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "admin", ct);
            var current = new WriterIdentity(new(actor.Id, actor.Username, actor.Role, actor.BranchId, null), actor.SecurityStamp);
            var runtime = host.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default")!;
            var inserting = new BookingInsertProbe();
            var contexts = new WriterContextFactory(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(runtime).AddInterceptors(inserting).Options);
            var clock = host.Services.GetRequiredService<IClock>();
            var writer = new SqlBookingService(new ManagementStore(contexts, current, clock), current, clock,
                host.Services.GetRequiredService<ExactPhoneSelectionProofs>());

            var readers = probe.ReadGate.Arm();
            var first = client.GetAsync(url, canceledRead.Token);
            var second = client.GetAsync(url, ct);
            try
            {
                var readerSessions = await readers.WaitAsync(ct);
                var create = writer.CreateCounterAsync(new(seed.Closing.CourtId, new(Day.AddHours(18), Day.AddHours(19))),
                    new CounterCustomerSelection(seed.Closing.CustomerId), new BookingContact("Fixture đọc ghi", null, null),
                    "scheduleconcurrency", Guid.NewGuid(), ct);
                var writerSession = await inserting.Session.Task.WaitAsync(ct);
                await using var maintenance = new SqlConnection(db.Database.GetConnectionString());
                await maintenance.OpenAsync(ct);
                await using var sql = maintenance.CreateCommand();
                sql.CommandText = "SELECT blocking_session_id FROM sys.dm_exec_requests WHERE session_id = @writer AND wait_type LIKE 'LCK%'";
                sql.Parameters.AddWithValue("@writer", writerSession);
                short blocker;
                do
                {
                    blocker = Convert.ToInt16(await sql.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                    if (blocker == 0) await Task.Delay(20, ct);
                } while (blocker == 0);
                Assert.Contains((int)blocker, readerSessions);
                Assert.False(create.IsCompleted);

                await canceledRead.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { using var ignored = await first; });
                probe.ReadGate.Release();
                using var before = await second;
                before.EnsureSuccessStatusCode();
                using var previous = await JsonAsync(before);
                Assert.Equal(7, previous.RootElement.GetProperty("bookings").GetArrayLength());
                var result = await create;
                Assert.True(result.IsSuccess, result.Error?.Code);
                Assert.False(result.Data!.IsReplay);
                using var after = await client.GetAsync(url, ct);
                after.EnsureSuccessStatusCode();
                using var next = await JsonAsync(after);
                var rows = next.RootElement.GetProperty("bookings");
                Assert.Equal(8, rows.GetArrayLength());
                Assert.Contains(rows.EnumerateArray(), item => Int(item, "id") == result.Data.Id);
                sql.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND request_session_id IN (@first, @second, @writer)";
                sql.Parameters.AddWithValue("@first", readerSessions[0]);
                sql.Parameters.AddWithValue("@second", readerSessions[1]);
                Assert.Equal(0, Convert.ToInt32(await sql.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture));
                output.WriteLine("Two schedule readers reached Serializable commit concurrently. The real booking insert waited for a reader, one request canceled, and no reader/writer locks remained after completion.");
            }
            finally
            {
                probe.ReadGate.Release();
            }
        });

    private sealed record WriterIdentity(CurrentUserIdentity Identity, string SecurityStamp) : ICurrentUser;

    private sealed class WriterContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    private sealed class ReaderCommitGate : DbTransactionInterceptor
    {
        private readonly ConcurrentQueue<int> sessions = new();
        private readonly TaskCompletionSource<int[]> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int remaining;

        internal Task<int[]> Arm()
        {
            Volatile.Write(ref remaining, 2);
            return ready.Task;
        }

        internal void Release() => release.TrySetResult();

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref remaining) > 0 && transaction.Connection is SqlConnection connection)
            {
                sessions.Enqueue(connection.ServerProcessId);
                if (Interlocked.Decrement(ref remaining) == 0)
                    ready.TrySetResult(sessions.ToArray());
                await release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class BookingInsertProbe : DbCommandInterceptor
    {
        internal TaskCompletionSource<int> Session { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.Connection is SqlConnection sql && command.CommandText.Contains("INSERT INTO [Bookings]", StringComparison.Ordinal))
                Session.TrySetResult(sql.ServerProcessId);
            return ValueTask.FromResult(result);
        }
    }
}
