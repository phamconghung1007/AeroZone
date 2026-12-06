using System.Net;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task AuditUiFiltersPagesAndRedactsBigintDetails() => WithScheduleAsync(async (db, host, seed, probe) =>
    {
        const string route = "/manage/audit-logs";
        using var admin = NewClient(host);
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        using var customer = NewClient(host);
        using var guest = NewClient(host);
        await SignInAsync(admin, "admin");
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(manager, "manager1");
        await SignInAsync(customer, "customer1");
        foreach (var actor in new[] { staff, manager, customer })
        {
            using var blocked = await actor.GetAsync(route);
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        }
        using var unsigned = await guest.GetAsync(route);
        Assert.Equal(HttpStatusCode.Redirect, unsigned.StatusCode);

        var date = new DateTime(2026, 12, 4);
        db.AuditLogs.AddRange(Enumerable.Range(0, 21).Select(index => new AuditLog
        {
            Username = "Hệ thống", ActorRole = "System", ActorBranchId = seed.BranchId, Action = "Fixture.Audit",
            Outcome = AuditOutcome.Succeeded, EntityType = "Fixture", EntityId = index.ToString(), CreatedAt = date,
            CorrelationId = Guid.NewGuid().ToString("N")
        }));
        db.AuditLogs.Add(new AuditLog
        {
            Username = "Hệ thống", ActorRole = "System", ActorBranchId = seed.BranchId, Action = "Fixture.Audit",
            Outcome = AuditOutcome.Succeeded, EntityType = "Fixture", EntityId = "excluded-next-day", CreatedAt = date.AddDays(1),
            CorrelationId = Guid.NewGuid().ToString("N")
        });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            SET IDENTITY_INSERT dbo.AuditLogs ON;
            INSERT dbo.AuditLogs(Id, Username, ActorRole, Action, EntityType, EntityId, Outcome, OldValues, NewValues, CorrelationId, CreatedAt)
            VALUES(9007199254740993, N'Hệ thống', 'System', 'Fixture.Detail', 'Fixture', '<img src=x onerror=alert(1)>', 'Succeeded',
                N'{{"Status":"123456789","CodeHash":"private-canary-otp","SecurityStamp":"private-canary-stamp","Password":"private-canary-password","PasswordHash":"private-canary-password-hash","Otp":"private-canary-code","Hmac":"private-canary-hmac"}}',
                N'{{"Status":"Cancelled","Phone":"private-canary-phone","RequestKey":"private-canary-key","AccessToken":"private-canary-access","RefreshToken":"private-canary-refresh","BankAccount":"private-canary-bank-account","BankPayload":"private-canary-bank-payload","Session":"private-canary-session","LookupProof":"private-canary-proof","RequestHash":"private-canary-request-hash"}}',
                'auditfixturecorrelation', '2026-12-04T00:00:00');
            SET IDENTITY_INSERT dbo.AuditLogs OFF;
            """);
        var count = await db.AuditLogs.CountAsync();
        var filter = $"?from=2026-12-04&through=2026-12-04&action=Fixture.Audit&actorRole=System&branchId={seed.BranchId}&outcome=Succeeded";
        probe.Reset();
        using var first = await admin.GetAsync(route + filter);
        first.EnsureSuccessStatusCode();
        Assert.Equal(4, probe.Commands);
        Assert.True(first.Headers.CacheControl?.NoStore);
        var firstHtml = await first.Content.ReadAsStringAsync();
        Assert.Contains("Trang 1 / 2", firstHtml);
        var ids = await db.AuditLogs.Where(x => x.Action == "Fixture.Audit" && x.CreatedAt == date)
            .OrderByDescending(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.Contains($"{route}/{ids[0]}", firstHtml);
        Assert.DoesNotContain($"{route}/{ids[^1]}\"", firstHtml);
        var secondHtml = await admin.GetStringAsync(route + filter + "&page=2");
        Assert.Contains($"{route}/{ids[^1]}\"", secondHtml);
        probe.Reset();
        using var detail = await admin.GetAsync(route + "/9007199254740993");
        Assert.Equal(3, probe.Commands);
        Assert.True(detail.Headers.CacheControl?.NoStore);
        var html = await detail.Content.ReadAsStringAsync();
        Assert.Contains("9007199254740993", html);
        Assert.Contains("&lt;img", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.DoesNotContain("private-canary-", html);
        Assert.DoesNotContain("123456789", html);
        Assert.Contains("Cancelled", html);
        output.WriteLine("audit list SQL commands=4; audit detail SQL commands=3; counts include current-session and service authorization");
        Assert.Equal(count, await db.AuditLogs.CountAsync());
        using var range = await admin.GetAsync(route + "?from=2026-12-05&through=2026-12-04");
        Assert.Equal(HttpStatusCode.BadRequest, range.StatusCode);

        await db.Users.Where(x => x.Username == "admin").ExecuteUpdateAsync(set => set.SetProperty(x => x.SecurityStamp, new string('F', 64)));
        using var stale = await admin.GetAsync(route);
        Assert.Equal(HttpStatusCode.Redirect, stale.StatusCode);
    });
}
