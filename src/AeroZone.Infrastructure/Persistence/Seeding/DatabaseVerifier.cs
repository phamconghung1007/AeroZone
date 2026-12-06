using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence.Migrations;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using static AeroZone.Infrastructure.Persistence.Seeding.DatabaseSchemaVerifier;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed partial class DatabaseVerifier(PasswordHasher hasher)
{
    public async Task VerifyAsync(AppDbContext db, TextWriter output, bool fixtures, CancellationToken cancellationToken = default)
    {
        var applied = await RequireInitialMigrationAsync(db, cancellationToken);
        await output.WriteLineAsync($"Migration: {applied}. Pending migrations: 0.");
        var counts = await DatabaseSchemaVerifier.VerifyAsync(db, output, cancellationToken);

        var settings = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, cancellationToken);
        Require(settings.Count == DemoFixtures.Settings.Length, "Unexpected settings keys.");
        foreach (var (key, _, _, min, max, step) in DemoFixtures.Settings)
        {
            Require(settings.TryGetValue(key, out var setting), $"Missing setting: {key}.");
            var value = setting!.Value;
            var valid = key == "DepositPercent"
                ? Regex.IsMatch(value, @"^[0-9]+(\.[0-9]{1,2})?\z", RegexOptions.CultureInvariant) &&
                    decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) && percent >= min && percent <= max
                : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                    number >= min && number <= max && number % step == 0;
            Require(valid, $"A setting value is outside the contract: {key}.");
        }

        var tiers = await db.MembershipTiers.AsNoTracking().OrderBy(x => x.MinPoints).ToListAsync(cancellationToken);
        Require(tiers.Count > 0 && tiers[0].MinPoints == 0 &&
            tiers.Zip(tiers.Skip(1)).All(pair => pair.First.DiscountPercent <= pair.Second.DiscountPercent), "Missing base tier or invalid tier progression.");
        var prices = await db.PriceRules.AsNoTracking().ToListAsync(cancellationToken);
        Require(HasPriceCoverage(prices), "The active price rules do not cover both day types.");

        var customers = await db.Customers.AsNoTracking().ToListAsync(cancellationToken);
        var points = await db.PointTransactions.AsNoTracking().ToListAsync(cancellationToken);
        var pointTotals = points.GroupBy(x => x.CustomerId).ToDictionary(x => x.Key, x => x.Sum(p => (long)p.Points));
        Require(customers.All(c => (pointTotals.GetValueOrDefault(c.Id) == c.TotalPoints) &&
            (!c.IsWalkIn || !pointTotals.ContainsKey(c.Id))), "Customer points differ from the ledger.");
        var walkIns = customers.Where(c => c.IsWalkIn).ToArray();
        Require(walkIns.Length == 1 && walkIns[0].MembershipTierId == tiers[0].Id &&
            walkIns[0].UserId is null && walkIns[0].PhoneNumber is null && walkIns[0].Email is null &&
            walkIns[0].OriginBranchId is null && walkIns[0].PhoneVerifiedAt is null && walkIns[0].EmailVerifiedAt is null &&
            walkIns[0].TotalPoints == 0 && walkIns[0].IsActive, "Invalid walk-in profile.");
        Require(!await (from c in db.Customers join u in db.Users on c.UserId equals u.Id
            where u.Role != Role.Customer select c.Id).AnyAsync(cancellationToken), "A linked profile belongs to a non-Customer user.");
        Require(!await db.Users.AnyAsync(u => u.Role == Role.Customer &&
            (!db.Customers.Any(c => c.UserId == u.Id) ||
             (u.PasswordHash == null && !db.ExternalLogins.Any(l => l.UserId == u.Id))), cancellationToken),
            "A Customer account is missing its profile or an authentication method.");
        var hashes = await db.Users.Where(u => u.PasswordHash != null).Select(u => u.PasswordHash!).ToListAsync(cancellationToken);
        Require(hashes.All(hasher.HasValidFormat), "A local password hash has an invalid BCrypt format or work factor.");
        await VerifyLifecycleAsync(db, cancellationToken);
        Require(!await db.Bookings.AnyAsync(b => b.Status != BookingStatus.Cancelled &&
            db.Bookings.Any(other => other.Id < b.Id && other.CourtId == b.CourtId && other.Status != BookingStatus.Cancelled &&
                other.StartTime < b.EndTime && b.StartTime < other.EndTime), cancellationToken), "Overlapping bookings were found.");
        Require(!await db.Bookings.AnyAsync(b => b.PaidAmount != db.Payments.Where(p => p.BookingId == b.Id)
            .Sum(p => p.PaymentType == PaymentType.Refund ? -p.Amount : p.Amount), cancellationToken),
            "A booking balance differs from its payment ledger.");
        await VerifyBookingReceiptsAsync(db, cancellationToken);
        await VerifySettlementAsync(db, customers, points, cancellationToken);
        await VerifyReversalsAsync(db, cancellationToken);
        await VerifyRecurringBookingsAsync(db, walkIns[0].Id, cancellationToken);
        await VerifyBookingMaintenanceAsync(db, cancellationToken);
        Require(!await db.BookingPriceDetails.AnyAsync(d => d.IsCurrent &&
            db.Bookings.Any(b => b.Id == d.BookingId && d.Revision != b.PriceRevision), cancellationToken),
            "A current price-detail revision differs from its booking.");

        if (fixtures)
            await VerifyFixturesAsync(db, counts, tiers, prices, settings, customers, points, cancellationToken);
        await output.WriteLineAsync(fixtures ? "Isolated fixture and integrity checks passed." : "General integrity checks passed.");
        await output.WriteLineAsync("Behavioral acceptance of booking, payment, points-award and OTP requires their isolated suites.");
    }

    public static async Task<string> RequireInitialMigrationAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
        Require(applied.SequenceEqual(db.Database.GetMigrations()) && applied.Length == 1 &&
            applied[0].EndsWith("_InitialCreate", StringComparison.Ordinal), "InitialCreate must be the only applied migration.");
        // Give each comparison a fresh snapshot. EF 8 can re-finalize its cached snapshot on subsequent calls.
        var snapshot = db.GetService<IModelRuntimeInitializer>().Initialize(new AppDbContextModelSnapshot().Model, designTime: true);
        var current = db.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        Require(!db.GetService<IMigrationsModelDiffer>().HasDifferences(snapshot.GetRelationalModel(), current),
            "The migration snapshot differs from the current model.");
        return applied[0];
    }

    internal static bool HasPriceCoverage(IEnumerable<PriceRule> prices) => PriceRuleAdministration.HasCoverage(prices);

    private async Task VerifyFixturesAsync(AppDbContext db, IReadOnlyDictionary<string, long> counts,
        List<MembershipTier> tiers, List<PriceRule> prices, Dictionary<string, SystemSetting> settings,
        List<Customer> customers, List<PointTransaction> points, CancellationToken cancellationToken)
    {
        var expectedCounts = new Dictionary<string, long>
        {
            ["Branches"] = 3, ["Courts"] = 18, ["Users"] = 11, ["Customers"] = 4, ["MembershipTiers"] = 3,
            ["PriceRules"] = 6, ["SystemSettings"] = 11, ["PointTransactions"] = 3, ["AuditLogs"] = 21
        };
        Require(counts.All(x => x.Value == expectedCounts.GetValueOrDefault(x.Key)), "Unexpected row counts for the pristine demo fixture.");
        Require(tiers.Select(t => (t.Name, t.MinPoints, t.DiscountPercent)).SequenceEqual(DemoFixtures.Tiers), "Demo tier mismatch.");
        Require(DemoFixtures.Settings.All(x => settings[x.Key].Value == x.Value), "Demo setting value mismatch.");
        Require(prices.All(x => x.IsActive) && prices.Select(x => (x.DayType, x.StartMinute, x.EndMinute, x.PricePerHour))
            .ToHashSet().SetEquals(DemoFixtures.PriceRules), "Demo price rule mismatch.");

        var branches = await db.Branches.AsNoTracking().ToDictionaryAsync(x => x.Name, cancellationToken);
        var courts = await db.Courts.AsNoTracking().ToListAsync(cancellationToken);
        foreach (var name in DemoFixtures.Branches)
        {
            Require(branches.TryGetValue(name, out var branch) && branch.IsActive && branch.Address.StartsWith("ĐỊA CHỈ DEMO", StringComparison.Ordinal)
                && branch.Phone == "DEMO-ONLY" && branch.BankBin is null && branch.BankAccountNumber is null &&
                branch.BankAccountName is null && branch.BankName is null, "A branch fixture is invalid.");
            for (var number = 1; number <= 6; number++)
                Require(courts.Any(x => x.BranchId == branch!.Id && x.Name == DemoFixtures.CourtName(number) &&
                    x.CourtType == (number <= 4 ? CourtType.Standard : CourtType.VIP) && x.IsActive), "A court fixture is invalid.");
        }

        var users = await db.Users.AsNoTracking().ToDictionaryAsync(x => x.Username, cancellationToken);
        foreach (var (username, fullName, role, branchName) in DemoFixtures.Users)
        {
            Require(users.TryGetValue(username, out var user) && user.IsActive && user.FullName == fullName && user.Role == role &&
                user.BranchId == (branchName is null ? null : branches[branchName].Id) &&
                user.PasswordHash is not null &&
                hasher.Verify(DemoFixtures.Password, user.PasswordHash) && user.SecurityStamp.Length == 64 &&
                user.SecurityStamp.All(Uri.IsHexDigit), "A user fixture is invalid.");
        }
        Require(users.Values.Select(u => u.SecurityStamp).Distinct().Count() == 11, "Duplicate fixture security stamps.");

        foreach (var (username, phone, tier, total) in DemoFixtures.Customers)
        {
            var customer = customers.Single(x => x.UserId == users[username].Id);
            Require(customer.PhoneNumber == phone && customer.Email == $"{username}@example.invalid" && customer.IsActive &&
                customer.PhoneVerifiedAt == customer.CreatedAt && customer.EmailVerifiedAt == customer.CreatedAt &&
                customer.MembershipTierId == tiers.Single(x => x.Name == tier).Id && customer.TotalPoints == total,
                "A fixture contact, tier or point balance is invalid.");
            Require(points.Any(x => x.CustomerId == customer.Id && x.Points == total && x.Kind == PointTransactionKind.Opening &&
                x.BookingId is null && x.AdjustmentKey == DemoFixtures.OpeningKey(username)), "A fixture opening ledger record is invalid.");
        }

    }

    private static async Task VerifyLifecycleAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var branches = await db.Branches.AsNoTracking().Select(x => x.Id).ToListAsync(cancellationToken);
        var courts = await db.Courts.AsNoTracking().Select(x => new { x.Id, x.BranchId }).ToListAsync(cancellationToken);
        var lifecycle = await db.AuditLogs.AsNoTracking().Where(x => x.Outcome == AuditOutcome.Succeeded &&
            (x.Action == "Branch.Created" || x.Action == "Court.Created")).ToListAsync(cancellationToken);
        var expectedLifecycle = branches.Select(id => (Entity: "Branch", Id: id, BranchId: id))
            .Concat(courts.Select(x => (Entity: "Court", x.Id, x.BranchId)));
        Require(expectedLifecycle.All(x => lifecycle.Count(log => log.EntityType == x.Entity && log.Action == $"{x.Entity}.Created" &&
            log.EntityId == x.Id.ToString(CultureInfo.InvariantCulture) && log.ActorBranchId == x.BranchId && log.NewValues is not null) == 1),
            "Lifecycle creation audit is missing or duplicated.");
    }

    private static async Task VerifyBookingReceiptsAsync(AppDbContext db, CancellationToken ct)
    {
        var receipts = await db.AuditLogs.AsNoTracking().Where(x => x.Operation == "RecordDeposit" || x.Operation == "CheckInBooking")
            .Select(x => new { x.UserId, x.ActorKey, x.Outcome, x.Operation, x.EntityId, x.EntityType, x.ResultJson }).ToArrayAsync(ct);
        if (receipts.Length == 0)
            return;

        var verified = new List<(int ActorId, string? Operation, Bookings.BookingReceipts.PaymentReceiptResult Receipt)>(receipts.Length);
        foreach (var audit in receipts)
        {
            Bookings.BookingReceipts.PaymentReceiptResult? receipt = null;
            try
            {
                if (audit.ResultJson is { Length: > 0 and <= 64 } json)
                    receipt = JsonSerializer.Deserialize<Bookings.BookingReceipts.PaymentReceiptResult>(json);
            }
            catch (JsonException) { /* Invalid stored receipt is reported below without revealing its contents. */ }

            var actorId = audit.UserId.GetValueOrDefault();
            Require(actorId > 0 && audit.ActorKey == $"U:{actorId.ToString(CultureInfo.InvariantCulture)}" &&
                audit.Outcome == AuditOutcome.Succeeded && audit.EntityType == "Booking" && receipt is { BookingId: > 0 } &&
                audit.EntityId == receipt.BookingId.ToString(CultureInfo.InvariantCulture), "Invalid booking lifecycle receipt.");
            verified.Add((actorId, audit.Operation, receipt!));
        }

        var bookingIds = verified.Select(x => x.Receipt.BookingId).Distinct().ToArray();
        var paymentIds = verified.Select(x => x.Receipt.PaymentId).OfType<int>().Distinct().ToArray();
        var bookings = await db.Bookings.AsNoTracking().Where(x => bookingIds.Contains(x.Id))
            .Select(x => new { x.Id, x.CheckedInAt }).ToDictionaryAsync(x => x.Id, ct);
        var payments = await db.Payments.AsNoTracking().Where(x => paymentIds.Contains(x.Id) && x.PaymentType == PaymentType.Deposit)
            .Select(x => new { x.Id, x.BookingId, x.CreatedByUserId, x.BankTransactionId }).ToDictionaryAsync(x => x.Id, ct);
        var referencedPayments = new HashSet<int>();
        var checkedInBookings = new HashSet<int>();
        foreach (var (actorId, operation, receipt) in verified)
        {
            Require(bookings.TryGetValue(receipt.BookingId, out var booking), "A booking lifecycle receipt has no booking.");
            if (operation == "RecordDeposit")
                Require(receipt.PaymentId is int paymentId && payments.TryGetValue(paymentId, out var payment) &&
                    payment.BookingId == receipt.BookingId && payment.CreatedByUserId == actorId && payment.BankTransactionId is null &&
                    referencedPayments.Add(paymentId), "A deposit receipt has no unique matching manual payment.");
            else
                Require(receipt.PaymentId is null && booking!.CheckedInAt is not null && checkedInBookings.Add(receipt.BookingId),
                    "A check-in receipt has no unique matching check-in time.");
        }
    }
}
