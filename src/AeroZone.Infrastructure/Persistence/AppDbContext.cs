using AeroZone.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace AeroZone.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Court> Courts => Set<Court>();
    public DbSet<User> Users => Set<User>();
    public DbSet<MembershipTier> MembershipTiers => Set<MembershipTier>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<PriceRule> PriceRules => Set<PriceRule>();
    public DbSet<FixedSchedule> FixedSchedules => Set<FixedSchedule>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<BookingPriceDetail> BookingPriceDetails => Set<BookingPriceDetail>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<RefundRequest> RefundRequests => Set<RefundRequest>();
    public DbSet<PointTransaction> PointTransactions => Set<PointTransaction>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<BookingCodeSequence> BookingCodeSequences => Set<BookingCodeSequence>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<VerificationChallenge> VerificationChallenges => Set<VerificationChallenge>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Define the physical index set explicitly in the table configurations.
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
