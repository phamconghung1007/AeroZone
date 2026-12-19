using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private async Task VerifyBrowserWhenRequestedAsync(AppDbContext db, ScheduleSeed seed, WebApplicationFactory<Program> app)
    {
        var workerBrowser = Environment.GetEnvironmentVariable("AEROZONE_WORKER_BROWSER") == "1";
        var paymentBrowser = Environment.GetEnvironmentVariable("AEROZONE_PAYMENT_BROWSER") == "1";
        var confirmationBrowser = paymentBrowser || Environment.GetEnvironmentVariable("AEROZONE_CONFIRMATION_BROWSER") == "1";
        var portalBrowser = confirmationBrowser || Environment.GetEnvironmentVariable("AEROZONE_PORTAL_BROWSER") == "1";
        if (!workerBrowser && !portalBrowser && Environment.GetEnvironmentVariable("AEROZONE_SCHEDULE_BROWSER") != "1")
            return;

        // The AZ-014 snapshot test changed the live profile before reaching this optional fixture.
        var customer = await db.Customers.FindAsync(seed.Opening.CustomerId);
        Assert.NotNull(customer);
        customer.FullName = "Nguyễn Văn An";
        customer.PhoneNumber = "0900000001";
        if (confirmationBrowser)
        {
            var pendingLimit = await db.SystemSettings.SingleAsync(x => x.Key == "MaxPendingPerCustomer");
            pendingLimit.Value = "6";
        }
        var vietnamOffset = TimeSpan.FromHours(7);
        var today = DateTimeOffset.UtcNow.ToOffset(vietnamOffset).Date.AddDays(1);
        // Use a future test-only instant so the real-time Hub session will not expire at the machine's current hour.
        var now = today.AddHours(21).AddMinutes(workerBrowser ? 29 : 10).AddSeconds(workerBrowser ? 30 : 0);
        var todayShift = today - Day;
        foreach (var row in await db.Bookings.ToArrayAsync())
        {
            row.StartTime += todayShift;
            row.EndTime += todayShift;
            row.CreatedAt += todayShift;
            row.CheckedInAt += todayShift;
            row.CompletedAt += todayShift;
            row.DepositDeadlineAt += todayShift;
            row.HoldExpiresAt += todayShift;
            row.CancelledAt += todayShift;
        }
        foreach (var payment in await db.Payments.ToArrayAsync())
            payment.PaymentTime += todayShift;
        foreach (var refund in await db.RefundRequests.ToArrayAsync())
            refund.RequestedAt += todayShift;

        var daysToWednesday = ((int)DayOfWeek.Wednesday - (int)today.DayOfWeek + 7) % 7;
        var day = today.AddDays(daysToWednesday < 2 ? daysToWednesday + 7 : daysToWednesday);
        db.Bookings.AddRange(NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            day.AddHours(8), day.AddHours(9), BookingStatus.Confirmed), NewBooking(seed.Opening.CourtId,
            seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value, day.AddHours(11), day.AddHours(12), BookingStatus.Confirmed));
        db.Bookings.Add(NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            day.AddDays(14).AddHours(18), day.AddDays(14).AddHours(19), BookingStatus.Confirmed));
        var checkIn = seed.Closing;
        var checkInHour = Math.Clamp(now.Hour, 6, 22);
        checkIn.StartTime = today.AddHours(checkInHour);
        checkIn.EndTime = today.AddHours(checkInHour + 2);
        checkIn.NoShowGraceMinutesSnapshot = 120;

        // Settlement fixtures stay on a separate date so the accepted grid assertions still use the same population.
        var settlementDay = today.AddDays(-1);
        var loyaltyCustomer = await db.Customers.SingleAsync(x => x.TotalPoints == 120);
        var ordinary = NewBooking(seed.Opening.CourtId, loyaltyCustomer.Id, seed.Opening.CreatedByUserId!.Value,
            settlementDay.AddHours(16), settlementDay.AddHours(18), BookingStatus.CheckedIn);
        ordinary.ContactName = loyaltyCustomer.FullName;
        ordinary.OriginalAmount = ordinary.FinalAmount = 250_000;
        ordinary.DepositAmount = 0;
        ordinary.DiscountPercent = 0;
        var zero = NewBooking(seed.Opening.CourtId, loyaltyCustomer.Id, seed.Opening.CreatedByUserId!.Value,
            settlementDay.AddHours(19), settlementDay.AddHours(20), BookingStatus.CheckedIn);
        zero.OriginalAmount = zero.FinalAmount = zero.DepositAmount = 0;
        zero.DiscountPercent = 0;
        loyaltyCustomer.TotalPoints = 480;
        loyaltyCustomer.MembershipTierId = await db.MembershipTiers.Where(x => x.MinPoints == 0).Select(x => x.Id).SingleAsync();
        db.PointTransactions.Add(new PointTransaction
        {
            CustomerId = loyaltyCustomer.Id, Kind = PointTransactionKind.Manual, Points = 360, Reason = "Browser fixture",
            CreatedAt = now, CreatedByUserId = seed.Opening.CreatedByUserId, AdjustmentKey = "BrowserFixture:Opening480"
        });
        db.Bookings.AddRange(ordinary, zero);
        var correction = await db.Bookings.SingleAsync(x => x.Status == BookingStatus.Completed);
        var completedBeforeCorrection = correction.CompletedAt;
        var historicalRefund = await AddBrowserRefundHistoryAsync(db, correction, customer);
        await db.SaveChangesAsync();
        Booking? expiredBank = null;
        Booking? noDeposit = null;
        if (paymentBrowser)
        {
            await ConfigureReceivingAccount(db, seed.BranchId);
            expiredBank = NewBooking(seed.Opening.CourtId, customer.Id, seed.Opening.CreatedByUserId!.Value,
                today.AddDays(2).AddHours(15), today.AddDays(2).AddHours(16), BookingStatus.Pending);
            expiredBank.Channel = BookingChannel.Online;
            expiredBank.CreatedAt = now.AddHours(-2);
            expiredBank.ContactPhone = customer.PhoneNumber;
            expiredBank.DepositDeadlineAt = now.AddMinutes(-10);
            expiredBank.HoldExpiresAt = now;
            expiredBank.PayRef = "AZZZZ99999";
            expiredBank.BankBinSnapshot = "000000";
            expiredBank.BankAccountNumberSnapshot = DemoAccount;
            expiredBank.BankAccountNameSnapshot = DemoAccountHolder;
            expiredBank.BankNameSnapshot = "Mock bank";
            noDeposit = NewBooking(seed.Opening.CourtId, customer.Id, seed.Opening.CreatedByUserId.Value,
                today.AddDays(2).AddHours(17), today.AddDays(2).AddHours(18), BookingStatus.Confirmed);
            noDeposit.Channel = BookingChannel.Online;
            noDeposit.ContactPhone = customer.PhoneNumber;
            noDeposit.DepositAmount = 0;
            db.Bookings.AddRange(expiredBank, noDeposit);
            await db.SaveChangesAsync();
        }
        var earlyStart = day.AddDays(2).AddHours(16);
        var lateStart = today.AddDays(1).AddHours(6);
        var early = await AddBrowserCancellationAsync(db, seed, earlyStart, now, 24);
        var late = await AddBrowserCancellationAsync(db, seed, lateStart, now, 48);
        var fixedChild = await AddBrowserCancellationAsync(db, seed, day.AddDays(1).AddHours(16), now, 24);
        var fixedDate = DateOnly.FromDateTime(fixedChild.StartTime);
        var fixedSchedule = new FixedSchedule
        {
            CourtId = fixedChild.CourtId, CustomerId = fixedChild.CustomerId, DayOfWeek = fixedDate.DayOfWeek,
            StartMinute = 16 * 60, EndMinute = 17 * 60, StartDate = fixedDate, EndDate = fixedDate.AddDays(21),
            IsActive = true, CreatedByUserId = fixedChild.CreatedByUserId!.Value, CreatedAt = fixedChild.CreatedAt
        };
        db.FixedSchedules.Add(fixedSchedule);
        await db.SaveChangesAsync();
        fixedChild.FixedScheduleId = fixedSchedule.Id;
        fixedChild.BookingType = BookingType.Fixed;
        fixedChild.Channel = BookingChannel.System;
        await db.SaveChangesAsync();
        Booking? workerExpiry = null;
        Booking? workerNoShow = null;
        if (workerBrowser)
        {
            var court = new Court { BranchId = seed.BranchId, Name = "Sân thử tác vụ", CourtType = CourtType.Standard,
                IsActive = true, CreatedAt = today.AddDays(-1) };
            db.Courts.Add(court);
            await db.SaveChangesAsync();
            var boundary = today.AddHours(21).AddMinutes(30);
            workerExpiry = NewBooking(court.Id, customer.Id, seed.Opening.CreatedByUserId!.Value,
                boundary, boundary.AddHours(1), BookingStatus.Pending);
            workerNoShow = NewBooking(court.Id, customer.Id, seed.Opening.CreatedByUserId!.Value,
                boundary.AddHours(-1.5), boundary, BookingStatus.Confirmed);
            workerNoShow.NoShowGraceMinutesSnapshot = 120;
            db.Bookings.AddRange(workerExpiry, workerNoShow);
            await db.SaveChangesAsync();
        }

        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AeroZone.sln")))
            root = Directory.GetParent(root)?.FullName ?? throw new DirectoryNotFoundException("AeroZone checkout");
        var content = Path.Combine(root, "src", "AeroZone.Web");
        var tls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AeroZone", "DevelopmentTls");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var origin = $"https://localhost:{port}";
        var connection = app.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default")!;
        Assert.StartsWith("AeroZoneDb_Test_", new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connection).InitialCatalog);
        var outputPath = Path.Combine(root, "artifacts", "az018-browser");
        Directory.CreateDirectory(outputPath);

        // The independent Kestrel process uses the same trusted localhost certificate and isolated
        // SQL fixture. Credentials stay in its process environment and are never command arguments.
        var web = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = content, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        web.ArgumentList.Add(typeof(Program).Assembly.Location);
        web.Environment["ASPNETCORE_URLS"] = origin;
        web.Environment["Authentication__PublicOrigin"] = origin;
        web.Environment["Authentication__Google__Enabled"] = "false";
        web.Environment["Otp__Enabled"] = "false";
        var smsSink = confirmationBrowser ? Path.Combine(outputPath, $"sms-{Guid.NewGuid():N}.tmp") : null;
        if (smsSink is not null)
        {
            web.Environment["Otp__Enabled"] = "true";
            web.Environment["Otp__ActiveKeyVersion"] = "browser";
            web.Environment["Otp__HmacKeys__browser"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            web.Environment["AEROZONE_BROWSER_SMS_SINK"] = smsSink;
        }
        web.Environment["ConnectionStrings__Default"] = connection;
        web.Environment["ASPNETCORE_Kestrel__Certificates__Default__Path"] = Path.Combine(tls, "localhost.pfx");
        web.Environment["ASPNETCORE_Kestrel__Certificates__Default__Password"] =
            await File.ReadAllTextAsync(Path.Combine(tls, "pfx-password"));
        var keyPath = Path.Combine(outputPath, $"keys-{Guid.NewGuid():N}");
        // The Development key directory keeps fixture keys away from both developer and test-host keys.
        web.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        web.Environment["DOTNET_ENVIRONMENT"] = "Development";
        if (paymentBrowser)
        {
            web.Environment["OnlineBankPayments__Mode"] = "Fake";
            web.Environment[$"OnlineBankPayments__Accounts__{seed.BranchId}"] = DemoAccount;
        }
        web.Environment["Workers__Enabled"] = workerBrowser ? "true" : "false";
        web.Environment["Authentication__DevelopmentKeyDirectory"] = keyPath;
        web.Environment["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location;
        web.Environment["AEROZONE_BROWSER_FIXTURE_CLOCK"] = new DateTimeOffset(now, vietnamOffset)
            .ToString("O", CultureInfo.InvariantCulture);

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        using var server = Process.Start(web)!;
        var webOutput = server.StandardOutput.ReadToEndAsync(ct);
        var webErrors = server.StandardError.ReadToEndAsync(ct);
        try
        {
            using var client = new HttpClient();
            while (true)
            {
                if (server.HasExited)
                    throw new InvalidOperationException($"Isolated Kestrel exited with code {server.ExitCode}.");
                try
                {
                    using var ready = await client.GetAsync($"{origin}/health/ready", ct);
                    if (ready.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConnectionError)
                {
                    // The listener is still starting.
                }
                await Task.Delay(200, ct);
            }

            var browser = new ProcessStartInfo("node") { WorkingDirectory = root, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            browser.ArgumentList.Add(Path.Combine(root, "tests", workerBrowser ? "schedule-worker-browser.mjs" : "schedule-browser.mjs"));
            if (portalBrowser) browser.ArgumentList.Add("--portal");
            if (smsSink is not null) browser.Environment["AEROZONE_BROWSER_SMS_SINK"] = smsSink;
            if (paymentBrowser)
            {
                browser.Environment["AEROZONE_BROWSER_EXPIRED_QR_ID"] = expiredBank!.Id.ToString(CultureInfo.InvariantCulture);
                browser.Environment["AEROZONE_BROWSER_NO_DEPOSIT_ID"] = noDeposit!.Id.ToString(CultureInfo.InvariantCulture);
            }
            browser.Environment["AEROZONE_BROWSER_ORIGIN"] = origin;
            browser.Environment["AEROZONE_BROWSER_WORKSPACE"] = outputPath;
            browser.Environment["AEROZONE_BROWSER_FIXTURE_PASSWORD"] = FixturePassword;
            browser.Environment["AEROZONE_BROWSER_BRANCH"] = seed.BranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FOREIGN_BRANCH"] = seed.ForeignBranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FOREIGN_BOOKING"] = seed.ForeignBooking.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CUSTOMER"] = seed.Opening.CustomerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_EMPTY_BRANCH"] = seed.EmptyBranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CHECKIN_CODE"] = checkIn.BookingCode;
            browser.Environment["AEROZONE_BROWSER_CHECKIN_DATE"] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_TOMORROW"] = today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CREATE_DATE"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FIXED_DATE"] = day.AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FIXED_COURT"] = seed.Opening.CourtId.ToString(CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_SETTLEMENT_DATE"] = settlementDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_SETTLEMENT_CODE"] = ordinary.BookingCode;
            browser.Environment["AEROZONE_BROWSER_ZERO_CODE"] = zero.BookingCode;
            browser.Environment["AEROZONE_BROWSER_CORRECTION_CODE"] = correction.BookingCode;
            browser.Environment["AEROZONE_BROWSER_CANCEL_EARLY_ID"] = early.Id.ToString(CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CANCEL_EARLY_CODE"] = early.BookingCode;
            browser.Environment["AEROZONE_BROWSER_CANCEL_EARLY_DATE"] = early.StartTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CANCEL_LATE_ID"] = late.Id.ToString(CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_STALE_FIXED_ID"] = fixedSchedule.Id.ToString(CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_STALE_FIXED_CHILD_ID"] = fixedChild.Id.ToString(CultureInfo.InvariantCulture);
            if (workerExpiry is not null && workerNoShow is not null)
            {
                browser.Environment["AEROZONE_BROWSER_WORKER_EXPIRY"] = workerExpiry.BookingCode;
                browser.Environment["AEROZONE_BROWSER_WORKER_NOSHOW"] = workerNoShow.BookingCode;
            }
            var beforePortal = portalBrowser ? await SnapshotAsync(db) : null;
            using var process = Process.Start(browser)!;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            try
            {
                await process.WaitForExitAsync(ct);
                output.WriteLine(await stdout);
                Assert.True(process.ExitCode == 0, await stderr);
                if (beforePortal is not null)
                {
                    if (confirmationBrowser)
                    {
                        Assert.Equal(beforePortal.Length + (paymentBrowser ? 4 : 3), await db.Bookings.CountAsync(ct));
                        Assert.Equal("0987654987", await db.Customers.Where(x => x.Id == seed.Opening.CustomerId)
                            .Select(x => x.PhoneNumber).SingleAsync(ct));
                        Assert.Equal(1, await db.VerificationChallenges.CountAsync(x => x.ConsumedAt != null, ct));
                        return;
                    }
                    Assert.Equal(beforePortal, await SnapshotAsync(db));
                    Assert.False(await db.BookingCodeSequences.AnyAsync(ct));
                    return;
                }
                if (workerExpiry is not null && workerNoShow is not null)
                {
                    Assert.Equal(BookingStatus.Cancelled, await db.Bookings.Where(x => x.Id == workerExpiry.Id).Select(x => x.Status).SingleAsync(ct));
                    Assert.Equal(BookingStatus.NoShow, await db.Bookings.Where(x => x.Id == workerNoShow.Id).Select(x => x.Status).SingleAsync(ct));
                    return;
                }
                var expectedCode = FormattableString.Invariant($"BK{day:yyyyMMdd}-001");
                var committed = await db.Bookings.AsNoTracking().SingleAsync(booking => booking.BookingCode == expectedCode, ct);
                Assert.Equal("Liên hệ riêng của booking", committed.ContactName);
                Assert.Equal(4, await db.BookingPriceDetails.CountAsync(block => block.BookingId == committed.Id, ct));
                var entityId = committed.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(1, await db.AuditLogs.CountAsync(audit => audit.EntityId == entityId &&
                    audit.Action == "Booking.Created" && audit.Operation == "CreateBooking" &&
                    audit.Outcome == AuditOutcome.Succeeded, ct));
                Assert.Equal(2, await db.BookingCodeSequences.Where(sequence => sequence.BookingDate == DateOnly.FromDateTime(day))
                    .Select(sequence => sequence.LastSequence).SingleAsync(ct));
                var cash = await db.Payments.AsNoTracking().Where(payment => payment.BookingId == committed.Id).OrderBy(payment => payment.Id).ToArrayAsync(ct);
                Assert.Equal(new[] { 20_000m, 40_000m }, cash.Select(payment => payment.Amount));
                Assert.Equal(60_000m, committed.PaidAmount);
                Assert.Equal(BookingStatus.Confirmed, committed.Status);
                var arrival = await db.Bookings.AsNoTracking().SingleAsync(item => item.Id == checkIn.Id, ct);
                Assert.Equal(BookingStatus.CheckedIn, arrival.Status);
                Assert.NotNull(arrival.CheckedInAt);
                Assert.False(await db.Payments.AnyAsync(payment => payment.BookingId == checkIn.Id, ct));
                Assert.Equal(new[] { 100_000m, 150_000m }, await db.Payments.Where(x => x.BookingId == ordinary.Id)
                    .OrderBy(x => x.Id).Select(x => x.Amount).ToArrayAsync(ct));
                Assert.Equal(25, await db.PointTransactions.Where(x => x.BookingId == ordinary.Id).SumAsync(x => x.Points, ct));
                Assert.False(await db.Payments.AnyAsync(x => x.BookingId == zero.Id, ct));
                Assert.Equal(2, await db.Bookings.CountAsync(x => (x.Id == zero.Id || x.Id == ordinary.Id) &&
                    x.Status == BookingStatus.Completed, ct));
                var corrected = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == correction.Id, ct);
                Assert.Equal((BookingStatus.Completed, 90_000m, completedBeforeCorrection),
                    (corrected.Status, corrected.PaidAmount, corrected.CompletedAt));
                Assert.Equal(9, await db.PointTransactions.Where(x => x.BookingId == correction.Id).SumAsync(x => x.Points, ct));
                Assert.Equal(RefundStatus.Completed, await db.RefundRequests.Where(x => x.PaymentId == historicalRefund)
                    .Select(x => x.Status).SingleAsync(ct));
                var earlyAfter = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == early.Id, ct);
                var lateAfter = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == late.Id, ct);
                Assert.Equal((BookingStatus.Cancelled, 0m), (earlyAfter.Status, earlyAfter.PaidAmount));
                Assert.Equal((BookingStatus.Cancelled, 198000m), (lateAfter.Status, lateAfter.PaidAmount));
                var lateRefund = await db.RefundRequests.AsNoTracking().SingleAsync(x => x.BookingId == late.Id, ct);
                Assert.Equal((RefundStatus.Pending, 138000m, (int?)null), (lateRefund.Status, lateRefund.Amount, lateRefund.PaymentId));
                Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Operation == "PrintInvoice" &&
                    x.EntityId == early.Id.ToString(CultureInfo.InvariantCulture), ct));
                Assert.False(await db.FixedSchedules.Where(x => x.Id == fixedSchedule.Id).Select(x => x.IsActive).SingleAsync(ct));
                var fixedChildAfter = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == fixedChild.Id, ct);
                Assert.Equal((BookingStatus.Cancelled, 198000m, "Hủy riêng trước khi ngừng lịch"),
                    (fixedChildAfter.Status, fixedChildAfter.PaidAmount, fixedChildAfter.CancelReason));
                Assert.Equal(198000m, await db.RefundRequests.Where(x => x.BookingId == fixedChild.Id).Select(x => x.Amount).SingleAsync(ct));
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
        }
        finally
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync(CancellationToken.None);
            if (smsSink is not null) File.Delete(smsSink);
            try
            {
                await Task.WhenAll(webOutput, webErrors);
                var loaded = (await webOutput).Split('\n').Select(x => x.Trim())
                    .Where(x => x.StartsWith("Loaded .NET runtime", StringComparison.Ordinal) ||
                                x.StartsWith("Loaded ASP.NET Core assembly", StringComparison.Ordinal)).ToArray();
                Assert.Contains("Loaded .NET runtime 8.0.34.", loaded);
                Assert.Contains("Loaded ASP.NET Core assembly Microsoft.AspNetCore.SignalR.Common 8.0.34.", loaded);
                foreach (var line in loaded) output.WriteLine("Kestrel " + line);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            if (Directory.Exists(keyPath) && Path.GetDirectoryName(Path.GetFullPath(keyPath)) == outputPath)
                Directory.Delete(keyPath, recursive: true);
        }
    }

    private static async Task<Booking> AddBrowserCancellationAsync(AppDbContext db, ScheduleSeed seed, DateTime start, DateTime now,
        int freeCancellationHours)
    {
        var booking = NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            start, start.AddHours(1), BookingStatus.Confirmed);
        booking.CreatedAt = now.Date.AddDays(-2);
        booking.OriginalAmount = booking.FinalAmount = 198000;
        booking.DepositAmount = 60000;
        booking.DiscountPercent = 0;
        booking.FreeCancelHoursSnapshot = freeCancellationHours;
        booking.PaidAmount = 198000;
        booking.ContactName = "Khách thử nghiệm <script>window.invalid = true</script>";
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        foreach (var offset in new[] { 0, 30 })
        {
            db.BookingPriceDetails.Add(new BookingPriceDetail
            {
                BookingId = booking.Id, StartTime = start.AddMinutes(offset), EndTime = start.AddMinutes(offset + 30),
                Revision = 1, IsCurrent = true, PricePerHour = 198000, Amount = 99000
            });
        }
        db.Payments.Add(new Payment
        {
            BookingId = booking.Id, Amount = 198000, PaymentType = PaymentType.Final, PaymentMethod = PaymentMethod.Cash,
            PaymentTime = booking.CreatedAt, CreatedByUserId = booking.CreatedByUserId
        });
        await db.SaveChangesAsync();
        return booking;
    }

    private static async Task<int> AddBrowserRefundHistoryAsync(AppDbContext db, Booking booking, Customer customer)
    {
        var settled = booking.CompletedAt!.Value.AddMinutes(1);
        var actor = booking.CreatedByUserId;
        var payment = new Payment
        {
            BookingId = booking.Id, Amount = 10_000, PaymentType = PaymentType.Refund, PaymentMethod = PaymentMethod.Cash,
            PaymentTime = settled, CreatedByUserId = actor, ReferenceCode = "browser-fixture-refund"
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        db.RefundRequests.Add(new RefundRequest
        {
            BookingId = booking.Id, PaymentId = payment.Id, Amount = payment.Amount, Status = RefundStatus.Completed,
            Reason = "Browser historical fixture", RequestedAt = settled, RequestedByUserId = actor,
            ApprovedAt = settled, ApprovedByUserId = actor, ResolvedAt = settled, ResolvedByUserId = actor,
            SettledAt = settled, RefundMethod = PaymentMethod.Cash, ReferenceCode = payment.ReferenceCode
        });
        db.PointTransactions.AddRange(new PointTransaction
        {
            CustomerId = customer.Id, BookingId = booking.Id, Kind = PointTransactionKind.Award, Points = 9,
            CreatedAt = booking.CompletedAt.Value, CreatedByUserId = actor, Reason = "Browser historical fixture",
            AdjustmentKey = FormattableString.Invariant($"Award:{booking.Id}")
        }, new PointTransaction
        {
            CustomerId = customer.Id, BookingId = booking.Id, Kind = PointTransactionKind.Adjustment, Points = -1,
            CreatedAt = settled, CreatedByUserId = actor, Reason = "Browser historical fixture",
            AdjustmentKey = FormattableString.Invariant($"Browser:Refund:{payment.Id}")
        });
        booking.PaidAmount -= payment.Amount;
        customer.TotalPoints += 8;
        return payment.Id;
    }
}
