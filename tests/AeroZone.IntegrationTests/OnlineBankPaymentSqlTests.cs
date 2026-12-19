using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using AeroZone.Infrastructure.Management;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private const string DemoAccount = "000000012345";
    private const string DemoAccountHolder = "AeroZone Fixture";

    [Fact]
    public async Task OnlineBankResultReadsLedgerAndEnforcesOwnershipAndDeadlines()
    {
        var clock = new ScheduleClock();
        var branchId = 0;
        await WithScheduleAsync(async (db, host, seed, probe) =>
        {
            branchId = seed.BranchId;
            var deadlineSetting = await db.SystemSettings.SingleAsync(x => x.Key == "DepositDeadlineHours");
            deadlineSetting.Value = "1";
            await ConfigureReceivingAccount(db, branchId);
            using var customer = NewClient(host);
            using var other = NewClient(host);
            using var staff = NewClient(host);
            await SignInAsync(customer, "customer1");
            await SignInAsync(other, "customer2");
            await SignInAsync(staff, "staff1_1");
            var draft = await OpenOnlineDraft(customer, seed, "2026-12-09");
            var fields = BankFields(draft);
            using var confirmation = await PostAsync(customer, OnlineConfirmPath, draft.Token, fields);
            var receipt = RedirectPath(confirmation);
            var created = await BankBooking(db, 9);
            Assert.Matches("^AZ[0123456789ABCDEFGHJKMNPQRSTVWXYZ]{8}$", created.PayRef!);
            Assert.Equal(("000000", DemoAccount, DemoAccountHolder, "Mock bank"),
                (created.BankBinSnapshot, created.BankAccountNumberSnapshot, created.BankAccountNameSnapshot, created.BankNameSnapshot));
            Assert.Equal(created.CreatedAt.AddHours(created.DepositDeadlineHoursSnapshot), created.DepositDeadlineAt);
            Assert.Equal(created.DepositDeadlineAt!.Value.AddMinutes(created.BankTransferGraceMinutesSnapshot), created.HoldExpiresAt);
            Assert.Equal(0m, created.PaidAmount);
            Assert.False(await db.Payments.AnyAsync(x => x.BookingId == created.Id));
            Assert.Empty(await db.BankTransactions.ToArrayAsync());

            using var replay = await PostAsync(customer, OnlineConfirmPath, draft.Token, fields);
            Assert.Equal(receipt, RedirectPath(replay));
            using var changedMethod = await PostAsync(customer, OnlineConfirmPath, draft.Token,
                OnlineFields(draft, "0900000001", false));
            Assert.Equal(HttpStatusCode.Conflict, changedMethod.StatusCode);

            var resultPath = $"/portal/bookings/{created.Id}";
            var qrPath = resultPath + "/qr.png";
            foreach (var path in new[] { resultPath, qrPath, receipt })
            {
                using var privateResponse = await other.GetAsync(path);
                Assert.Equal(HttpStatusCode.NotFound, privateResponse.StatusCode);
                Assert.True(privateResponse.Headers.CacheControl?.NoStore);
                Assert.DoesNotContain(DemoAccount, await privateResponse.Content.ReadAsStringAsync());
            }

            using (var page = await customer.GetAsync(receipt))
            {
                Assert.True(page.Headers.CacheControl?.NoStore);
                Assert.Contains(created.BookingCode, await page.Content.ReadAsStringAsync());
            }
            await AssertQr(created.DepositAmount);
            var paid = created.DepositAmount / 2;
            var staffToken = await TokenAsync(staff, "/ops/schedule");
            await Deposit(created, paid);
            await AssertQr(created.DepositAmount - paid);
            var partial = await BankBooking(db, 9);
            Assert.Equal((BookingStatus.Pending, paid), (partial.Status, partial.PaidAmount));
            Assert.Equal(paid, await db.Payments.Where(x => x.BookingId == created.Id).SumAsync(x => x.Amount));

            foreach (var path in new[] { resultPath, qrPath })
            {
                using var warmup = await customer.GetAsync(path);
                warmup.EnsureSuccessStatusCode();
                var times = new double[20];
                var bytes = 0;
                probe.Reset();
                for (var i = 0; i < times.Length; i++)
                {
                    var elapsed = Stopwatch.StartNew();
                    using var response = await customer.GetAsync(path);
                    response.EnsureSuccessStatusCode();
                    bytes = (await response.Content.ReadAsByteArrayAsync()).Length;
                    times[i] = elapsed.Elapsed.TotalMilliseconds;
                }
                Array.Sort(times);
                output.WriteLine(FormattableString.Invariant(
                    $"AZ-023 {(path == qrPath ? "QR" : "result")} requests={times.Length}; p50Ms={times[9]:F2}; p95Ms={times[18]:F2}; maxMs={times[19]:F2}; sqlCommands={probe.Commands}; bytes={bytes}"));
            }

            var deadline = created.DepositDeadlineAt.Value;
            clock.Advance(deadline - clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
            await AssertQr(created.DepositAmount - paid);
            clock.Advance(TimeSpan.FromSeconds(1));
            using (var noInvite = await customer.GetAsync(qrPath)) Assert.Equal(HttpStatusCode.NotFound, noInvite.StatusCode);
            Assert.Contains("chờ đối soát", WebUtility.HtmlDecode(await customer.GetStringAsync(resultPath)));
            clock.Advance(created.HoldExpiresAt!.Value - deadline - TimeSpan.FromSeconds(1));
            using (var expired = await customer.GetAsync(qrPath)) Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
            Assert.Contains("Đã hết hạn giữ sân", WebUtility.HtmlDecode(await customer.GetStringAsync(resultPath)));
            Assert.Equal(BookingStatus.Pending, (await BankBooking(db, 9)).Status);
            using (var scope = host.Services.CreateScope())
            {
                var worker = scope.ServiceProvider.GetRequiredService<IBookingMaintenance>();
                Assert.Contains(created.Id, await worker.FindDueAsync(0, 128, default));
                Assert.True((await worker.ProcessAsync(created.Id, default)).Data);
            }
            Assert.Equal(BookingStatus.Cancelled, (await BankBooking(db, 9)).Status);
            Assert.Equal(paid, await db.RefundRequests.Where(x => x.BookingId == created.Id).SumAsync(x => x.Amount));

            // Still inside the second booking's deadline.
            var second = await OpenOnlineDraft(customer, seed, "2026-12-10");
            using var secondConfirmation = await PostAsync(customer, OnlineConfirmPath, second.Token, BankFields(second));
            Assert.Equal(HttpStatusCode.Redirect, secondConfirmation.StatusCode);
            var full = await BankBooking(db, 10);
            await Deposit(full, full.DepositAmount);
            Assert.Equal(BookingStatus.Confirmed, (await BankBooking(db, 10)).Status);
            using var settledQr = await customer.GetAsync($"/portal/bookings/{full.Id}/qr.png");
            Assert.Equal(HttpStatusCode.NotFound, settledQr.StatusCode);
            Assert.Empty(await db.BankTransactions.ToArrayAsync());
            await VerifyBankQrInDockerAsync(db, host, seed);

            async Task AssertQr(decimal expected)
            {
                using var response = await customer.GetAsync(qrPath);
                response.EnsureSuccessStatusCode();
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
                var decoded = VietQrTests.DecodePng(await response.Content.ReadAsByteArrayAsync());
                VietQrTests.AssertPayload(decoded, "000000", DemoAccount, expected, created.PayRef!);
            }

            async Task Deposit(AeroZone.Domain.Entities.Booking target, decimal amount)
            {
                using var response = await PostAsync(staff, $"/ops/bookings/{target.Id}/payments", staffToken,
                    [new("rowVersion", Convert.ToBase64String(target.RowVersion)),
                     new("idempotencyKey", Guid.NewGuid().ToString("N")),
                     new("paymentMethod", "Cash"), new("amount", amount.ToString("0", CultureInfo.InvariantCulture))]);
                Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            }
        }, clock, builder => ConfigureFakeBank(builder, () => branchId));
    }

    [Fact]
    public async Task OnlineBankSelectionRechecksConfigurationAndRecoversCollisionsAndLostCommit()
    {
        var branchId = 0;
        var references = new ConcurrentQueue<string>(["AZ11111111", "AZ11111111", "AZ22222222"]);
        var fault = new ConfirmationSqlFault();
        var notifications = new BookingConfirmationNotifier();
        await WithScheduleAsync(async (db, host, seed, probe) =>
        {
            branchId = seed.BranchId;
            using var customer = NewClient(host);
            await SignInAsync(customer, "customer1");
            var missing = await OpenOnlineDraft(customer, seed, "2026-12-09");
            Assert.DoesNotContain("value=\"BankTransfer\"", missing.Html);
            using var forged = await PostAsync(customer, OnlineConfirmPath, missing.Token,
                [.. OnlineFields(missing, "0900000001", false), new("paymentMethod", "BankTransfer"), new("bankTerms", missing.Terms)]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, forged.StatusCode);
            Assert.Equal(3, references.Count);

            await ConfigureReceivingAccount(db, branchId);
            var first = await ReadOnlineDraft(customer, missing.Url);
            var foreign = await db.Branches.SingleAsync(x => x.Id == seed.ForeignBranchId);
            var ineligible = await db.Bookings.FindAsync(seed.ForeignBooking.Id);
            Assert.NotNull(ineligible);
            ineligible.Channel = BookingChannel.Online;
            ineligible.ContactPhone = "0900000002";
            ineligible.DepositDeadlineAt = ineligible.HoldExpiresAt = ineligible.StartTime;
            ineligible.PayRef = "AZZZZZZZZZ";
            ineligible.BankBinSnapshot = "000000";
            ineligible.BankAccountNumberSnapshot = DemoAccount;
            ineligible.BankNameSnapshot = "Mock bank";
            ineligible.BankAccountNameSnapshot = foreign.Name;
            await db.SaveChangesAsync();
            Assert.DoesNotContain("value=\"BankTransfer\"", (await ReadOnlineDraft(customer, missing.Url)).Html);
            using var ambiguous = await PostAsync(customer, OnlineConfirmPath, first.Token, BankFields(first));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, ambiguous.StatusCode);
            Assert.Equal(3, references.Count);
            ineligible.PayRef = ineligible.BankBinSnapshot = ineligible.BankAccountNumberSnapshot =
                ineligible.BankNameSnapshot = ineligible.BankAccountNameSnapshot = null;
            ineligible.Status = BookingStatus.Confirmed;
            await db.SaveChangesAsync();

            var branch = await db.Branches.SingleAsync(x => x.Id == branchId);
            await using var configTransaction = await db.Database.BeginTransactionAsync();
            await LockAsync(db, [BranchManagement.ReceivingAccounts], default);
            await LockAsync(db, [ManagementStore.Resource("Branch", branchId)], default);
            var observed = probe.ObserveReceivingAccountLock();
            var attempted = PostAsync(customer, OnlineConfirmPath, first.Token, BankFields(first));
            var session = await observed.WaitAsync(TimeSpan.FromSeconds(2));
            await using (var check = (SqlCommand)db.Database.GetDbConnection().CreateCommand())
            {
                check.Transaction = (SqlTransaction)Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions
                    .GetDbTransaction(configTransaction);
                check.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @session AND blocking_session_id = @@SPID AND wait_type LIKE 'LCK%'";
                check.Parameters.AddWithValue("@session", session);
                var deadline = Stopwatch.StartNew();
                while ((int)(await check.ExecuteScalarAsync())! != 1 && deadline.Elapsed < TimeSpan.FromSeconds(1))
                    await Task.Delay(30);
                Assert.Equal(1, (int)(await check.ExecuteScalarAsync())!);
            }
            branch.BankAccountName = "Replacement fixture";
            await db.SaveChangesAsync();
            await configTransaction.CommitAsync();
            using var stale = await attempted;
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(3, references.Count);
            first = await ReadOnlineDraft(customer, first.Url);
            using var created = await PostAsync(customer, OnlineConfirmPath, first.Token, BankFields(first));
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

            var second = await OpenOnlineDraft(customer, seed, "2026-12-10");
            fault.LoseAcknowledgement = true;
            using var collided = await PostAsync(customer, OnlineConfirmPath, second.Token, BankFields(second));
            var recovered = RedirectPath(collided);
            using var result = await customer.GetAsync(recovered);
            result.EnsureSuccessStatusCode();
            Assert.Equal(1, fault.LostAcknowledgements);
            Assert.Empty(references);
            var bankOne = await BankBooking(db, 9);
            var bankTwo = await BankBooking(db, 10);
            Assert.Equal(("AZ11111111", "AZ22222222"), (bankOne.PayRef, bankTwo.PayRef));
            Assert.Equal("Replacement fixture", bankTwo.BankAccountNameSnapshot);
            Assert.Equal(2, notifications.Count);
            Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Operation == "ConfirmOnlineBooking"));
            Assert.Equal(2, await db.BookingCodeSequences.CountAsync());
            Assert.Equal(1, await db.BookingCodeSequences.CountAsync(x => x.LastSequence == 1 &&
                x.BookingDate == new DateOnly(2026, 12, 10)));
            Assert.False(await db.Payments.AnyAsync(x => x.BookingId == bankOne.Id || x.BookingId == bankTwo.Id));
            Assert.Empty(await db.BankTransactions.ToArrayAsync());
        }, configure: builder =>
        {
            ConfigureFakeBank(builder, () => branchId);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<Func<string>>(() => references.TryDequeue(out var reference)
                    ? reference : throw new InvalidOperationException("Unexpected PayRef retry"));
                services.AddSingleton<IBookingNotifier>(notifications);
            });
        }, interceptors: [fault]);
    }

    [Fact]
    public async Task OnlineBankPhoneProofRollsBackAndRecoversWithFreshSession()
    {
        var inbox = new BookingSmsInbox();
        var fault = new ConfirmationSqlFault();
        var branchId = 0;
        await WithScheduleAsync(async (db, host, seed, _) =>
        {
            branchId = seed.BranchId;
            (await db.Customers.SingleAsync(x => x.Id == seed.Opening.CustomerId)).CreatedAt = Day.AddDays(-1);
            await ConfigureReceivingAccount(db, branchId);
            using var customer = NewClient(host);
            using var oldSession = NewClient(host);
            await SignInAsync(customer, "customer1");
            await SignInAsync(oldSession, "customer1");
            var original = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "customer1");
            var draft = await OpenOnlineDraft(customer, seed, "2026-12-09");
            var fields = BankFields(draft, "0987654987", update: true);
            using var send = await PostAsync(customer, OnlineSendPath, draft.Token, [.. fields, new("password", FixturePassword)]);
            send.EnsureSuccessStatusCode();
            var confirmedFields = fields.Append(new("code", Assert.IsType<string>(inbox.Code))).ToArray();
            var oldPaymentCount = await db.Payments.CountAsync();
            for (var boundary = 1; boundary <= 4; boundary++)
            {
                fault.FailAfter = boundary;
                using var failure = await PostAsync(customer, OnlineConfirmPath, draft.Token, confirmedFields);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, failure.StatusCode);
                Assert.False(await db.Bookings.AnyAsync(x => x.PayRef != null));
                Assert.False(await db.AuditLogs.AnyAsync(x => x.Operation == "ConfirmOnlineBooking"));
                Assert.Empty(await db.BookingCodeSequences.ToArrayAsync());
                Assert.Empty(await db.BookingPriceDetails.ToArrayAsync());
                Assert.Null((await db.VerificationChallenges.AsNoTracking().SingleAsync()).ConsumedAt);
                Assert.Equal(original.SecurityStamp, await db.Users.Where(x => x.Id == original.Id)
                    .Select(x => x.SecurityStamp).SingleAsync());
            }
            fault.LoseAcknowledgement = true;
            using var success = await PostAsync(customer, OnlineConfirmPath, draft.Token, confirmedFields);
            var receipt = RedirectPath(success);
            var committed = await BankBooking(db, 9);
            var qrPath = $"/portal/bookings/{committed.Id}/qr.png";
            using (var stale = await oldSession.GetAsync(qrPath))
                Assert.StartsWith("/account/login", RedirectPath(stale));
            await SignInAsync(customer, "customer1");
            using var recovered = await customer.GetAsync(receipt);
            recovered.EnsureSuccessStatusCode();
            using var qr = await customer.GetAsync(qrPath);
            qr.EnsureSuccessStatusCode();
            Assert.Equal(1, fault.LostAcknowledgements);
            Assert.NotNull((await db.VerificationChallenges.AsNoTracking().SingleAsync()).ConsumedAt);
            Assert.Equal("0987654987", await db.Customers.Where(x => x.Id == seed.Opening.CustomerId)
                .Select(x => x.PhoneNumber).SingleAsync());
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Operation == "ConfirmOnlineBooking"));
            Assert.Equal(oldPaymentCount, await db.Payments.CountAsync());
            Assert.Empty(await db.BankTransactions.ToArrayAsync());
        }, configure: builder =>
        {
            ConfigureFakeBank(builder, () => branchId);
            ConfigureBookingOtp(builder, inbox);
        }, interceptors: [fault.Save, fault]);
    }

    [Fact]
    public async Task OnlineBankCapsHoldAtStartAndZeroDepositRequiresNoTransfer()
    {
        var branchId = 0;
        var clock = new ScheduleClock();
        var nearStart = new DateTimeOffset(2026, 12, 9, 15, 25, 0, TimeSpan.FromHours(7));
        clock.Advance(nearStart - clock.GetUtcNow());
        await WithScheduleAsync(async (db, host, seed, _) =>
        {
            branchId = seed.BranchId;
            (await db.SystemSettings.SingleAsync(x => x.Key == "DepositDeadlineHours")).Value = "1";
            (await db.SystemSettings.SingleAsync(x => x.Key == "BankTransferGraceMinutes")).Value = "10";
            await ConfigureReceivingAccount(db, branchId);
            using var customer = NewClient(host);
            await SignInAsync(customer, "customer1");
            var bank = await OpenOnlineDraft(customer, seed, "2026-12-09");
            using var committed = await PostAsync(customer, OnlineConfirmPath, bank.Token, BankFields(bank));
            Assert.Equal(HttpStatusCode.Redirect, committed.StatusCode);
            var capped = await BankBooking(db, 9);
            Assert.Equal(capped.StartTime.AddMinutes(-5), capped.DepositDeadlineAt);
            Assert.Equal(capped.StartTime, capped.HoldExpiresAt);

            var draft = await OpenOnlineDraft(customer, seed, "2026-12-10");
            var selected = BankFields(draft);
            (await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent")).Value = "0";
            await db.SaveChangesAsync();
            using var stale = await PostAsync(customer, OnlineConfirmPath, draft.Token, selected);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var zero = await ReadOnlineDraft(customer, draft.Url);
            Assert.DoesNotContain("value=\"BankTransfer\"", zero.Html);
            using var submitted = await PostAsync(customer, OnlineConfirmPath, zero.Token, OnlineFields(zero, "0900000001", false));
            var receipt = await customer.GetStringAsync(RedirectPath(submitted));
            Assert.Contains("không yêu cầu đặt cọc", WebUtility.HtmlDecode(receipt));
            var row = await db.Bookings.AsNoTracking().SingleAsync(x => x.StartTime == new DateTime(2026, 12, 10, 16, 30, 0));
            Assert.Equal(BookingStatus.Confirmed, row.Status);
            Assert.Null(row.PayRef);
            Assert.Null(row.BankBinSnapshot);
            Assert.Null(row.DepositDeadlineAt);
            Assert.Null(row.HoldExpiresAt);
            using var qr = await customer.GetAsync($"/portal/bookings/{row.Id}/qr.png");
            Assert.Equal(HttpStatusCode.NotFound, qr.StatusCode);
            Assert.False(await db.Payments.AnyAsync(x => x.BookingId == row.Id || x.BookingId == capped.Id));
            Assert.Empty(await db.BankTransactions.ToArrayAsync());
        }, clock, builder => ConfigureFakeBank(builder, () => branchId));
    }

    private static void ConfigureFakeBank(IWebHostBuilder builder, Func<int> branchId) =>
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["OnlineBankPayments:Mode"] = "Fake",
                [$"OnlineBankPayments:Accounts:{branchId()}"] = DemoAccount
            }));

    private static async Task ConfigureReceivingAccount(AppDbContext db, int id)
    {
        var branch = await db.Branches.SingleAsync(x => x.Id == id);
        branch.BankBin = "000000";
        branch.BankAccountNumber = DemoAccount;
        branch.BankAccountName = DemoAccountHolder;
        branch.BankName = "Mock bank";
        await db.SaveChangesAsync();
    }

    private static Task<AeroZone.Domain.Entities.Booking> BankBooking(AppDbContext db, int day) =>
        db.Bookings.AsNoTracking().SingleAsync(x => x.StartTime == new DateTime(2026, 12, day, 16, 30, 0) && x.PayRef != null);

    private static KeyValuePair<string, string>[] BankFields(OnlineDraftForm draft, string phone = "0900000001", bool update = false)
    {
        var terms = Regex.Match(draft.Html, "name=\"bankTerms\"[^>]*value=\"([a-fA-F0-9]{64})\"");
        Assert.True(terms.Success, "Missing bank offer");
        return [.. OnlineFields(draft, phone, update), new("paymentMethod", "BankTransfer"), new("bankTerms", terms.Groups[1].Value)];
    }
}
