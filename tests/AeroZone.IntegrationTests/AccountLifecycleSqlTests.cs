using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class AccountLifecycleSqlTests(SqlServerFixture fixture)
{
    private const string Password = "Lifecycle9Password";

    [Fact]
    public Task OtpCleanupDuringProviderCallbackPreservesIssuedCodeAndQuota() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var maintenanceConnection = await fixture.CreateOtpMaintenanceConnectionAsync(db);
        var maintenance = new OtpMaintenance(new PooledDbContextFactory<AppDbContext>(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(maintenanceConnection).Options), services.GetRequiredService<IClock>());
        var scope = Scope("activecleanup@example.invalid");
        Assert.True((await otp.SendAsync(scope, default)).IsSuccess);
        var original = inbox.LastCode;
        clock.Advance(30);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<DeliveryStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        inbox.Deliver = _ => { entered.TrySetResult(); return release.Task; };
        var sending = otp.SendAsync(scope, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            clock.Advance(19);
            Assert.Equal((0, 0), await maintenance.RunAsync(default));
            clock.Advance(1);
            var reservation = await db.VerificationChallenges.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
            await using var held = await db.Database.BeginTransactionAsync();
            await SqlAuthenticationService.LockAsync(db, SqlVerificationService.Keys(reservation.Destination, reservation.Channel,
                reservation.Purpose, reservation.FlowHash, reservation.UserId), default);
            var cleaning = maintenance.RunAsync(default);
            release.TrySetResult(DeliveryStatus.Accepted);
            try
            {
                await WaitForOtpMaintenanceLocksAsync(db);
            }
            finally { await held.RollbackAsync(); }
            var counts = await cleaning;
            Assert.InRange(counts.Closed, 0, 1);
            Assert.Equal(0, counts.Deleted);
        }
        finally { release.TrySetResult(DeliveryStatus.Accepted); }
        Assert.False((await sending).IsSuccess);
        var rows = await db.VerificationChallenges.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Null(rows[0].InvalidatedAt);
        Assert.Null(rows[1].SentAt);
        Assert.NotNull(rows[1].InvalidatedAt);
        Assert.False((await otp.SendAsync(scope, default)).IsSuccess);
        Assert.Equal(2, await db.VerificationChallenges.CountAsync());
        Assert.True((await SignUp(accounts, scope, original)).IsSuccess);
        Assert.Equal((0, 0), await maintenance.RunAsync(default));
        Assert.NotNull(await db.VerificationChallenges.Where(x => x.Id == rows[0].Id).Select(x => x.ConsumedAt).SingleAsync());
    });

    [Fact]
    public Task OtpCleanupSerializesWithResendAndConsumeOnSqlLocks() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var connection = await fixture.CreateOtpMaintenanceConnectionAsync(db);
        var appClock = services.GetRequiredService<IClock>();
        var maintenance = new OtpMaintenance(new PooledDbContextFactory<AppDbContext>(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connection).Options), appClock);
        foreach (var resend in new[] { true, false })
        {
            var scope = Scope(resend ? "cleanupresend@example.invalid" : "cleanupconsume@example.invalid");
            Assert.True((await otp.SendAsync(scope, default)).IsSuccess);
            var code = inbox.LastCode;
            var old = new VerificationChallenge
            {
                Destination = scope.Destination, Channel = scope.Channel, Purpose = scope.Purpose,
                FlowHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), OperationHash = new string('B', 64),
                CodeHash = new string('C', 64), KeyVersion = "test", CreatedAt = appClock.Now.DateTime.AddDays(-3),
                InvalidatedAt = appClock.Now.DateTime.AddDays(-2)
            };
            db.VerificationChallenges.Add(old);
            await db.SaveChangesAsync();
            clock.Advance(30);
            await using var hold = await db.Database.BeginTransactionAsync();
            await SqlAuthenticationService.LockAsync(db, SqlVerificationService.Keys(old.Destination, old.Channel, old.Purpose, old.FlowHash, null), default);
            var purge = maintenance.RunAsync(default);
            var operation = VerifyOrResendAsync();
            try { await WaitForOtpMaintenanceLocksAsync(db); }
            finally { await hold.RollbackAsync(); }
            Assert.Equal((0, 1), await purge);
            Assert.True(await operation);
            Assert.False(await db.VerificationChallenges.AsNoTracking().AnyAsync(x => x.Id == old.Id));
            var recent = await db.VerificationChallenges.AsNoTracking().Where(x => x.Destination == scope.Destination).ToArrayAsync();
            if (resend)
            {
                Assert.Equal(2, recent.Length);
                Assert.Single(recent, x => x.SentAt != null && x.InvalidatedAt == null);
            }
            else Assert.NotNull(Assert.Single(recent).ConsumedAt);

            async Task<bool> VerifyOrResendAsync() => resend ? (await otp.SendAsync(scope, default)).IsSuccess :
                (await SignUp(accounts, scope, code)).IsSuccess;
        }
    });

    private static async Task WaitForOtpMaintenanceLocksAsync(AppDbContext db)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var diagnostic = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(db.Database.GetConnectionString()).Options);
        while (await diagnostic.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.dm_tran_locks
            WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_status = 'WAIT'
            """).SingleAsync(deadline.Token) < 2)
            await Task.Delay(30, deadline.Token);
    }

    [Fact]
    public Task SendResendExpiryBindingAndAttemptBoundaries() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var scope = Scope("resend@example.invalid");
        Assert.True((await otp.SendAsync(scope, default)).IsSuccess);
        var original = inbox.LastCode;
        Assert.Matches("^[0-9]{6}$", original);
        var first = await db.VerificationChallenges.AsNoTracking().SingleAsync();
        Assert.Equal(first.SentAt!.Value.AddMinutes(15), first.ExpiresAt);
        Assert.NotEqual(original, first.CodeHash);
        clock.Advance(29);
        Assert.False((await otp.SendAsync(scope, default)).IsSuccess);
        clock.Advance(1);
        inbox.Outcome = DeliveryStatus.Rejected;
        Assert.False((await otp.SendAsync(scope, default)).IsSuccess);
        var rejected = await db.VerificationChallenges.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, rejected.Length);
        Assert.Null(rejected[0].InvalidatedAt);
        Assert.Equal(first.ExpiresAt, rejected[0].ExpiresAt);
        Assert.NotNull(rejected[1].InvalidatedAt);
        Assert.Null(rejected[1].SentAt);
        Assert.False((await otp.SendAsync(scope, default)).IsSuccess);
        clock.Advance(30);
        inbox.Outcome = DeliveryStatus.Accepted;
        Assert.True((await otp.SendAsync(scope, default)).IsSuccess);
        var code = inbox.LastCode;
        Assert.True(original != code);
        Assert.NotNull((await db.VerificationChallenges.AsNoTracking().FirstAsync(x => x.Id == first.Id)).InvalidatedAt);
        foreach (var changed in new[]
        {
            scope with { Operation = Nonce() }, scope with { Flow = Nonce() },
            scope with { Destination = "different@example.invalid" }, scope with { Channel = VerificationChannel.Sms },
            scope with { Purpose = VerificationPurpose.ResetPassword }
        })
            Assert.False((await SignUp(accounts, changed, code)).IsSuccess);
        var valid = await db.VerificationChallenges.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(0, valid.FailedAttempts);
        var invalid = original;
        var attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SignUp(accounts, scope, invalid)));
        Assert.All(attempts, result => Assert.Equal("OTP_INVALID", result.Error?.Code));
        var terminal = await db.VerificationChallenges.AsNoTracking().SingleAsync(x => x.Id == valid.Id);
        Assert.Equal(5, terminal.FailedAttempts);
        Assert.NotNull(terminal.InvalidatedAt);
        Assert.False((await SignUp(accounts, scope, code)).IsSuccess);

        clock.Advance(30);
        Assert.True((await otp.SendAsync(scope, default)).IsSuccess);
        code = inbox.LastCode;
        clock.Advance(900);
        Assert.False((await SignUp(accounts, scope, code)).IsSuccess);
        var boundary = await db.VerificationChallenges.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
        Assert.Null(boundary.ConsumedAt);
        Assert.Equal(0, boundary.FailedAttempts);
    });

    [Fact]
    public Task ReservationQuotaIncludesTimeoutAndCannotBeBypassedWithNewFlows() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        const string address = "quota@example.invalid";
        var first = Scope(address);
        var pending = new TaskCompletionSource<DeliveryStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inbox.Deliver = _ => { providerStarted.TrySetResult(); return pending.Task; };
        var reservation = otp.SendAsync(first, default);
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var during = await db.VerificationChallenges.AsNoTracking().SingleAsync();
        Assert.Null(during.SentAt);
        Assert.False((await otp.SendAsync(Scope(address), default)).IsSuccess);
        Assert.False((await reservation).IsSuccess);
        pending.SetResult(DeliveryStatus.Accepted);
        var closed = await db.VerificationChallenges.AsNoTracking().SingleAsync();
        Assert.NotNull(closed.InvalidatedAt);
        Assert.Null(closed.SentAt);
        inbox.Deliver = null;
        inbox.Outcome = DeliveryStatus.Uncertain;
        for (var index = 1; index < 5; index++)
        {
            clock.Advance(30);
            Assert.False((await otp.SendAsync(Scope(address), default)).IsSuccess);
        }
        clock.Advance(30);
        Assert.False((await otp.SendAsync(Scope(address), default)).IsSuccess);
        Assert.Equal(5, await db.VerificationChallenges.CountAsync());
        clock.Advance(3600 - 150);
        inbox.Outcome = DeliveryStatus.Accepted;
        Assert.True((await otp.SendAsync(first, default)).IsSuccess);
    });

    [Fact]
    public Task FailedVerificationBudgetSurvivesNewFlowsAndConcurrentRequests() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var first = Scope("verify-budget@example.invalid");
        var replacement = Scope(first.Destination);
        var fresh = Scope(first.Destination);
        var wrongCodes = new List<(VerificationScope Scope, string Code)>();
        foreach (var challenge in new[] { first, replacement, fresh })
        {
            Assert.True((await otp.SendAsync(challenge, default)).IsSuccess);
            var wrong = inbox.LastCode == "000000" ? "000001" : "000000";
            if (challenge != fresh)
                wrongCodes.AddRange(Enumerable.Repeat((challenge, wrong), 5));
            clock.Advance(30);
        }
        var guesses = await Task.WhenAll(wrongCodes.Select(x => Task.Run(() => SignUp(accounts, x.Scope, x.Code))));
        Assert.All(guesses, result => Assert.Equal("OTP_INVALID", result.Error?.Code));
        Assert.Equal(10, await db.VerificationChallenges.SumAsync(x => (int)x.FailedAttempts));
        Assert.Equal("OTP_INVALID", (await SignUp(accounts, fresh, inbox.LastCode)).Error?.Code);
        Assert.False(await db.Customers.AnyAsync(x => x.Email == first.Destination));

        clock.Advance(3600);
        var next = Scope(first.Destination);
        Assert.True((await otp.SendAsync(next, default)).IsSuccess);
        Assert.True((await SignUp(accounts, next, inbox.LastCode)).IsSuccess);
    });

    [Fact]
    public Task SingleConsumeRegistrationAndConflictRollbackUseRuntimePermissions() => RunAsync(async (db, _, services, clock, inbox) =>
    {
        var otp = services.GetRequiredService<IVerificationService>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var email = Scope("outside@gmail-test.invalid");
        Assert.True((await otp.SendAsync(email, default)).IsSuccess);
        var emailCode = inbox.LastCode;
        clock.Advance(30);
        var competing = Scope(email.Destination);
        Assert.True((await otp.SendAsync(competing, default)).IsSuccess);
        var competingCode = inbox.LastCode;
        var results = await Task.WhenAll(Task.Run(() => SignUp(accounts, email, emailCode)),
            Task.Run(() => SignUp(accounts, email, emailCode)), Task.Run(() => SignUp(accounts, competing, competingCode)));
        var success = Assert.Single(results, result => result.IsSuccess);
        var profiles = await db.Customers.AsNoTracking().Where(x => x.Email == email.Destination).ToArrayAsync();
        var customer = Assert.Single(profiles);
        Assert.Equal(success.Data, customer.UserId);
        Assert.NotNull(customer.EmailVerifiedAt);
        Assert.Null(customer.PhoneNumber);
        Assert.Equal(0, customer.TotalPoints);
        Assert.Equal("Đồng", (await db.MembershipTiers.FindAsync(customer.MembershipTierId))!.Name);
        Assert.False(await db.PointTransactions.AnyAsync(x => x.CustomerId == customer.Id));
        Assert.Equal(1, await db.VerificationChallenges.CountAsync(x => x.ConsumedAt != null));

        var counter = new Customer
        {
            FullName = "Counter fixture", MembershipTierId = customer.MembershipTierId, PhoneNumber = "0900099900",
            IsActive = true, CreatedAt = customer.CreatedAt
        };
        db.Customers.Add(counter);
        await db.SaveChangesAsync();
        var blocked = Scope(counter.PhoneNumber);
        Assert.True((await otp.SendAsync(blocked, default)).IsSuccess);
        Assert.Equal("ACCOUNT_DENIED", (await SignUp(accounts, blocked, inbox.LastCode)).Error?.Code);
        Assert.Null((await db.VerificationChallenges.AsNoTracking().SingleAsync(x => x.Destination == blocked.Destination)).ConsumedAt);
        var phone = Scope("+84900099901");
        Assert.True((await otp.SendAsync(phone, default)).IsSuccess);
        var registered = await SignUp(accounts, phone, inbox.LastCode);
        Assert.True(registered.IsSuccess, registered.Error?.Code);
        var phoneProfile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == registered.Data);
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Id == registered.Data);
        Assert.Equal("0900099901", phoneProfile.PhoneNumber);
        Assert.Null(phoneProfile.Email);
        Assert.Equal(Role.Customer, user.Role);
        Assert.Null(user.BranchId);
        Assert.StartsWith("customer_", user.Username);
        Assert.StartsWith("$2a$12$", user.PasswordHash);

        var legacy = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        legacy.Username = "+84900099922";
        await db.SaveChangesAsync();
        var collision = Scope("0900099922");
        Assert.True((await otp.SendAsync(collision, default)).IsSuccess);
        Assert.Equal("ACCOUNT_DENIED", (await SignUp(accounts, collision, inbox.LastCode)).Error?.Code);
        Assert.False(await db.Customers.AnyAsync(x => x.PhoneNumber == collision.Destination));
    });

    [Fact]
    public Task RecoveryUsesVerifiedCustomerContactAndRotatesSessions() => RunAsync(async (db, host, services, _, inbox) =>
    {
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var authentication = services.GetRequiredService<IAccountAuthentication>();
        var otp = services.GetRequiredService<IVerificationService>();
        var prior = await authentication.LoginAsync("customer1", FixturePassword, Guid.NewGuid(), default);
        Assert.True(prior.IsSuccess);
        using var browser = NewClient(host);
        using var other = NewClient(host);
        const string path = "/account/recovery";
        using var unknown = await PostAsync(other, path + "/send", await TokenAsync(other, path),
            [new("Destination", "nobody@example.invalid")]);
        using var eligible = await PostAsync(browser, path + "/send", await TokenAsync(browser, path),
            [new("Destination", "customer1@example.invalid")]);
        Assert.Equal(path, RedirectPath(unknown));
        Assert.Equal(path, RedirectPath(eligible));
        var invalidPage = await other.GetStringAsync(path);
        var validPage = await browser.GetStringAsync(path);
        Assert.Contains("data-expires", validPage);
        Assert.Contains("data-expires", invalidPage);
        Assert.DoesNotContain("customer1@example.invalid", validPage);
        Assert.True(!validPage.Contains(inbox.LastCode, StringComparison.Ordinal));
        var code = inbox.LastCode;
        var fields = new KeyValuePair<string, string>[] { new("Password", Password), new("Confirmation", Password), new("Code", code) };
        using var unknownFinish = await PostAsync(other, path, await TokenAsync(other, path), fields);
        Assert.Equal(HttpStatusCode.OK, unknownFinish.StatusCode);
        using var wrong = await PostAsync(browser, path, await TokenAsync(browser, path),
            fields.Select(x => x.Key == "Code" ? new("Code", code == "000000" ? "000001" : "000000") : x));
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        using var reset = await PostAsync(browser, path, await TokenAsync(browser, path), fields);
        Assert.Equal("/account/login", RedirectPath(reset));
        var current = await authentication.FindSessionAsync(prior.Data!.Identity.Id, default);
        Assert.NotEqual(prior.Data.SecurityStamp, current!.SecurityStamp);
        Assert.True((await authentication.LoginAsync("customer1", Password, Guid.NewGuid(), default)).IsSuccess);
        using var replay = await PostAsync(browser, path, await TokenAsync(browser, path), fields);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        var phone = Scope("0900000002", VerificationPurpose.ResetPassword);
        var owner = await accounts.FindRecoveryOwnerAsync(phone, default);
        Assert.NotNull(owner);
        phone = phone with { UserId = owner.Id, OwnerStamp = owner.SecurityStamp };
        Assert.True((await otp.SendAsync(phone, default)).IsSuccess);
        var phoneCode = inbox.LastCode;
        Assert.False((await accounts.ResetAsync(owner with { Id = owner.Id + 1 }, phone, phoneCode,
            Password, Password, Guid.NewGuid(), default)).IsSuccess);
        var racingLogin = Task.Run(() => authentication.LoginAsync("customer2", FixturePassword, Guid.NewGuid(), default));
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => accounts.ResetAsync(owner, phone, phoneCode, Password, Password, Guid.NewGuid(), default))));
        Assert.Single(concurrent, result => result.IsSuccess);
        var authenticatedBeforeReset = await racingLogin;
        var currentPhoneOwner = await authentication.FindSessionAsync(owner.Id, default);
        Assert.NotEqual(owner.SecurityStamp, currentPhoneOwner!.SecurityStamp);
        if (authenticatedBeforeReset.IsSuccess)
            Assert.NotEqual(currentPhoneOwner.SecurityStamp, authenticatedBeforeReset.Data!.SecurityStamp);
        Assert.False((await authentication.LoginAsync("customer2", FixturePassword, Guid.NewGuid(), default)).IsSuccess);
        var ineligible = await db.Customers.SingleAsync(x => x.PhoneNumber == "0900000003");
        ineligible.PhoneVerifiedAt = null;
        await db.SaveChangesAsync();
        Assert.Null(await accounts.FindRecoveryOwnerAsync(Scope("0900000003", VerificationPurpose.ResetPassword), default));
        Assert.Null(await accounts.FindRecoveryOwnerAsync(Scope("admin@example.invalid", VerificationPurpose.ResetPassword), default));
    });

    [Fact]
    public Task RequiredPasswordChangeAndContactVerificationEnforceOwnerAndStamp() => RunAsync(async (db, host, services, _, inbox) =>
    {
        var staff = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        staff.MustChangePassword = true;
        await db.SaveChangesAsync();
        using var browser = NewClient(host);
        using var sibling = NewClient(host);
        foreach (var client in new[] { browser, sibling })
        {
            using var login = await PostAsync(client, "/account/login", await TokenAsync(client),
                [new("Identifier", staff.Username), new("Password", FixturePassword)]);
            Assert.Equal("/account/password-required", RedirectPath(login));
        }
        using var blocked = await browser.GetAsync("/ops/schedule");
        Assert.Equal("/account/password-required", RedirectPath(blocked));
        using var form = await browser.GetAsync("/account/password-required");
        Assert.True(form.IsSuccessStatusCode);
        Assert.True(form.Headers.CacheControl!.NoStore);
        using var changed = await PostAsync(browser, "/account/password", await TokenAsync(browser, "/account/password-required"),
            [new("CurrentPassword", FixturePassword), new("Password", Password), new("Confirmation", Password)]);
        Assert.Equal("/account/login", RedirectPath(changed));
        using var old = await sibling.GetAsync("/account/password");
        Assert.StartsWith("/account/login", RedirectPath(old));
        using var signedIn = await PostAsync(browser, "/account/login", await TokenAsync(browser),
            [new("Identifier", staff.Username), new("Password", Password)]);
        Assert.Equal("/ops/schedule", RedirectPath(signedIn));
        using var denied = await browser.GetAsync("/account/methods");
        Assert.Equal("/error/403", RedirectPath(denied));

        var authentication = services.GetRequiredService<IAccountAuthentication>();
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var customer = await authentication.LoginAsync("customer1", FixturePassword, Guid.NewGuid(), default);
        var owner = new AccountOwner(customer.Data!.Identity.Id, customer.Data.SecurityStamp);
        var phone = Scope("0900099966", VerificationPurpose.ChangePhone) with { UserId = owner.Id, OwnerStamp = owner.SecurityStamp };
        Assert.False((await accounts.SendContactAsync(owner, phone, "wrong", null, default)).IsSuccess);
        Assert.True((await accounts.SendContactAsync(owner, phone, FixturePassword, null, default)).IsSuccess);
        var before = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
        Assert.NotEqual(phone.Destination, before.PhoneNumber);
        Assert.False((await accounts.ChangeContactAsync(owner with { Id = owner.Id + 1 }, phone, FixturePassword,
            null, inbox.LastCode, Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await accounts.ChangeContactAsync(owner, phone, FixturePassword,
            null, inbox.LastCode, Guid.NewGuid(), default)).IsSuccess);
        var after = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
        Assert.Equal(phone.Destination, after.PhoneNumber);
        Assert.NotNull(after.PhoneVerifiedAt);
        Assert.Equal(before.Email, after.Email);
        Assert.False(await accounts.ReauthenticateAsync(owner, FixturePassword, default));
    });

    [Fact]
    public Task GoogleBindingIsUniqueAndUnlinkRequiresUsableLocalMethod() => RunAsync(async (db, _, services, _, inbox) =>
    {
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var auth = services.GetRequiredService<IAccountAuthentication>();
        var googleOnly = new GoogleRegistration("ProviderOnly", "fixture@gmail.com");
        var googleThirdParty = new GoogleRegistration("ThirdParty", null);
        Assert.False((await accounts.RegisterAsync("Fixture", "", "", null, "", googleThirdParty, Guid.NewGuid(), default)).IsSuccess);
        var registration = await accounts.RegisterAsync("Google fixture", "", "", null, "", googleOnly, Guid.NewGuid(), default);
        Assert.True(registration.IsSuccess, registration.Error?.Code);
        var login = await auth.LoginWithGoogleAsync(googleOnly.Subject, Guid.NewGuid(), default);
        Assert.Equal(registration.Data, login.Data!.Identity.Id);
        var googleOwner = new AccountOwner(login.Data.Identity.Id, login.Data.SecurityStamp);
        Assert.False((await accounts.ChangeGoogleAsync(googleOwner, GoogleAccountOperation.Unlink, googleOnly.Subject,
            Guid.NewGuid(), default)).IsSuccess);
        Assert.False((await accounts.ChangePasswordAsync(googleOwner, "", Password, Password, googleThirdParty.Subject,
            Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await accounts.ChangePasswordAsync(googleOwner, "", Password, Password, googleOnly.Subject,
            Guid.NewGuid(), default)).IsSuccess);
        var refreshed = await auth.FindSessionAsync(googleOwner.Id, default);
        Assert.NotEqual(googleOwner.SecurityStamp, refreshed!.SecurityStamp);
        Assert.True((await accounts.ChangeGoogleAsync(googleOwner with { SecurityStamp = refreshed.SecurityStamp },
            GoogleAccountOperation.Unlink, googleOnly.Subject, Guid.NewGuid(), default)).IsSuccess);
        Assert.False(await accounts.HasGoogleOwnerAsync(googleOnly.Subject, default));

        var candidates = await Task.WhenAll(new[] { "customer1", "customer2" }.Select(async name =>
        {
            var session = (await auth.LoginAsync(name, FixturePassword, Guid.NewGuid(), default)).Data!;
            return new AccountOwner(session.Identity.Id, session.SecurityStamp);
        }));
        var linked = await Task.WhenAll(candidates.Select(owner => accounts.ChangeGoogleAsync(owner, GoogleAccountOperation.Link,
            "SingleOwner", Guid.NewGuid(), default)));
        Assert.Single(linked, result => result.IsSuccess);
        var row = await db.ExternalLogins.AsNoTracking().SingleAsync();
        var oldOwner = candidates.Single(x => x.Id == row.UserId);
        Assert.False((await accounts.ChangeGoogleAsync(oldOwner, GoogleAccountOperation.Unlink, row.ProviderSubject,
            Guid.NewGuid(), default)).IsSuccess);

        var phone = Scope("0900099984");
        Assert.True((await services.GetRequiredService<IVerificationService>().SendAsync(phone, default)).IsSuccess);
        var thirdParty = await accounts.RegisterAsync("Third-party fixture", "", "", phone, inbox.LastCode,
            googleThirdParty, Guid.NewGuid(), default);
        Assert.True(thirdParty.IsSuccess, thirdParty.Error?.Code);
        var thirdPartyProfile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == thirdParty.Data);
        Assert.Null(thirdPartyProfile.Email);
        Assert.NotNull(thirdPartyProfile.PhoneVerifiedAt);
        Assert.True(await accounts.HasGoogleOwnerAsync(googleThirdParty.Subject, default, thirdParty.Data));
    });

    [Fact]
    public Task MvcRegistrationPersistsOnlyVerifiedContactAndRejectsCrossBrowserProof() => RunAsync(async (db, host, _, _, inbox) =>
    {
        const string path = "/account/register";
        const string email = "mvc-fixture@example.invalid";
        using var browser = NewClient(host);
        using var outsider = NewClient(host);
        using var sent = await PostAsync(browser, path + "/send", await TokenAsync(browser, path),
            [new("Destination", email)]);
        Assert.Equal(path, RedirectPath(sent));
        var flowCookie = Assert.Single(sent.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("__Host-aerozone-register=", StringComparison.Ordinal));
        Assert.Contains("secure", flowCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", flowCookie, StringComparison.OrdinalIgnoreCase);
        var code = inbox.LastCode;
        var html = await browser.GetStringAsync(path);
        Assert.Contains("data-resend", html);
        Assert.Contains("data-expires", html);
        Assert.DoesNotContain(email, html);
        Assert.True(!html.Contains(code, StringComparison.Ordinal));
        var fields = new KeyValuePair<string, string>[]
        {
            new("FullName", "Fixture MVC"), new("Code", code), new("Password", Password),
            new("Confirmation", Password), new("PhoneNumber", "0900199999"), new("Role", "Admin")
        };
        using var other = await PostAsync(outsider, path, await TokenAsync(outsider, path), fields);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.False(await db.Customers.AnyAsync(x => x.Email == email));
        using var complete = await PostAsync(browser, path, await TokenAsync(browser, path), fields);
        Assert.Equal("/account/login", RedirectPath(complete));
        var registered = await db.Customers.AsNoTracking().SingleAsync(x => x.Email == email);
        Assert.Null(registered.PhoneNumber);
        Assert.NotNull(registered.EmailVerifiedAt);
        Assert.Equal(Role.Customer, (await db.Users.AsNoTracking().SingleAsync(x => x.Id == registered.UserId)).Role);
        using var login = await PostAsync(browser, "/account/login", await TokenAsync(browser),
            [new("Identifier", email), new("Password", Password)]);
        Assert.Equal("/portal/search", RedirectPath(login));
    });

    [Fact]
    public Task ProfileBindsOtpToOwnerAndVersionAndInvalidatesBothSessions() => RunAsync(async (db, host, services, clock, inbox) =>
    {
        const string path = "/account/profile";
        const string destination = "profile-change@example.invalid";
        using var browser = NewClient(host);
        using var second = NewClient(host);
        using var staff = NewClient(host);
        foreach (var client in new[] { browser, second })
        {
            using var login = await PostAsync(client, "/account/login", await TokenAsync(client),
                [new("Identifier", "customer1"), new("Password", FixturePassword)]);
            Assert.Equal("/portal/search", RedirectPath(login));
        }
        using var staffLogin = await PostAsync(staff, "/account/login", await TokenAsync(staff),
            [new("Identifier", "staff1_1"), new("Password", FixturePassword)]);
        Assert.Equal("/ops/schedule", RedirectPath(staffLogin));
        var owner = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "customer1");
        var profile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
        var staffBranch = await db.Users.Where(x => x.Username == "staff1_1").Select(x => x.BranchId).SingleAsync();
        Assert.Equal(1, await db.Customers.Where(x => x.Id == profile.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.OriginBranchId, staffBranch)));
        profile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
        var foreign = await db.Customers.Where(x => x.Id != profile.Id).Select(x => x.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{path}/{foreign}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{path}?id={foreign}")).StatusCode);
        var token = await TokenAsync(browser, path);
        using var renamed = await PostAsync(browser, path + "/name", token,
            [new("name", "Owner profile fixture"), new("version", Convert.ToBase64String(profile.RowVersion))]);
        Assert.Equal(path, RedirectPath(renamed));
        profile = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == owner.Id);
        Assert.Equal("Owner profile fixture", profile.FullName);
        KeyValuePair<string, string>[] Fields(string password, byte[] version) =>
            [new("channel", "Email"), new("destination", destination), new("password", password),
                new("version", Convert.ToBase64String(version))];
        using var wrongPassword = await PostAsync(browser, path + "/contact/send", token, Fields("wrong-fixture-password", profile.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, wrongPassword.StatusCode);
        using var sent = await PostAsync(browser, path + "/contact/send", token, Fields(FixturePassword, profile.RowVersion));
        Assert.Equal(path, RedirectPath(sent));
        Assert.DoesNotContain(destination, await browser.GetStringAsync(path));
        var code = inbox.LastCode;
        using var crossBrowser = await PostAsync(second, path + "/contact/confirm", await TokenAsync(second, path), [new("code", code)]);
        Assert.Equal(HttpStatusCode.BadRequest, crossBrowser.StatusCode);
        var staffPath = $"/ops/customers/{profile.Id}";
        using var staffEdit = await PostAsync(staff, staffPath, await TokenAsync(staff, staffPath),
            [new("name", "Staff profile fixture"), new("version", Convert.ToBase64String(profile.RowVersion))]);
        Assert.Equal("/ops/customers", RedirectPath(staffEdit));
        using var stale = await PostAsync(browser, path + "/contact/confirm", token, [new("code", code)]);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.False(await db.VerificationChallenges.AnyAsync(x => x.UserId == owner.Id && x.ConsumedAt != null));
        Assert.Equal(profile.Email, (await db.Customers.AsNoTracking().SingleAsync(x => x.Id == profile.Id)).Email);
        using var logout = await PostAsync(browser, "/account/logout", token, []);
        Assert.Equal("/", RedirectPath(logout));
        using var relogin = await PostAsync(browser, "/account/login", await TokenAsync(browser),
            [new("Identifier", "customer1"), new("Password", FixturePassword)]);
        Assert.Equal("/portal/search", RedirectPath(relogin));
        token = await TokenAsync(browser, path);
        using var priorSession = await PostAsync(browser, path + "/contact/confirm", token, [new("code", code)]);
        Assert.Equal(HttpStatusCode.BadRequest, priorSession.StatusCode);
        clock.Advance(31);
        var current = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == profile.Id);
        using var again = await PostAsync(browser, path + "/contact/send", token, Fields(FixturePassword, current.RowVersion));
        Assert.Equal(path, RedirectPath(again));
        var nextCode = inbox.LastCode;
        var wrongCode = nextCode == "000000" ? "000001" : "000000";
        using var wrong = await PostAsync(browser, path + "/contact/confirm", token, [new("code", wrongCode)]);
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        var recovery = Scope(profile.Email!, VerificationPurpose.ResetPassword) with { UserId = owner.Id, OwnerStamp = owner.SecurityStamp };
        var verification = services.GetRequiredService<IVerificationService>();
        Assert.True((await verification.SendAsync(recovery, default)).IsSuccess);
        var priorRecoveryCode = inbox.LastCode;
        using var confirmed = await PostAsync(browser, path + "/contact/confirm", token, [new("code", nextCode)]);
        Assert.Equal("/account/login", RedirectPath(confirmed));
        Assert.Equal(HttpStatusCode.Redirect, (await second.GetAsync(path)).StatusCode);
        var changed = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == profile.Id);
        Assert.Equal(destination, changed.Email);
        Assert.NotNull(changed.EmailVerifiedAt);
        Assert.Equal(profile.PhoneNumber, changed.PhoneNumber);
        Assert.NotEqual(owner.SecurityStamp, (await db.Users.AsNoTracking().SingleAsync(x => x.Id == owner.Id)).SecurityStamp);
        Assert.Single(await db.VerificationChallenges.Where(x => x.UserId == owner.Id && x.ConsumedAt != null).ToArrayAsync());
        var audit = await db.AuditLogs.SingleAsync(x => x.Action == "Authentication.ContactVerified");
        Assert.DoesNotContain(destination, audit.OldValues + audit.NewValues);
        var auth = services.GetRequiredService<IAccountAuthentication>();
        Assert.False((await auth.LoginAsync(profile.Email!, FixturePassword, Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await auth.LoginAsync(destination, FixturePassword, Guid.NewGuid(), default)).IsSuccess);
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        Assert.False((await accounts.ResetAsync(new AccountOwner(owner.Id, owner.SecurityStamp), recovery, priorRecoveryCode,
            Password, Password, Guid.NewGuid(), default)).IsSuccess);
        Assert.Null(await accounts.FindRecoveryOwnerAsync(Scope(profile.Email!, VerificationPurpose.ResetPassword), default));
        Assert.Equal(owner.Id, (await accounts.FindRecoveryOwnerAsync(Scope(destination, VerificationPurpose.ResetPassword), default))?.Id);
    });

    [Fact]
    public Task CounterCreationAndRegistrationCompeteForTheSameNormalizedContact() => RunAsync(async (db, host, services, _, inbox) =>
    {
        const string email = "contact-race@example.invalid";
        var signup = Scope(email);
        Assert.True((await services.GetRequiredService<IVerificationService>().SendAsync(signup, default)).IsSuccess);
        var code = inbox.LastCode;
        using var admin = NewClient(host);
        using var login = await PostAsync(admin, "/account/login", await TokenAsync(admin),
            [new("Identifier", "admin"), new("Password", FixturePassword)]);
        Assert.Equal("/ops/schedule", RedirectPath(login));
        const string createPath = "/ops/customers/create";
        var token = await TokenAsync(admin, createPath);
        var registration = Task.Run(() => SignUp(services.GetRequiredService<IAccountLifecycle>(), signup, code));
        var counter = PostAsync(admin, createPath, token, [new("name", "Counter race"), new("email", email.ToUpperInvariant())]);
        await Task.WhenAll(registration, counter);
        using var response = await counter;
        var registered = (await registration).IsSuccess;
        Assert.Equal(registered ? HttpStatusCode.Conflict : HttpStatusCode.Redirect, response.StatusCode);
        var row = await db.Customers.AsNoTracking().SingleAsync(x => x.Email == email);
        Assert.Equal(registered, row.UserId.HasValue);
        Assert.Equal(registered, row.EmailVerifiedAt.HasValue);
        Assert.Equal(0, row.TotalPoints);
        Assert.False(await db.PointTransactions.AnyAsync(x => x.CustomerId == row.Id));
        Assert.Equal(registered, await db.VerificationChallenges.AnyAsync(x => x.Purpose == VerificationPurpose.Register && x.ConsumedAt != null));
    });

    [Fact]
    public Task ContactChangeAndRecoveryCannotBothConsumeProofForTheSameStamp() => RunAsync(async (db, _, services, _, inbox) =>
    {
        const string destination = "new-contact-race@example.invalid";
        var accounts = services.GetRequiredService<IAccountLifecycle>();
        var verification = services.GetRequiredService<IVerificationService>();
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "customer1");
        var customer = await db.Customers.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        var owner = new AccountOwner(user.Id, user.SecurityStamp);
        var recovery = Scope(customer.Email!, VerificationPurpose.ResetPassword) with
        {
            UserId = owner.Id, OwnerStamp = owner.SecurityStamp
        };
        Assert.True((await verification.SendAsync(recovery, default)).IsSuccess);
        var recoveryCode = inbox.LastCode;
        var prepared = await accounts.PrepareContactAsync(owner, customer.Id, customer.RowVersion, VerificationChannel.Email,
            destination, Nonce(), FixturePassword, null, default);
        Assert.True(prepared.IsSuccess, prepared.Error?.Code);
        Assert.True((await accounts.SendContactAsync(prepared.Data!, default)).IsSuccess);
        var contactCode = inbox.LastCode;
        var change = Task.Run(() => accounts.ChangeContactAsync(prepared.Data!, contactCode, Guid.NewGuid(), default));
        var reset = Task.Run(() => accounts.ResetAsync(owner, recovery, recoveryCode, Password, Password, Guid.NewGuid(), default));
        var outcomes = await Task.WhenAll(change, reset);
        Assert.Single(outcomes, x => x.IsSuccess);
        var changed = (await change).IsSuccess;
        var latest = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == customer.Id);
        Assert.Equal(changed ? destination : customer.Email, latest.Email);
        var consumed = await db.VerificationChallenges.SingleAsync(x => x.UserId == user.Id && x.ConsumedAt != null);
        Assert.Equal(changed ? VerificationPurpose.ChangeEmail : VerificationPurpose.ResetPassword, consumed.Purpose);
        Assert.NotEqual(owner.SecurityStamp, (await db.Users.AsNoTracking().SingleAsync(x => x.Id == owner.Id)).SecurityStamp);
    });

    internal static VerificationScope Scope(string contact, VerificationPurpose purpose = VerificationPurpose.Register) =>
        VerificationScope.Create(null, contact, purpose, Nonce(), Nonce())!;

    private static string Nonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static Task<AeroZone.Application.Common.Result<int>> SignUp(IAccountLifecycle accounts, VerificationScope scope, string code) =>
        accounts.RegisterAsync("Khách kiểm thử", Password, Password, scope, code, null, Guid.NewGuid(), default);

    private Task RunAsync(Func<AppDbContext, WebApplicationFactory<Program>, IServiceProvider, Clock, Inbox, Task> test) =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var inbox = new Inbox();
            var clock = new Clock();
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, connection, clock, builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Otp:Enabled"] = "true", ["Otp:ActiveKeyVersion"] = "test",
                    ["Otp:HmacKeys:test"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                }));
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton<IEmailSender>(inbox);
                    services.AddSingleton<ISmsSender>(inbox);
                });
            });
            using var scope = host.Services.CreateScope();
            await test(db, host, scope.ServiceProvider, clock, inbox);
        });

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(int seconds) => now = now.AddSeconds(seconds);
    }

    private sealed class Inbox : IEmailSender, ISmsSender
    {
        private readonly ConcurrentQueue<string> messages = new();
        internal string LastCode => messages.Last()[^6..];
        internal DeliveryStatus Outcome { get; set; } = DeliveryStatus.Accepted;
        internal Func<CancellationToken, Task<DeliveryStatus>>? Deliver { get; set; }
        public Task<DeliveryStatus> SendAsync(EmailMessage message, CancellationToken ct) => CaptureAsync(message.Body, ct);
        public Task<DeliveryStatus> SendAsync(SmsMessage message, CancellationToken ct) => CaptureAsync(message.Body, ct);
        private async Task<DeliveryStatus> CaptureAsync(string body, CancellationToken ct)
        {
            var result = Deliver is { } send ? await send(ct) : Outcome;
            if (result == DeliveryStatus.Accepted)
                messages.Enqueue(body);
            return result;
        }
    }
}
