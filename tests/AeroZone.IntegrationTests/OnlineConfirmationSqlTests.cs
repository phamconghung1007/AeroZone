using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private const string OnlineConfirmPath = "/portal/booking/confirm";
    private const string OnlineSendPath = "/portal/booking/contact/send";

    [Fact]
    public async Task OnlineConfirmationRechecksPhoneOwnershipExpiryAndConflictingBooking()
    {
        var clock = new ScheduleClock();
        var inbox = new BookingSmsInbox();
        await WithScheduleAsync(async (db, host, seed, _) =>
        {
            using var customer = NewClient(host);
            using var staff = NewClient(host);
            await SignInAsync(customer, "customer1");
            await SignInAsync(staff, "staff1_1");
            const string target = "0987654987";
            var draft = await OpenOnlineDraft(customer, seed, "2026-12-09");
            var fields = OnlineFields(draft, target, true);
            using var send = await PostAsync(customer, OnlineSendPath, draft.Token, [.. fields, new("password", FixturePassword)]);
            send.EnsureSuccessStatusCode();
            var code = Assert.IsType<string>(inbox.Code);
            var competitor = await db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002");
            var initialPhone = competitor.PhoneNumber;
            var initialVerification = competitor.PhoneVerifiedAt;
            competitor.PhoneNumber = target;
            competitor.PhoneVerifiedAt = null;
            await db.SaveChangesAsync();
            using var taken = await PostAsync(customer, OnlineConfirmPath, draft.Token, [.. fields, new("code", code)]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, taken.StatusCode);
            Assert.Contains("Không thể cập nhật số điện thoại này", WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync()));

            competitor.PhoneNumber = initialPhone;
            competitor.PhoneVerifiedAt = initialVerification;
            await db.SaveChangesAsync();
            clock.Advance(TimeSpan.FromMinutes(15));
            using var expired = await PostAsync(customer, OnlineConfirmPath, draft.Token, [.. fields, new("code", code)]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, expired.StatusCode);
            using var resend = await PostAsync(customer, OnlineSendPath, draft.Token, fields);
            resend.EnsureSuccessStatusCode();
            using var booking = await PostAsync(staff, CreatePath, await TokenAsync(staff, FormPath(seed.BranchId, seed.Opening.CourtId, 21)),
                [.. SlotFields(seed.Opening.CourtId, seed.Opening.CustomerId), new("name", "Fixture"), new("requestKey", Guid.NewGuid().ToString("N"))]);
            Assert.Equal(HttpStatusCode.Created, booking.StatusCode);
            var committed = await SnapshotAsync(db);
            using var conflict = await PostAsync(customer, OnlineConfirmPath, draft.Token, [.. fields, new("code", inbox.Code!)]);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal(committed, await SnapshotAsync(db));
            Assert.Equal("0900000001", await db.Customers.Where(x => x.Id == seed.Opening.CustomerId).Select(x => x.PhoneNumber).SingleAsync());
            Assert.False(await db.VerificationChallenges.AnyAsync(x => x.ConsumedAt != null));
            Assert.False(await db.AuditLogs.AnyAsync(x => x.Operation == "ConfirmOnlineBooking"));
        }, clock, builder => ConfigureBookingOtp(builder, inbox));
    }

    [Fact]
    public Task OnlineConfirmationSnapshotAndUnchangedVerifiedPhoneKeepProfileAndLedger() =>
        WithScheduleAsync(async (db, host, seed, probe) =>
        {
            using var customer = NewClient(host);
            await SignInAsync(customer, "customer1");
            var owner = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "customer1");
            var profile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
            var foreignPhone = await db.Customers.Where(x => db.Users.Any(u => u.Id == x.UserId && u.Username == "customer2"))
                .Select(x => x.PhoneNumber).SingleAsync();
            var payments = await db.Payments.CountAsync();
            var draft = await OpenOnlineDraft(customer, seed, "2026-12-09");
            Assert.Contains($"value=\"{profile.PhoneNumber}\"", draft.Html);
            var snapshot = OnlineFields(draft, foreignPhone!, false);
            using var noCsrf = await customer.PostAsync(OnlineConfirmPath, new FormUrlEncodedContent(snapshot));
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
            using var invalid = await PostAsync(customer, OnlineConfirmPath, draft.Token, OnlineFields(draft, "", false));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
            var deadline = await db.SystemSettings.SingleAsync(x => x.Key == "DepositDeadlineHours");
            deadline.Value = "12";
            await db.SaveChangesAsync();
            using var stalePolicy = await PostAsync(customer, OnlineConfirmPath, draft.Token, snapshot);
            Assert.Equal(HttpStatusCode.Conflict, stalePolicy.StatusCode);
            draft = await ReadOnlineDraft(customer, draft.Url);

            probe.Reset();
            var latency = Stopwatch.StartNew();
            using var created = await PostAsync(customer, OnlineConfirmPath, draft.Token, OnlineFields(draft, foreignPhone!, false));
            output.WriteLine(FormattableString.Invariant($"AZ-022 snapshot confirmation elapsedMs={latency.Elapsed.TotalMilliseconds:F2}; sqlCommands={probe.Commands}"));
            var receipt = RedirectPath(created);
            Assert.StartsWith("/portal/booking/receipt?key=", receipt);
            using var other = NewClient(host);
            await SignInAsync(other, "customer2");
            using var foreign = await other.GetAsync(receipt);
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
            var pending = await db.Bookings.AsNoTracking().SingleAsync(x => x.StartTime == new DateTime(2026, 12, 9, 16, 30, 0));
            Assert.Equal(BookingStatus.Pending, pending.Status);
            Assert.Equal(pending.DepositDeadlineAt, pending.HoldExpiresAt);
            Assert.Equal(12, pending.DepositDeadlineHoursSnapshot);
            Assert.Equal(foreignPhone, pending.ContactPhone);
            var setting = await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent");
            setting.Value = "0";
            await db.SaveChangesAsync();
            var next = await OpenOnlineDraft(customer, seed, "2026-12-10");
            using var verified = await PostAsync(customer, OnlineConfirmPath, next.Token, OnlineFields(next, profile.PhoneNumber!, true));
            Assert.StartsWith("/portal/booking/receipt?key=", RedirectPath(verified));
            var confirmed = await db.Bookings.AsNoTracking().SingleAsync(x => x.StartTime == new DateTime(2026, 12, 10, 16, 30, 0));
            Assert.Equal(BookingStatus.Confirmed, confirmed.Status);
            Assert.Null(confirmed.DepositDeadlineAt);
            Assert.Null(confirmed.HoldExpiresAt);
            Assert.Equal(profile.RowVersion, await db.Customers.Where(x => x.Id == profile.Id).Select(x => x.RowVersion).SingleAsync());
            Assert.Equal(owner.SecurityStamp, await db.Users.Where(x => x.Id == owner.Id).Select(x => x.SecurityStamp).SingleAsync());
            Assert.Equal(payments, await db.Payments.CountAsync());
            Assert.Empty(await db.VerificationChallenges.ToArrayAsync());
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlineConfirmationPhoneProofRollsBackAndRecoversLostCommit(bool missingPhone)
    {
        var inbox = new BookingSmsInbox();
        var fault = new ConfirmationSqlFault();
        var notification = new BookingConfirmationNotifier();
        await WithScheduleAsync(async (db, host, seed, probe) =>
        {
            using var customer = NewClient(host);
            using var second = NewClient(host);
            var row = await db.Customers.SingleAsync(x => x.Id == seed.Opening.CustomerId);
            row.CreatedAt = Day.AddDays(-1);
            if (missingPhone)
            {
                row.PhoneVerifiedAt = null;
                row.PhoneNumber = null;
            }
            await db.SaveChangesAsync();
            await SignInAsync(customer, "customer1");
            await SignInAsync(second, "customer1");
            var user = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "customer1");
            var prior = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
            var draft = await OpenOnlineDraft(customer, seed, "2026-12-09");
            var otherDraft = await OpenOnlineDraft(second, seed, "2026-12-09");
            const string target = "0987654987";
            var fields = OnlineFields(draft, target, true);
            using var send = await PostAsync(customer, OnlineSendPath, draft.Token, [.. fields, new("password", FixturePassword)]);
            send.EnsureSuccessStatusCode();
            Assert.Contains("Mã SMS hết hạn", await send.Content.ReadAsStringAsync());
            var code = Assert.IsType<string>(inbox.Code);

            using var foreign = await PostAsync(second, OnlineConfirmPath, otherDraft.Token, [.. OnlineFields(otherDraft, target, true), new("code", code)]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, foreign.StatusCode);
            using var changed = await PostAsync(customer, OnlineConfirmPath, draft.Token,
                [.. OnlineFields(draft, "0987654988", true), new("code", code)]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, changed.StatusCode);
            using var wrong = await PostAsync(customer, OnlineConfirmPath, draft.Token,
                [.. fields, new("code", code == "000000" ? "000001" : "000000")]);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
            Assert.Equal(1, (await db.VerificationChallenges.AsNoTracking().SingleAsync()).FailedAttempts);
            var before = await SnapshotAsync(db);
            var paymentCount = await db.Payments.CountAsync();
            for (var boundary = 1; boundary <= (missingPhone ? 1 : 4); boundary++)
            {
                fault.FailAfter = boundary;
                using var failure = await PostAsync(customer, OnlineConfirmPath, draft.Token, [.. fields, new("code", code)]);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, failure.StatusCode);
                Assert.Equal(before, await SnapshotAsync(db));
                Assert.Empty(await db.BookingCodeSequences.ToArrayAsync());
                Assert.Empty(await db.BookingPriceDetails.ToArrayAsync());
                Assert.False(await db.AuditLogs.AnyAsync(x => x.Operation == "ConfirmOnlineBooking"));
                Assert.Null((await db.VerificationChallenges.AsNoTracking().SingleAsync()).ConsumedAt);
                Assert.Equal(prior.RowVersion, await db.Customers.Where(x => x.Id == prior.Id).Select(x => x.RowVersion).SingleAsync());
                Assert.Equal(user.SecurityStamp, await db.Users.Where(x => x.Id == user.Id).Select(x => x.SecurityStamp).SingleAsync());
                Assert.Equal(0, notification.Count);
            }

            fault.LoseAcknowledgement = !missingPhone;
            probe.Reset();
            var latency = Stopwatch.StartNew();
            using var created = await PostAsync(customer, OnlineConfirmPath, draft.Token, [.. fields, new("code", code)]);
            output.WriteLine(FormattableString.Invariant($"AZ-022 phone update confirmation elapsedMs={latency.Elapsed.TotalMilliseconds:F2}; sqlCommands={probe.Commands}; lostAcknowledgement={!missingPhone}"));
            var receipt = RedirectPath(created);
            Assert.StartsWith("/portal/booking/receipt?key=", receipt);
            Assert.Equal(missingPhone ? 0 : 1, fault.LostAcknowledgements);
            Assert.Equal(1, notification.Count);
            using var staleSession = await second.GetAsync(receipt);
            Assert.StartsWith("/account/login", RedirectPath(staleSession));
            await SignInAsync(customer, "customer1");
            Assert.Contains("BK20261209-", await customer.GetStringAsync(receipt));
            var csrf = await TokenAsync(customer, receipt);
            using var replay = await PostAsync(customer, OnlineConfirmPath, csrf, fields);
            Assert.Equal(receipt, RedirectPath(replay));
            using var changedReplay = await PostAsync(customer, OnlineConfirmPath, csrf, OnlineFields(draft, target, false));
            Assert.Equal(HttpStatusCode.Conflict, changedReplay.StatusCode);
            Assert.Equal(before.Length + 1, await db.Bookings.CountAsync());
            Assert.Equal(4, await db.BookingPriceDetails.CountAsync());
            Assert.Equal(1, (await db.BookingCodeSequences.SingleAsync()).LastSequence);
            Assert.Equal(paymentCount, await db.Payments.CountAsync());
            Assert.NotNull((await db.VerificationChallenges.AsNoTracking().SingleAsync()).ConsumedAt);
            var updated = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == prior.Id);
            Assert.Equal(target, updated.PhoneNumber);
            Assert.NotNull(updated.PhoneVerifiedAt);
            Assert.NotEqual(user.SecurityStamp, await db.Users.Where(x => x.Id == user.Id).Select(x => x.SecurityStamp).SingleAsync());
            Assert.Equal(1, notification.Count);
        }, configure: builder =>
        {
            ConfigureBookingOtp(builder, inbox);
            builder.ConfigureServices(services => services.AddSingleton<IBookingNotifier>(notification));
        }, interceptors: [fault.Save, fault]);
    }

    private static void ConfigureBookingOtp(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder, BookingSmsInbox inbox)
    {
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Otp:Enabled"] = "true", ["Otp:ActiveKeyVersion"] = "test",
            ["Otp:HmacKeys:test"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        }));
        builder.ConfigureServices(services => services.AddSingleton<ISmsSender>(inbox));
    }

    private static async Task<OnlineDraftForm> OpenOnlineDraft(HttpClient client, ScheduleSeed seed, string date)
    {
        var token = await TokenAsync(client, "/portal/search");
        KeyValuePair<string, string>[] fields = [new("branchId", seed.BranchId.ToString()), new("courtId", seed.Opening.CourtId.ToString()),
            new("date", date), new("first", "21"), new("last", "24")];
        using var quote = await PostAsync(client, "/portal/pricing/preview", token, fields);
        quote.EnsureSuccessStatusCode();
        using var preview = await JsonAsync(quote);
        using var next = await PostAsync(client, "/portal/booking/draft", token,
            [.. fields, new("revision", preview.RootElement.GetProperty("revision").GetString()!)]);
        next.EnsureSuccessStatusCode();
        using var page = await JsonAsync(next);
        return await ReadOnlineDraft(client, page.RootElement.GetProperty("url").GetString()!);
    }

    private static async Task<OnlineDraftForm> ReadOnlineDraft(HttpClient client, string url)
    {
        var html = await client.GetStringAsync(url);
        return new(url, html, Hidden("__RequestVerificationToken"), Hidden("draft"), Hidden("requestKey"), Hidden("terms"));
        string Hidden(string name)
        {
            var match = Regex.Match(html, $"name=\"{name}\"[^>]*value=\"([^\"]+)\"");
            Assert.True(match.Success, $"Missing form field {name}");
            return WebUtility.HtmlDecode(match.Groups[1].Value);
        }
    }

    private static KeyValuePair<string, string>[] OnlineFields(OnlineDraftForm draft, string phone, bool update) =>
        [new("draft", draft.Id), new("terms", draft.Terms), new("requestKey", draft.Key), new("name", "Người liên hệ"),
            new("phone", phone), new("notes", "Liên hệ trong giờ hành chính"), new("updatePhone", update ? "true" : "false")];

    private sealed record OnlineDraftForm(string Url, string Html, string Token, string Id, string Key, string Terms)
    {
        public override string ToString() => nameof(OnlineDraftForm);
    }

    private sealed class BookingSmsInbox : ISmsSender
    {
        internal string? Code { get; private set; }
        public Task<DeliveryStatus> SendAsync(SmsMessage message, CancellationToken ct)
        {
            Code = message.Body[^6..];
            return Task.FromResult(DeliveryStatus.Accepted);
        }
    }

    private sealed class BookingConfirmationNotifier : IBookingNotifier
    {
        internal int Count { get; private set; }
        public Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct)
        {
            Count += changes.Count;
            return Task.CompletedTask;
        }
    }

    private sealed class ConfirmationSqlFault : DbTransactionInterceptor
    {
        internal int FailAfter { get; set; }
        internal bool LoseAcknowledgement { get; set; }
        internal int LostAcknowledgements { get; private set; }
        internal IInterceptor Save => new SaveFault(this);

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!LoseAcknowledgement) return Task.CompletedTask;
            LoseAcknowledgement = false;
            LostAcknowledgements++;
            throw new IOException("Test lost acknowledgement after SQL commit.");
        }

        private sealed class SaveFault(ConfirmationSqlFault fault) : SaveChangesInterceptor
        {
            public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
                CancellationToken cancellationToken = default)
            {
                if (eventData.Context?.Database.CurrentTransaction is not null && fault.FailAfter > 0 && --fault.FailAfter == 0)
                    throw new DbUpdateException("Test failure after a transactional booking save.");
                return ValueTask.FromResult(result);
            }
        }
    }
}
