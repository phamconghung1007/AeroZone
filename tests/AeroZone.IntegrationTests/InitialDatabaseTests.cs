using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Time;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class InitialDatabaseTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void DemoSeedRequiresDevelopmentAndExplicitOptIn(bool development, bool enabled)
    {
        Assert.Throws<InvalidOperationException>(() => DevelopmentDatabase.RequireDemoSeed(development, enabled));
    }

    [Theory]
    [InlineData("Server=localhost;Database=AeroZoneDb;Integrated Security=True;")]
    [InlineData("Server=127.0.0.1,14330;Database=master;User Id=example;Password=placeholder;Encrypt=True;")]
    [InlineData("Server=127.0.0.1,14330;Database=AeroZoneDb;User Id=example;Password=placeholder;Encrypt=False;")]
    public void LocalGuardRejectsUnsafeTargetsBeforeOpeningSql(string connectionString)
    {
        Assert.Throws<InvalidOperationException>(() => DevelopmentDatabase.RequireLocalTarget(connectionString));
    }

    [SqlServerFact, Trait("Category", "SqlServer")]
    public Task InitialCreateAndRepeatedSeedPreserveFixturesAndUserEdits() =>
        InNewDatabaseAsync(async (db, _) =>
        {
            Assert.Single(await db.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());
            await SeedAsync(db);
            var hasher = new PasswordHasher();
            var verifier = new DatabaseVerifier(hasher);
            var first = new StringWriter();
            await verifier.VerifyAsync(db, first, fixtures: true);

            var originalStamps = await db.Users.OrderBy(x => x.Id).Select(x => new { x.SecurityStamp, x.PasswordHash }).ToListAsync();
            var originalAudit = await db.AuditLogs.OrderBy(x => x.Id).Select(x => new
            {
                x.Id, x.Action, x.ActorRole, x.ActorBranchId, x.EntityType, x.EntityId, x.CreatedAt, x.NewValues, x.CorrelationId
            }).ToListAsync();
            Assert.All(originalAudit, audit => Assert.Equal("System", audit.ActorRole));
            await SeedAsync(db);
            var second = new StringWriter();
            await verifier.VerifyAsync(db, second, fixtures: true);
            Assert.Equal(first.ToString(), second.ToString());
            Assert.Equal(originalStamps, await db.Users.OrderBy(x => x.Id).Select(x => new { x.SecurityStamp, x.PasswordHash }).ToListAsync());
            Assert.Equal(originalAudit, await db.AuditLogs.OrderBy(x => x.Id).Select(x => new
            {
                x.Id, x.Action, x.ActorRole, x.ActorBranchId, x.EntityType, x.EntityId, x.CreatedAt, x.NewValues, x.CorrelationId
            }).ToListAsync());

            var user = await db.Users.SingleAsync(x => x.Username == "customer1");
            Assert.True(hasher.Verify("123456", user.PasswordHash!));
            user.PasswordHash = hasher.Hash("fixture-new-password");
            user.SecurityStamp = new string('A', 64);
            user.IsActive = false;
            var expectedHash = user.PasswordHash;
            var customer = await db.Customers.SingleAsync(x => x.UserId == user.Id);
            customer.TotalPoints += 17;
            var changedTierId = (await db.MembershipTiers.SingleAsync(x => x.Name == "Bạc")).Id;
            customer.MembershipTierId = changedTierId;
            var openingId = (await db.PointTransactions.SingleAsync(x => x.CustomerId == customer.Id)).Id;
            db.PointTransactions.Add(new PointTransaction
            {
                CustomerId = customer.Id, Kind = PointTransactionKind.Manual, Points = 17, Reason = "Isolated test",
                AdjustmentKey = "test:manual", CreatedAt = customer.CreatedAt
            });
            (await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent")).Value = "35";
            (await db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 360)).PricePerHour = 81000;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await SeedAsync(db);
            db.ChangeTracker.Clear();

            var saved = await db.Users.SingleAsync(x => x.Username == "customer1");
            Assert.Equal(expectedHash, saved.PasswordHash);
            Assert.True(hasher.Verify("fixture-new-password", saved.PasswordHash!));
            Assert.Equal(new string('A', 64), saved.SecurityStamp);
            Assert.False(saved.IsActive);
            var savedCustomer = await db.Customers.SingleAsync(x => x.UserId == saved.Id);
            Assert.Equal(1617, savedCustomer.TotalPoints);
            Assert.Equal(changedTierId, savedCustomer.MembershipTierId);
            Assert.Equal(1600, (await db.PointTransactions.SingleAsync(x => x.Id == openingId)).Points);
            Assert.Equal("35", (await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent")).Value);
            Assert.Equal(81000m, (await db.PriceRules.SingleAsync(x => x.DayType == DayType.Weekday && x.StartMinute == 360)).PricePerHour);
            Assert.Equal(21, await db.AuditLogs.CountAsync());
            await verifier.VerifyAsync(db, TextWriter.Null, fixtures: false);
        });

    [SqlServerFact, Trait("Category", "SqlServer")]
    public Task ConflictingFixtureContactRollsBackTheEntireSeed() =>
        InNewDatabaseAsync(async (db, _) =>
        {
            var otherTier = new MembershipTier { Name = "Existing tier", MinPoints = 100, DiscountPercent = 0 };
            db.MembershipTiers.Add(otherTier);
            await db.SaveChangesAsync();
            db.Customers.Add(new Customer
            {
                MembershipTierId = otherTier.Id, FullName = "Unlinked profile", Email = "customer2@example.invalid",
                CreatedAt = new DateTime(2026, 11, 30, 8, 0, 0), IsActive = true
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db));
            Assert.Equal("A fixture contact is already used by another profile.", exception.Message);
            db.ChangeTracker.Clear();
            Assert.Equal(0, await db.Branches.CountAsync());
            Assert.Equal(0, await db.Users.CountAsync());
            Assert.Equal(0, await db.AuditLogs.CountAsync());
            Assert.Equal(0, await db.PointTransactions.CountAsync());
            Assert.Equal(otherTier.Id, (await db.Customers.SingleAsync()).MembershipTierId);
        });

    [SqlServerFact, Trait("Category", "SqlServer")]
    public Task ContractChecksAndFilteredUniquenessAreEnforcedBySqlServer() =>
        InNewDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var branchId = await db.Branches.Select(x => x.Id).FirstAsync();
            var customerId = await db.Customers.Where(x => x.UserId != null).Select(x => x.Id).FirstAsync();
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.Branches WHERE Id={branchId}"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlRawAsync("UPDATE dbo.Users SET PasswordHash=NULL WHERE Username='staff1_1'"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.Customers SET PhoneVerifiedAt=NULL, EmailVerifiedAt=NULL WHERE Id={customerId}"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlRawAsync(
                """
                UPDATE dbo.Customers SET Email=N'customer1@example.invalid'
                WHERE UserId=(SELECT Id FROM dbo.Users WHERE Username='customer2');
                """), 2601, 2627);
            await RejectAsync(() => db.Database.ExecuteSqlRawAsync(
                """
                INSERT dbo.Customers (MembershipTierId,FullName,TotalPoints,IsActive,IsWalkIn,CreatedAt)
                SELECT MembershipTierId, N'Duplicate walk-in', 0, 1, 1, CreatedAt FROM dbo.Customers WHERE IsWalkIn=1;
                """), 2601, 2627);

            var now = new DateTime(2026, 11, 30, 8, 0, 0);
            var booking = new Booking
            {
                BookingCode = "AZ-004-CONTACT", CourtId = await db.Courts.Select(x => x.Id).FirstAsync(),
                CustomerId = customerId, StartTime = now.AddDays(1), EndTime = now.AddDays(1).AddHours(1), CreatedAt = now,
                CreatedByUserId = await db.Users.Where(x => x.Username == "customer1").Select(x => x.Id).SingleAsync(),
                DepositPercentSnapshot = 30, DepositDeadlineHoursSnapshot = 2, FreeCancelHoursSnapshot = 24,
                NoShowGraceMinutesSnapshot = 30, BankTransferGraceMinutesSnapshot = 10, PriceRevision = 1,
                BookingType = BookingType.Single, Channel = BookingChannel.Online, Status = BookingStatus.Confirmed,
                ContactName = "Isolated test"
            };
            db.Bookings.Add(booking);
            await RejectAsync(() => db.SaveChangesAsync(), 547);
            booking.ContactPhone = "0900000010";
            await db.SaveChangesAsync();

            var challenge = new VerificationChallenge
            {
                Channel = VerificationChannel.Email, Purpose = VerificationPurpose.Register,
                Destination = "otp@example.invalid", FlowHash = new string('A', 64), OperationHash = new string('B', 64),
                CodeHash = new string('C', 64), KeyVersion = "test-version", CreatedAt = now,
                SentAt = now, ExpiresAt = now.AddMinutes(15), NextResendAt = now.AddSeconds(30)
            };
            db.VerificationChallenges.Add(challenge);
            await db.SaveChangesAsync();
            Assert.NotEmpty(challenge.RowVersion);
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.VerificationChallenges SET FailedAttempts=5 WHERE Id={challenge.Id}"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.VerificationChallenges SET ConsumedAt=ExpiresAt WHERE Id={challenge.Id}"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.VerificationChallenges SET NextResendAt=DATEADD(second,29,SentAt) WHERE Id={challenge.Id}"), 547);
            await RejectAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT dbo.VerificationChallenges (Destination,Channel,Purpose,FlowHash,OperationHash,CodeHash,
                    KeyVersion,CreatedAt,SentAt,ExpiresAt,NextResendAt,FailedAttempts)
                SELECT Destination,Channel,Purpose,FlowHash,OperationHash,CodeHash,
                    KeyVersion,CreatedAt,SentAt,ExpiresAt,NextResendAt,FailedAttempts
                FROM dbo.VerificationChallenges WHERE Id={challenge.Id};
                """), 2601, 2627);
        });

    [SqlServerFact, Trait("Category", "SqlServer")]
    public Task BigintIdentitiesAndRowVersionWorkOnSqlServer() =>
        InNewDatabaseAsync(async (db, options) =>
        {
            await SeedAsync(db);
            var branch = await db.Branches.FirstAsync();
            var previous = branch.RowVersion.ToArray();
            await using var second = new AppDbContext(options);
            var stale = await second.Branches.SingleAsync(x => x.Id == branch.Id);
            branch.Address = "Fresh edit";
            await db.SaveChangesAsync();
            Assert.False(previous.SequenceEqual(branch.RowVersion));
            stale.Address = "Stale edit";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

            await db.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('dbo.BankTransactions', RESEED, 2147483648) WITH NO_INFOMSGS");
            await db.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('dbo.AuditLogs', RESEED, 2147483648) WITH NO_INFOMSGS");
            var bank = new BankTransaction
            {
                Provider = "fake", ProviderTxnId = "isolated", AccountNumber = "fixture",
                PayloadHash = new string('F', 64), Amount = 1000, IsIncoming = true, Status = BankTxnStatus.Received,
                TransactionTime = branch.CreatedAt, ReceivedAt = branch.CreatedAt
            };
            var audit = new AuditLog
            {
                Username = "System", ActorRole = "System", Action = "Test", EntityType = "Test", Outcome = AuditOutcome.Succeeded,
                CorrelationId = Guid.NewGuid().ToString("N"), CreatedAt = branch.CreatedAt
            };
            db.AddRange(bank, audit);
            await db.SaveChangesAsync();
            Assert.True(bank.Id > int.MaxValue);
            Assert.True(audit.Id > int.MaxValue);
        });

    private static async Task SeedAsync(AppDbContext db)
    {
        await new DatabaseSeeder(new VietnamClock(TimeProvider.System), new PasswordHasher()).SeedAsync(db);
        db.ChangeTracker.Clear();
    }

    private static async Task RejectAsync(Func<Task> action, params int[] sqlErrors)
    {
        var error = await Record.ExceptionAsync(action);
        var sql = (error as SqlException) ?? ((error as DbUpdateException)?.InnerException as SqlException);
        Assert.NotNull(sql);
        Assert.Contains(sql.Number, sqlErrors);
    }

    private static async Task InNewDatabaseAsync(Func<AppDbContext, DbContextOptions<AppDbContext>, Task> test)
    {
        var template = DevelopmentDatabase.RequireLocalTarget(Environment.GetEnvironmentVariable("AEROZONE_SQL_TEST_CONNECTION"));
        var name = $"AeroZoneDb_Test_{Guid.NewGuid():N}";
        template.InitialCatalog = name;
        var target = DevelopmentDatabase.RequireLocalTarget(template.ConnectionString, testDatabase: true);
        target.Pooling = false;
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(target.ConnectionString).Options;
        var admin = new SqlConnectionStringBuilder(target.ConnectionString) { InitialCatalog = "master", Pooling = false };
        await using var connection = new SqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await DevelopmentDatabase.CheckEngineAsync(connection);
        await using var command = connection.CreateCommand();
        // The name is generated locally and validated against the test-only database pattern above.
        command.CommandText = $"CREATE DATABASE [{name}];";
        await command.ExecuteNonQueryAsync();
        command.CommandText = "SELECT database_id FROM sys.databases WHERE name=@name;";
        command.Parameters.AddWithValue("@name", name);
        var ownedId = (int)(await command.ExecuteScalarAsync())!;
        try
        {
            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();
            await test(db, options);
        }
        finally
        {
            command.Parameters.AddWithValue("@id", ownedId);
            command.CommandText = $"IF DB_ID(@name)=@id DROP DATABASE [{name}];";
            await command.ExecuteNonQueryAsync();
        }
    }
}
