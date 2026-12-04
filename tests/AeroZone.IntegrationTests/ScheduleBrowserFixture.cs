using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AeroZone.Domain;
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
        if (Environment.GetEnvironmentVariable("AEROZONE_SCHEDULE_BROWSER") != "1")
            return;

        // The AZ-014 snapshot test changed the live profile before reaching this optional fixture.
        var customer = await db.Customers.FindAsync(seed.Opening.CustomerId);
        Assert.NotNull(customer);
        customer.FullName = "Nguyễn Văn An";
        customer.PhoneNumber = "0900000001";
        var day = Day.AddDays(5);
        db.Bookings.AddRange(NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            day.AddHours(8), day.AddHours(9), BookingStatus.Confirmed), NewBooking(seed.Opening.CourtId,
            seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value, day.AddHours(11), day.AddHours(12), BookingStatus.Confirmed));
        var checkIn = seed.Closing;
        checkIn.NoShowGraceMinutesSnapshot = 120;
        await db.SaveChangesAsync();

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
        var outputPath = Path.Combine(root, "artifacts", "az016-browser");
        Directory.CreateDirectory(outputPath);

        // The independent Kestrel process uses the same trusted localhost certificate and isolated
        // SQL fixture. Credentials stay in its process environment and are never command arguments.
        var web = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = content, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        web.ArgumentList.Add(Path.Combine(content, "bin", "Release", "net8.0", "AeroZone.Web.dll"));
        web.Environment["ASPNETCORE_URLS"] = origin;
        web.Environment["Authentication__PublicOrigin"] = origin;
        web.Environment["Authentication__Google__Enabled"] = "false";
        web.Environment["Otp__Enabled"] = "false";
        web.Environment["ConnectionStrings__Default"] = connection;
        web.Environment["ASPNETCORE_Kestrel__Certificates__Default__Path"] = Path.Combine(tls, "localhost.pfx");
        web.Environment["ASPNETCORE_Kestrel__Certificates__Default__Password"] =
            await File.ReadAllTextAsync(Path.Combine(tls, "pfx-password"));
        var keyPath = Path.Combine(outputPath, $"keys-{Guid.NewGuid():N}");
        // The Development key directory keeps fixture keys away from both developer and test-host keys.
        web.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        web.Environment["DOTNET_ENVIRONMENT"] = "Development";
        web.Environment["Authentication__DevelopmentKeyDirectory"] = keyPath;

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
            browser.ArgumentList.Add(Path.Combine(root, "tests", "schedule-browser.mjs"));
            browser.Environment["AEROZONE_BROWSER_ORIGIN"] = origin;
            browser.Environment["AEROZONE_BROWSER_WORKSPACE"] = outputPath;
            browser.Environment["AEROZONE_BROWSER_FIXTURE_PASSWORD"] = FixturePassword;
            browser.Environment["AEROZONE_BROWSER_BRANCH"] = seed.BranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FOREIGN_BRANCH"] = seed.ForeignBranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_FOREIGN_BOOKING"] = seed.ForeignBooking.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CUSTOMER"] = seed.Opening.CustomerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_EMPTY_BRANCH"] = seed.EmptyBranchId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            browser.Environment["AEROZONE_BROWSER_CHECKIN_CODE"] = checkIn.BookingCode;
            browser.Environment["AEROZONE_BROWSER_CHECKIN_DATE"] = checkIn.StartTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            using var process = Process.Start(browser)!;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            try
            {
                await process.WaitForExitAsync(ct);
                output.WriteLine(await stdout);
                Assert.True(process.ExitCode == 0, await stderr);
                var committed = await db.Bookings.AsNoTracking()
                    .SingleAsync(booking => booking.BookingCode == "BK20261209-001", ct);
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
            try { await Task.WhenAll(webOutput, webErrors); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            if (Directory.Exists(keyPath) && Path.GetDirectoryName(Path.GetFullPath(keyPath)) == outputPath)
                Directory.Delete(keyPath, recursive: true);
        }
    }
}
