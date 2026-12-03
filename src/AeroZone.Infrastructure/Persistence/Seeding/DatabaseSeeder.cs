using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed class DatabaseSeeder(IClock clock, PasswordHasher hasher)
{
    public async Task SeedAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'AeroZone:Configuration:DemoSeed',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @result < 0 THROW 51000, 'Could not lock the AeroZone fixture.', 1;
            """, cancellationToken);
        await SqlAuthenticationService.LockAsync(db, [SystemConfigurationLocks.Prices], cancellationToken);

        var local = clock.Now.DateTime;
        var now = new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
        var correlation = Guid.NewGuid().ToString("N");
        var tiers = await db.MembershipTiers.ToDictionaryAsync(x => x.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var branches = await db.Branches.ToDictionaryAsync(x => x.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var newBranches = new List<Branch>();

        foreach (var (name, points, discount) in DemoFixtures.Tiers)
        {
            if (tiers.ContainsKey(name))
                continue;
            var tier = new MembershipTier { Name = name, MinPoints = points, DiscountPercent = discount };
            tiers.Add(name, tier);
            db.MembershipTiers.Add(tier);
        }
        foreach (var name in DemoFixtures.Branches)
        {
            if (branches.ContainsKey(name))
                continue;
            var branch = new Branch
            {
                Name = name, Address = $"ĐỊA CHỈ DEMO — {name}", Phone = "DEMO-ONLY", IsActive = true, CreatedAt = now
            };
            branches.Add(name, branch);
            db.Branches.Add(branch);
            newBranches.Add(branch);
        }
        await db.SaveChangesAsync(cancellationToken);

        var users = await db.Users.ToDictionaryAsync(x => x.Username, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var (username, name, role, branchName) in DemoFixtures.Users)
        {
            int? branchId = branchName is null ? null : branches[branchName].Id;
            if (users.TryGetValue(username, out var existing))
            {
                if (existing.Role != role || existing.BranchId != branchId)
                    throw new InvalidOperationException("A fixture username already has a different role or branch.");
                continue;
            }
            var user = new User
            {
                Username = username, FullName = name, Role = role, BranchId = branchId, IsActive = true, CreatedAt = now,
                PasswordHash = hasher.Hash(DemoFixtures.Password), SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
            };
            users.Add(username, user);
            db.Users.Add(user);
        }

        var courtKeys = (await db.Courts.Select(x => new { x.BranchId, x.Name }).ToListAsync(cancellationToken))
            .Select(x => (x.BranchId, x.Name.ToUpperInvariant())).ToHashSet();
        var newCourts = new List<Court>();
        foreach (var branchName in DemoFixtures.Branches)
        {
            var branch = branches[branchName];
            for (var number = 1; number <= 6; number++)
            {
                var name = DemoFixtures.CourtName(number);
                if (!courtKeys.Add((branch.Id, name.ToUpperInvariant())))
                    continue;
                var court = new Court
                {
                    BranchId = branch.Id, Name = name, CourtType = number <= 4 ? CourtType.Standard : CourtType.VIP,
                    IsActive = true, CreatedAt = now
                };
                db.Courts.Add(court);
                newCourts.Add(court);
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        foreach (var branch in newBranches)
            db.AuditLogs.Add(CreationAudit("Branch", branch.Id, branch.Id, branch.IsActive, now, correlation));
        foreach (var court in newCourts)
            db.AuditLogs.Add(CreationAudit("Court", court.Id, court.BranchId, court.IsActive, now, correlation));

        var newCustomers = new List<(Customer Customer, string Username)>();
        foreach (var (username, phone, tier, points) in DemoFixtures.Customers)
        {
            var user = users[username];
            var key = DemoFixtures.OpeningKey(username);
            var customer = await db.Customers.SingleOrDefaultAsync(x => x.UserId == user.Id, cancellationToken);
            var opening = await db.PointTransactions.SingleOrDefaultAsync(x => x.AdjustmentKey == key, cancellationToken);
            if (customer is not null)
            {
                if (opening is null || opening.CustomerId != customer.Id || opening.Kind != PointTransactionKind.Opening || opening.Points != points)
                    throw new InvalidOperationException("An existing fixture customer has conflicting opening ledger data.");
                continue;
            }
            if (opening is not null)
                throw new InvalidOperationException("An existing opening key is not linked to its fixture customer.");
            var email = $"{username}@example.invalid";
            if (await db.Customers.AnyAsync(x => x.PhoneNumber == phone || x.Email == email, cancellationToken))
                throw new InvalidOperationException("A fixture contact is already used by another profile.");
            customer = new Customer
            {
                UserId = user.Id, FullName = user.FullName, MembershipTierId = tiers[tier].Id,
                PhoneNumber = phone, Email = email, PhoneVerifiedAt = now, EmailVerifiedAt = now,
                TotalPoints = points, IsActive = true, CreatedAt = now
            };
            db.Customers.Add(customer);
            newCustomers.Add((customer, username));
        }

        var walkIn = await db.Customers.SingleOrDefaultAsync(x => x.IsWalkIn, cancellationToken);
        if (walkIn is null)
            db.Customers.Add(new Customer { FullName = DemoFixtures.WalkInName, MembershipTierId = tiers["Đồng"].Id, IsWalkIn = true, IsActive = true, CreatedAt = now });
        else if (walkIn.MembershipTierId != tiers["Đồng"].Id)
            throw new InvalidOperationException("The walk-in singleton is not assigned to the base tier.");
        await db.SaveChangesAsync(cancellationToken);

        foreach (var (customer, username) in newCustomers)
            db.PointTransactions.Add(new PointTransaction
            {
                CustomerId = customer.Id, Kind = PointTransactionKind.Opening, Points = customer.TotalPoints,
                CreatedAt = now, Reason = "Điểm đầu kỳ dữ liệu mẫu", AdjustmentKey = DemoFixtures.OpeningKey(username)
            });

        var prices = await db.PriceRules.AsNoTracking().ToListAsync(cancellationToken);
        if (prices.Count == 0)
            db.PriceRules.AddRange(DemoFixtures.PriceRules.Select(x => new PriceRule
            {
                DayType = x.Day, StartMinute = x.Start, EndMinute = x.End, PricePerHour = x.Rate, IsActive = true
            }));
        else if (!DatabaseVerifier.HasPriceCoverage(prices))
            throw new InvalidOperationException("The existing price rules do not have complete active coverage.");

        var settings = (await db.SystemSettings.Select(x => x.Key).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var setting in DemoFixtures.Settings.Where(x => !settings.Contains(x.Key)))
            db.SystemSettings.Add(new SystemSetting { Key = setting.Key, Value = setting.Value, Description = setting.Description });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static AuditLog CreationAudit(string entity, int id, int branchId, bool active, DateTime now, string correlation) => new()
    {
        Username = "System", ActorRole = "System", ActorBranchId = branchId, Action = $"{entity}.Created",
        EntityType = entity, EntityId = id.ToString(CultureInfo.InvariantCulture), Outcome = AuditOutcome.Succeeded,
        NewValues = JsonSerializer.Serialize(new { IsActive = active, BranchId = branchId }),
        CorrelationId = correlation, CreatedAt = now
    };
}
