using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class ManagementSqlTests(SqlServerFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public Task BranchAndCourtLifecycleUseRowVersionAndBlockOpenDependencies() => WithActorAsync("admin", async (db, services) =>
    {
        var branches = services.GetRequiredService<IBranchManagement>();
        var courts = services.GetRequiredService<ICourtManagement>();
        var available = services.GetRequiredService<IAvailableCourts>();
        var input = new BranchInput(" Test branch lifecycle ", "Địa chỉ thử nghiệm", "090 123 4567", true);
        Assert.Equal("MANAGE_INVALID", (await branches.SaveAsync(null, input with { Phone = "no hotline" }, null,
            Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_INVALID", (await branches.SaveAsync(null, input with { Address = new string('x', 251) }, null,
            Guid.NewGuid(), default)).Error?.Code);
        var competing = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => branches.SaveAsync(null, input, null, Guid.NewGuid(), default))));
        var branchId = Assert.Single(competing, x => x.IsSuccess).Data;
        Assert.Single(competing, x => x.Error?.Code == "MANAGE_DUPLICATE");
        var draft = new CourtInput(branchId, "Test court lifecycle", CourtType.VIP, true);
        var courtsRace = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => courts.SaveAsync(null, draft, null, Guid.NewGuid(), default))));
        var courtId = Assert.Single(courtsRace, x => x.IsSuccess).Data;
        Assert.Single(courtsRace, x => x.Error?.Code == "MANAGE_DUPLICATE");
        var branch = (await branches.FindAsync(branchId, default)).Data!;
        var court = (await courts.FindAsync(courtId, default)).Data!;
        Assert.Equal("0901234567", branch.Phone);
        Assert.Single(await available.ListAsync(branchId, default));
        var other = await db.Branches.Where(x => x.Id != branchId).Select(x => x.Id).FirstAsync();
        Assert.True((await courts.SaveAsync(null, draft with { BranchId = other }, null, Guid.NewGuid(), default)).IsSuccess);
        Assert.Equal("MANAGE_INVALID", (await courts.SaveAsync(null, draft with { Type = (CourtType)999 }, null,
            Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_COURT_IMMUTABLE", (await courts.SaveAsync(courtId, draft with { BranchId = other }, court.Version,
            Guid.NewGuid(), default)).Error?.Code);

        Booking booking;
        await using (var writer = await db.Database.BeginTransactionAsync())
        {
            await SqlAuthenticationService.LockAsync(db, [$"AeroZone:Branch:{branchId}"], default);
            await SqlAuthenticationService.LockAsync(db, [$"AeroZone:Court:{courtId}"], default);
            var deactivate = courts.SetActiveAsync(courtId, false, court.Version, Guid.NewGuid(), default);
            var waited = false;
            var deadline = Stopwatch.StartNew();
            while (!deactivate.IsCompleted && deadline.Elapsed < TimeSpan.FromSeconds(2.5))
            {
                waited = (await db.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS [Value] FROM sys.dm_tran_locks
                    WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID()
                    """).SingleAsync()) > 0;
                if (waited)
                    break;
                await Task.Delay(25);
            }
            Assert.True(waited, "Deactivation must wait on the SQL application lock before the booking is written.");
            booking = await OpenBookingAsync(db, courtId);
            await writer.CommitAsync();
            Assert.Equal("MANAGE_OPEN_BOOKINGS", (await deactivate).Error?.Code);
        }
        Assert.Equal("MANAGE_OPEN_BOOKINGS", (await branches.SetActiveAsync(branchId, false, branch.Version, Guid.NewGuid(), default)).Error?.Code);
        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = booking.CreatedAt;
        booking.CancelReason = "Isolated fixture";
        db.FixedSchedules.Add(new FixedSchedule
        {
            CourtId = courtId, CustomerId = booking.CustomerId, DayOfWeek = DayOfWeek.Monday,
            StartMinute = 480, EndMinute = 540, StartDate = DateOnly.FromDateTime(booking.StartTime),
            EndDate = DateOnly.FromDateTime(booking.StartTime.AddDays(7)), IsActive = true,
            CreatedAt = booking.CreatedAt, CreatedByUserId = (await db.Users.SingleAsync(x => x.Username == "admin")).Id
        });
        await db.SaveChangesAsync();
        Assert.Equal("MANAGE_FIXED_SCHEDULE", (await courts.SetActiveAsync(courtId, false, court.Version, Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_FIXED_SCHEDULE", (await branches.SetActiveAsync(branchId, false, branch.Version, Guid.NewGuid(), default)).Error?.Code);
        (await db.FixedSchedules.SingleAsync(x => x.CourtId == courtId)).IsActive = false;
        await db.SaveChangesAsync();

        var toggle = await Task.WhenAll(Task.Run(() => branches.SetActiveAsync(branchId, false, branch.Version, Guid.NewGuid(), default)),
            Task.Run(() => branches.SaveAsync(branchId, input with { Address = "Địa chỉ mới", IsActive = false },
                branch.Version, Guid.NewGuid(), default)));
        Assert.Single(toggle, x => x.IsSuccess);
        Assert.Single(toggle, x => x.Error?.Code == "MANAGE_STALE");
        Assert.Empty(await available.ListAsync(branchId, default));
        Assert.True((await courts.FindAsync(courtId, default)).Data!.IsActive);
        Assert.Equal("MANAGE_BRANCH_INACTIVE", (await courts.SaveAsync(null, draft with { Name = "New court" }, null,
            Guid.NewGuid(), default)).Error?.Code);
        var latest = (await branches.FindAsync(branchId, default)).Data!;
        Assert.True((await branches.SetActiveAsync(branchId, true, latest.Version, Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await courts.SetActiveAsync(courtId, false, court.Version, Guid.NewGuid(), default)).IsSuccess);
        Assert.Empty(await available.ListAsync(branchId, default));
        Assert.True(await db.Bookings.AnyAsync(x => x.Id == booking.Id));
        var lifecycle = await db.AuditLogs.AsNoTracking().Where(x => x.EntityType == "Branch" && x.EntityId == branchId.ToString() &&
                x.Outcome == AuditOutcome.Succeeded).ToArrayAsync();
        Assert.Contains(lifecycle, x => x.Action == "Branch.Created" && x.NewValues!.Contains("\"IsActive\":true"));
        Assert.Contains(lifecycle, x => x.Action == "Branch.Deactivated" && x.NewValues!.Contains("\"IsActive\":false"));
        Assert.Contains(lifecycle, x => x.Action == "Branch.Activated");
        Assert.All(lifecycle, x => Assert.Equal("admin", x.Username));
    });

    [Fact]
    public Task BankOwnershipSurvivesClearAndOpenMoneyBlocksChanges() => WithActorAsync("admin", async (db, services) =>
    {
        var branches = services.GetRequiredService<IBranchManagement>();
        var rows = (await branches.ListAsync(new(), default)).Data!.Rows;
        var first = rows[0];
        var second = rows[1];
        var account = new BranchBankInput("Isolated bank", "990001", "0001-2222-3333", "Isolated owner", false);
        Assert.True((await branches.SetBankAsync(first.Id, account, first.Version, Guid.NewGuid(), default)).IsSuccess);
        first = (await branches.FindAsync(first.Id, default)).Data!;
        Assert.Equal("3333", first.AccountLastFour);
        Assert.Equal("MANAGE_BANK_OWNED", (await branches.SetBankAsync(second.Id, account, second.Version,
            Guid.NewGuid(), default)).Error?.Code);
        var txn = new BankTransaction
        {
            Provider = "Fixture", ProviderTxnId = "fixture-management", BankBin = account.Bin,
            AccountNumber = "000122223333", Amount = 100, IsIncoming = true, PayloadHash = new string('A', 64),
            TransactionTime = new DateTime(2026, 12, 3, 9, 0, 0), ReceivedAt = new DateTime(2026, 12, 3, 9, 0, 0),
            Status = BankTxnStatus.Received
        };
        db.BankTransactions.Add(txn);
        await db.SaveChangesAsync();
        Assert.Equal("MANAGE_BANK_OPEN", (await branches.SetBankAsync(first.Id, account with { Clear = true },
            first.Version, Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_BANK_OPEN", (await branches.SetActiveAsync(first.Id, false, first.Version,
            Guid.NewGuid(), default)).Error?.Code);
        txn.Status = BankTxnStatus.Ignored;
        txn.ProcessedAt = txn.ReceivedAt;
        await db.SaveChangesAsync();
        Assert.True((await branches.SetBankAsync(first.Id, account with { Clear = true }, first.Version, Guid.NewGuid(), default)).IsSuccess);
        Assert.Equal("MANAGE_BANK_OWNED", (await branches.SetBankAsync(second.Id, account, second.Version,
            Guid.NewGuid(), default)).Error?.Code);
        txn.Status = BankTxnStatus.Received;
        txn.BankBin = null;
        txn.ProcessedAt = null;
        await db.SaveChangesAsync();
        first = (await branches.FindAsync(first.Id, default)).Data!;
        Assert.Equal("MANAGE_BANK_OPEN", (await branches.SetBankAsync(first.Id,
            account with { Number = "9876543210" }, first.Version, Guid.NewGuid(), default)).Error?.Code);
        Assert.Null((await branches.FindAsync(first.Id, default)).Data!.AccountLastFour);
        var audit = await db.AuditLogs.Where(x => x.Action == "Branch.ReceivingAccountChanged").ToArrayAsync();
        Assert.All(audit, row =>
        {
            var payload = row.OldValues + row.NewValues;
            Assert.DoesNotContain("000122223333", payload);
            Assert.DoesNotContain("Isolated owner", payload);
        });
    });

    [Fact]
    public Task BankSnapshotsAndOnlinePendingPayRefBlockChanges() => WithActorAsync("admin", async (db, services) =>
    {
        var branches = services.GetRequiredService<IBranchManagement>();
        var firstCourt = await db.Courts.OrderBy(x => x.Id).FirstAsync();
        var owner = (await branches.FindAsync(firstCourt.BranchId, default)).Data!;
        var other = (await branches.ListAsync(new(), default)).Data!.Rows.First(x => x.Id != owner.Id);
        var booking = await OpenBookingAsync(db, firstCourt.Id);
        booking.PayRef = "AZ00112233";
        booking.BankBinSnapshot = "990011";
        booking.BankAccountNumberSnapshot = "00101020";
        booking.BankAccountNameSnapshot = "Fixture owner";
        booking.BankNameSnapshot = "Fixture bank";
        booking.Status = BookingStatus.Pending;
        booking.DepositDeadlineAt = booking.CreatedAt.AddHours(1);
        booking.HoldExpiresAt = booking.DepositDeadlineAt;
        await db.SaveChangesAsync();
        var bookingAccount = new BranchBankInput("Fixture bank", "990011", "00-1010-20", "Fixture owner", false);
        Assert.Equal("MANAGE_BANK_OPEN", (await branches.SetBankAsync(owner.Id, bookingAccount,
            owner.Version, Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_BANK_OWNED", (await branches.SetBankAsync(other.Id, bookingAccount,
            other.Version, Guid.NewGuid(), default)).Error?.Code);

        db.Payments.Add(new Payment
        {
            BookingId = booking.Id, Amount = 100, PaymentMethod = PaymentMethod.BankTransfer, PaymentType = PaymentType.Deposit,
            PaymentTime = booking.CreatedAt, BankBinSnapshot = "990012", BankAccountNumberSnapshot = "00303040"
        });
        await db.SaveChangesAsync();
        Assert.Equal("MANAGE_BANK_OWNED", (await branches.SetBankAsync(other.Id,
            bookingAccount with { Bin = "990012", Number = "00303040" }, other.Version, Guid.NewGuid(), default)).Error?.Code);
        Assert.Null((await branches.FindAsync(other.Id, default)).Data!.AccountLastFour);
    });

    [Fact]
    public Task EditCannotBypassPendingConfirmedOrCheckedInDeactivationGuards() => WithActorAsync("admin", async (db, services) =>
    {
        var branches = services.GetRequiredService<IBranchManagement>();
        var courts = services.GetRequiredService<ICourtManagement>();
        var courtId = await db.Courts.Select(x => x.Id).FirstAsync();
        var court = (await courts.FindAsync(courtId, default)).Data!;
        var branch = (await branches.FindAsync(court.BranchId, default)).Data!;
        var booking = await OpenBookingAsync(db, court.Id);
        booking.DepositDeadlineAt = booking.CreatedAt.AddHours(1);
        booking.HoldExpiresAt = booking.DepositDeadlineAt;
        foreach (var status in new[] { BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.CheckedIn })
        {
            booking.Status = status;
            if (status == BookingStatus.CheckedIn)
                booking.CheckedInAt = booking.StartTime;
            await db.SaveChangesAsync();
            Assert.Equal("MANAGE_OPEN_BOOKINGS", (await branches.SaveAsync(branch.Id,
                new BranchInput(branch.Name, branch.Address, "0901234567", false), branch.Version, Guid.NewGuid(), default)).Error?.Code);
            Assert.Equal("MANAGE_OPEN_BOOKINGS", (await courts.SaveAsync(court.Id,
                new CourtInput(branch.Id, court.Name, court.Type, false), court.Version, Guid.NewGuid(), default)).Error?.Code);
            Assert.True((await branches.FindAsync(branch.Id, default)).Data!.IsActive);
            Assert.True((await courts.FindAsync(court.Id, default)).Data!.IsActive);
            Assert.Equal(status, (await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id)).Status);
        }
    });

    [Fact]
    public Task AdministrativeUnlockAndConcurrentCredentialsPreserveScopeAndState() => WithActorAsync("admin", async (db, services) =>
    {
        var users = services.GetRequiredService<IUserAdministration>();
        var authentication = services.GetRequiredService<IAccountAuthentication>();
        var staff = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        var admin = await db.Users.SingleAsync(x => x.Username == "admin");
        var branch = staff.BranchId!.Value;
        var account = new UserInput(branch, " concurrent_staff ", "Nhân sự kiểm thử", Role.Staff);
        var manager = await users.CreateAsync(account with { Username = "ops_manager_fixture", Role = Role.Manager },
            Guid.NewGuid(), Guid.NewGuid(), default);
        Assert.True(manager.IsSuccess);
        Assert.Equal(Role.Manager, (await users.FindAsync(manager.Data!.UserId, default)).Data!.Role);
        Assert.Equal("MANAGE_FORBIDDEN", (await users.CreateAsync(account with { Username = "ops_admin_fixture", Role = Role.Admin },
            Guid.NewGuid(), Guid.NewGuid(), default)).Error?.Code);
        var creation = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Task.Run(() => users.CreateAsync(account, Guid.NewGuid(), Guid.NewGuid(), default))));
        var issued = Assert.Single(creation, x => x.IsSuccess).Data!;
        Assert.Single(creation, x => x.Error?.Code == "MANAGE_DUPLICATE");
        Assert.Equal("MANAGE_DUPLICATE", (await users.CreateAsync(account with { Username = "0900000001" },
            Guid.NewGuid(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_INVALID", (await users.CreateAsync(account with { Username = "customer_reserved" },
            Guid.NewGuid(), Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal("MANAGE_FORBIDDEN", (await users.SetActiveAsync(admin.Id, false, admin.RowVersion,
            Guid.NewGuid(), default)).Error?.Code);
        Assert.Equal(1, await db.Users.CountAsync(x => x.Role == Role.Admin && x.IsActive));

        var live = (await users.FindAsync(issued.UserId, default)).Data!;
        var changes = await Task.WhenAll(
            Task.Run(() => users.EditAsync(issued.UserId, account with { FullName = "Một" }, live.Version, Guid.NewGuid(), default)),
            Task.Run(() => users.EditAsync(issued.UserId, account with { FullName = "Hai" }, live.Version, Guid.NewGuid(), default)));
        Assert.Single(changes, x => x.IsSuccess);
        Assert.Single(changes, x => x.Error?.Code == "MANAGE_STALE");
        live = (await users.FindAsync(issued.UserId, default)).Data!;
        var identifier = live.Username;
        var version = live.Version;
        var login = Task.Run(() => authentication.LoginAsync(identifier, issued.Password, Guid.NewGuid(), default));
        var submission = Guid.NewGuid();
        var reset = await users.ResetAsync(issued.UserId, version, submission, Guid.NewGuid(), default);
        if (!reset.IsSuccess)
        {
            Assert.Equal("MANAGE_STALE", reset.Error.Code);
            await login;
            version = (await users.FindAsync(issued.UserId, default)).Data!.Version;
            reset = await users.ResetAsync(issued.UserId, version, submission, Guid.NewGuid(), default);
        }
        Assert.True(reset.IsSuccess);
        var prior = await login;
        if (prior.IsSuccess)
            Assert.NotEqual(prior.Data!.SecurityStamp, (await authentication.FindSessionAsync(issued.UserId, default))!.SecurityStamp);
        Assert.Equal("MANAGE_REPEATED", (await users.ResetAsync(issued.UserId, version, submission, Guid.NewGuid(), default)).Error?.Code);
        Assert.False((await authentication.LoginAsync(identifier, issued.Password, Guid.NewGuid(), default)).IsSuccess);
        Assert.True((await authentication.LoginAsync(identifier, reset.Data!.Password, Guid.NewGuid(), default)).Data!.MustChangePassword);
        var activeAccount = (await users.FindAsync(issued.UserId, default)).Data!;
        Assert.True((await users.SetActiveAsync(issued.UserId, false, activeAccount.Version, Guid.NewGuid(), default)).IsSuccess);
        Assert.Null(await authentication.FindSessionAsync(issued.UserId, default));

        staff.IsActive = false;
        staff.FailedLoginCount = 5;
        staff.LockoutEnd = new DateTime(2027, 12, 3);
        await db.SaveChangesAsync();
        var oldHash = staff.PasswordHash;
        var oldStamp = staff.SecurityStamp;
        Assert.True((await users.UnlockAsync(staff.Id, staff.RowVersion, Guid.NewGuid(), default)).IsSuccess);
        await db.Entry(staff).ReloadAsync();
        Assert.False(staff.IsActive);
        Assert.Equal(0, staff.FailedLoginCount);
        Assert.Null(staff.LockoutEnd);
        Assert.True(oldHash == staff.PasswordHash);
        Assert.NotEqual(oldStamp, staff.SecurityStamp);
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "User.Unlocked" && x.UserId == admin.Id &&
            x.EntityId == staff.Id.ToString() && x.Outcome == AuditOutcome.Succeeded));
    });

    [Fact]
    public Task PagingUsesStableTwentyRowSqlPagesWithThousandRecordFixture() => WithActorAsync("admin", async (db, services) =>
    {
        var branches = services.GetRequiredService<IBranchManagement>();
        var courts = services.GetRequiredService<ICourtManagement>();
        var branchId = await db.Branches.Select(x => x.Id).FirstAsync();
        var now = new DateTime(2026, 12, 3, 10, 0, 0);
        db.Branches.AddRange(Enumerable.Range(0, 1000).Select(index => new Branch
        {
            Name = $"Perf branch {index:D4}", Address = "Isolated fixture", Phone = "0901234567",
            CreatedAt = now, IsActive = true
        }));
        db.Courts.AddRange(Enumerable.Range(0, 1000).Select(index => new Court
        {
            BranchId = branchId, Name = $"Perf court {index:D4}", CreatedAt = now, IsActive = true, CourtType = CourtType.Standard
        }));
        await db.SaveChangesAsync();
        var branchFilter = new ManagementFilter("Perf branch", Active: true);
        var courtFilter = new ManagementFilter("Perf court", Active: true, BranchId: branchId, CourtType: CourtType.Standard);
        Assert.Equal(1000, (await branches.ListAsync(branchFilter, default)).Data!.Total);
        Assert.Equal(1000, (await courts.ListAsync(courtFilter, default)).Data!.Total);
        var branchTimes = new List<double>();
        var courtTimes = new List<double>();
        for (var page = 1; page <= 5; page++)
        {
            var timer = Stopwatch.StartNew();
            var branchResult = (await branches.ListAsync(branchFilter with { Page = page }, default)).Data!;
            branchTimes.Add(timer.Elapsed.TotalMilliseconds);
            Assert.Equal(50, branchResult.Pages);
            Assert.Equal(20, branchResult.Rows.Count);
            Assert.Equal($"Perf branch {((page - 1) * 20):D4}", branchResult.Rows[0].Name);
            timer.Restart();
            var courtResult = (await courts.ListAsync(courtFilter with { Page = page }, default)).Data!;
            courtTimes.Add(timer.Elapsed.TotalMilliseconds);
            Assert.Equal(50, courtResult.Pages);
            Assert.Equal(20, courtResult.Rows.Count);
            Assert.Equal($"Perf court {((page - 1) * 20):D4}", courtResult.Rows[0].Name);
        }
        output.WriteLine($"FR-BC-06: 1,000 matching rows per list, warmed service + SQL, 5 pages of 20. " +
            $"Branch ms [{string.Join(", ", branchTimes.Select(x => x.ToString("F1")))}]; " +
            $"court ms [{string.Join(", ", courtTimes.Select(x => x.ToString("F1")))}].");
    });

    [Fact]
    public Task ManagementPagesEnforceScopeAndTemporaryPasswordIsOneTime() => fixture.WithDatabaseAsync(async (db, _) =>
    {
        await SeedAsync(db);
        var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        using var root = new AeroZoneWebApplicationFactory();
        using var host = Configure(root, connection);
        using var manager = NewClient(host);
        using var admin = NewClient(host);
        using var staff = NewClient(host);
        using var customer = NewClient(host);
        foreach (var (client, username) in new[] { (manager, "manager1"), (admin, "admin"), (staff, "staff1_1"), (customer, "customer1") })
        {
            using var login = await LoginAsync(client, username, FixturePassword);
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        }
        var managerRow = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "manager1");
        var ownBranch = managerRow.BranchId!.Value;
        var otherBranch = await db.Branches.Where(x => x.Id != ownBranch).FirstAsync();
        var otherStaff = await db.Users.FirstAsync(x => x.Role == Role.Staff && x.BranchId == otherBranch.Id);
        var branchPage = await admin.GetStringAsync("/manage/branches");
        Assert.Contains("/manage/branches/create", branchPage);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/manage/branches/create")).StatusCode);
        var list = await manager.GetStringAsync("/manage/users");
        Assert.Contains("staff1_1", list);
        Assert.DoesNotContain(otherStaff.Username, list);
        Assert.DoesNotContain("/manage/branches", list);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/manage/users/{otherStaff.Id}")).StatusCode);
        using var managerUnlock = await PostAsync(manager, $"/manage/users/{otherStaff.Id}/unlock",
            await TokenAsync(manager, "/manage/users"), [new("version", Convert.ToBase64String(otherStaff.RowVersion))]);
        Assert.Equal(HttpStatusCode.Forbidden, managerUnlock.StatusCode);
        foreach (var (client, tokenPath) in new[] { (staff, "/ops/schedule"), (customer, "/portal/search") })
        {
            using var deniedUnlock = await PostAsync(client, $"/manage/users/{otherStaff.Id}/unlock",
                await TokenAsync(client, tokenPath), [new("version", Convert.ToBase64String(otherStaff.RowVersion))]);
            Assert.Equal(HttpStatusCode.Forbidden, deniedUnlock.StatusCode);
        }
        var ownStaff = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "staff1_1");
        var editToken = await TokenAsync(manager, $"/manage/users/{ownStaff.Id}");
        using var move = await PostAsync(manager, $"/manage/users/{ownStaff.Id}", editToken,
            [new("BranchId", otherBranch.Id.ToString()), new("Username", ownStaff.Username), new("FullName", "Move attempt"),
                new("Role", "Staff"), new("version", Convert.ToBase64String(ownStaff.RowVersion))]);
        Assert.Equal(HttpStatusCode.Forbidden, move.StatusCode);
        using var crossEdit = await PostAsync(manager, $"/manage/users/{otherStaff.Id}", editToken,
            [new("BranchId", ownBranch.ToString()), new("Username", otherStaff.Username), new("FullName", "Edit attempt"),
                new("Role", "Staff"), new("version", Convert.ToBase64String(otherStaff.RowVersion)), new("UserId", ownStaff.Id.ToString())]);
        Assert.Equal(HttpStatusCode.Forbidden, crossEdit.StatusCode);
        var administrator = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "admin");
        using var self = await PostAsync(admin, $"/manage/users/{administrator.Id}/status", await TokenAsync(admin, "/manage/users"),
            [new("active", "false"), new("version", Convert.ToBase64String(administrator.RowVersion))]);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.True(await db.Users.AnyAsync(x => x.Id == administrator.Id && x.IsActive && x.Role == Role.Admin));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/manage/courts?branchId={otherBranch.Id}")).StatusCode);
        var courtToken = await TokenAsync(manager, "/manage/courts/create");
        using var outsideCourt = await PostAsync(manager, "/manage/courts/create", courtToken,
            [new("BranchId", otherBranch.Id.ToString()), new("Name", "MVC scope court"), new("Type", "Standard"), new("IsActive", "true")]);
        Assert.Equal(HttpStatusCode.Forbidden, outsideCourt.StatusCode);
        using var ownCourt = await PostAsync(manager, "/manage/courts/create", courtToken,
            [new("BranchId", ownBranch.ToString()), new("Name", "MVC scope court"), new("Type", "Standard"), new("IsActive", "true")]);
        Assert.Equal("/manage/courts", RedirectPath(ownCourt));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/manage/courts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/manage/users")).StatusCode);
        Assert.DoesNotContain("/manage/users", await staff.GetStringAsync("/ops/schedule"));
        using var csrf = await manager.PostAsync("/manage/users/create", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        var token = await TokenAsync(manager, "/manage/users/create");
        using var invalid = await PostAsync(manager, "/manage/users/create", token, [new("Role", "invalid-role")]);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var submission = Guid.NewGuid().ToString();
        KeyValuePair<string, string>[] Fields(string role, int branch, string nonce) =>
            [new("BranchId", branch.ToString()), new("Username", "temp_test_staff"), new("FullName", "Fixture staff"),
                new("Role", role), new("submission", nonce)];
        using var escalate = await PostAsync(manager, "/manage/users/create", token, Fields("Manager", ownBranch, Guid.NewGuid().ToString()));
        Assert.Equal(HttpStatusCode.Forbidden, escalate.StatusCode);
        using var cross = await PostAsync(manager, "/manage/users/create", token, Fields("Staff", otherBranch.Id, Guid.NewGuid().ToString()));
        Assert.Equal(HttpStatusCode.Forbidden, cross.StatusCode);
        using var created = await PostAsync(manager, "/manage/users/create", token, Fields("Staff", ownBranch, submission));
        created.EnsureSuccessStatusCode();
        Assert.True(created.Headers.CacheControl!.NoStore);
        var html = await created.Content.ReadAsStringAsync();
        var credential = Regex.Match(html, "<output[^>]*data-secret[^>]*>(Az9-[A-F0-9]{32})</output>");
        Assert.True(credential.Success);
        var password = credential.Groups[1].Value;
        using var rejectedReplay = await PostAsync(manager, "/manage/users/create", token, Fields("Staff", ownBranch, submission));
        Assert.Equal(HttpStatusCode.Conflict, rejectedReplay.StatusCode);
        Assert.True(!(await rejectedReplay.Content.ReadAsStringAsync()).Contains(password, StringComparison.Ordinal));
        using var alteredReplay = await PostAsync(manager, "/manage/users/create", token,
            Fields("Staff", ownBranch, submission).Select(field => field.Key == "FullName" ? new("FullName", "Altered request") : field));
        Assert.Equal(HttpStatusCode.Conflict, alteredReplay.StatusCode);
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "temp_test_staff");
        Assert.True(user.MustChangePassword);
        Assert.False(password == user.PasswordHash);
        Assert.True(!(await manager.GetStringAsync($"/manage/users/{user.Id}")).Contains(password, StringComparison.Ordinal));
        var records = await db.AuditLogs.AsNoTracking().Where(x => x.Action == "User.Created").ToArrayAsync();
        Assert.Contains(records, x => x.Outcome == AuditOutcome.Denied);
        Assert.All(records, x => Assert.False((x.OldValues + x.NewValues + x.ResultJson).Contains(password, StringComparison.Ordinal)));
        Assert.Equal(2, records.Count(x => x.Outcome == AuditOutcome.Denied));
        Assert.Equal(4, records.Count(x => x.Outcome == AuditOutcome.Failed));
        Assert.Equal(3, await db.AuditLogs.CountAsync(x => x.Action == "User.Unlocked" && x.Outcome == AuditOutcome.Denied &&
            x.EntityId == otherStaff.Id.ToString()));
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "User.Edit" && x.Outcome == AuditOutcome.Denied &&
            x.UserId == managerRow.Id && x.ActorBranchId == ownBranch));

        using var recruit = NewClient(host);
        using var first = await LoginAsync(recruit, user.Username, password);
        Assert.Equal("/account/password-required", RedirectPath(first));
        using var restricted = await recruit.GetAsync("/ops/schedule");
        Assert.Equal("/account/password-required", RedirectPath(restricted));
        Assert.Contains("name=\"Confirmation\"", await recruit.GetStringAsync("/account/password-required"));
        const string changed = "TestManagement9New";
        using var change = await PostAsync(recruit, "/account/password", await TokenAsync(recruit, "/account/password-required"),
            [new("CurrentPassword", password), new("Password", changed), new("Confirmation", changed)]);
        Assert.Equal("/account/login", RedirectPath(change));
        using var expired = await LoginAsync(recruit, user.Username, password);
        Assert.Equal(HttpStatusCode.OK, expired.StatusCode);
        using var valid = await LoginAsync(recruit, user.Username, changed);
        Assert.Equal("/ops/schedule", RedirectPath(valid));
    });

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string username, string password) =>
        await PostAsync(client, "/account/login", await TokenAsync(client), [new("Identifier", username), new("Password", password)]);

    private Task WithActorAsync(string name, Func<AppDbContext, IServiceProvider, Task> test) =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var actor = await db.Users.SingleAsync(x => x.Username == name);
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, connection, configure: builder => builder.ConfigureServices(services =>
                services.AddScoped<ICurrentUser>(_ => new TestActor(actor))));
            using var scope = host.Services.CreateScope();
            await test(db, scope.ServiceProvider);
        });

    private static async Task<Booking> OpenBookingAsync(AppDbContext db, int court)
    {
        var now = new DateTime(2026, 12, 3, 8, 0, 0);
        var customer = await db.Customers.FirstAsync(x => !x.IsWalkIn && x.UserId != null);
        var booking = new Booking
        {
            BookingCode = "AZ-008-BLOCKER", CourtId = court, CustomerId = customer.Id,
            StartTime = now.AddDays(1), EndTime = now.AddDays(1).AddHours(1), CreatedAt = now, CreatedByUserId = customer.UserId,
            DepositPercentSnapshot = 30, DepositDeadlineHoursSnapshot = 2, FreeCancelHoursSnapshot = 24,
            NoShowGraceMinutesSnapshot = 30, BankTransferGraceMinutesSnapshot = 10, PriceRevision = 1,
            BookingType = BookingType.Single, Channel = BookingChannel.Online, Status = BookingStatus.Confirmed,
            ContactName = "Isolated fixture", ContactPhone = "0900000010"
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking;
    }

    private sealed class TestActor(User user) : ICurrentUser
    {
        public CurrentUserIdentity Identity { get; } = new(user.Id, user.Username, user.Role, user.BranchId, null);
        public string SecurityStamp { get; } = user.SecurityStamp;
    }
}
