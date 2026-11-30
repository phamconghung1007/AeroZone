using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", table =>
        {
            table.HasCheckConstraint("CK_Customers_TotalPoints", "[TotalPoints] >= 0");
            table.HasCheckConstraint("CK_Customers_WalkIn",
                """
                ([IsWalkIn] = 1 AND [PhoneNumber] IS NULL AND [Email] IS NULL AND [UserId] IS NULL AND [OriginBranchId] IS NULL
                    AND [TotalPoints] = 0 AND [IsActive] = 1)
                OR ([IsWalkIn] = 0 AND ([PhoneNumber] IS NOT NULL OR [Email] IS NOT NULL))
                """);
            table.HasCheckConstraint("CK_Customers_ContactFormat",
                """
                ([PhoneNumber] IS NULL OR (DATALENGTH([PhoneNumber]) = 10 AND LEN([PhoneNumber]) = 10
                    AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 LIKE '0%'
                    AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))
                AND ([Email] IS NULL OR LEN(LTRIM(RTRIM([Email]))) > 0)
                """);
            table.HasCheckConstraint("CK_Customers_VerifiedContact",
                """
                ([UserId] IS NULL OR [PhoneVerifiedAt] IS NOT NULL OR [EmailVerifiedAt] IS NOT NULL)
                AND ([PhoneVerifiedAt] IS NULL OR ([PhoneNumber] IS NOT NULL AND [PhoneVerifiedAt] >= [CreatedAt]))
                AND ([EmailVerifiedAt] IS NULL OR ([Email] IS NOT NULL AND [EmailVerifiedAt] >= [CreatedAt]))
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_Customers");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(Customer.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.UserId)
            .HasColumnName(nameof(Customer.UserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.MembershipTierId)
            .HasColumnName(nameof(Customer.MembershipTierId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.OriginBranchId)
            .HasColumnName(nameof(Customer.OriginBranchId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.CreatedByUserId)
            .HasColumnName(nameof(Customer.CreatedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.FullName)
            .HasColumnName(nameof(Customer.FullName)).HasColumnType("nvarchar(100)").IsRequired().HasMaxLength(100).IsUnicode();
        builder.Property(x => x.PhoneNumber)
            .HasColumnName(nameof(Customer.PhoneNumber)).HasColumnType("varchar(20)").IsRequired(false).HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Email)
            .HasColumnName(nameof(Customer.Email)).HasColumnType("nvarchar(254)").IsRequired(false).HasMaxLength(254).IsUnicode()
            .UseCollation("Latin1_General_100_CI_AS");
        builder.Property(x => x.PhoneVerifiedAt)
            .HasColumnName(nameof(Customer.PhoneVerifiedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.EmailVerifiedAt)
            .HasColumnName(nameof(Customer.EmailVerifiedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.TotalPoints)
            .HasColumnName(nameof(Customer.TotalPoints)).HasColumnType("int").IsRequired();
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(Customer.IsActive)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.IsWalkIn)
            .HasColumnName(nameof(Customer.IsWalkIn)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(Customer.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(Customer.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<User>().WithOne().HasForeignKey<Customer>(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Customers_Users_UserId");
        builder.HasOne<MembershipTier>().WithMany().HasForeignKey(x => x.MembershipTierId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Customers_MembershipTiers_MembershipTierId");
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.OriginBranchId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Customers_Branches_OriginBranchId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Customers_Users_CreatedByUserId");

        builder.HasIndex(x => x.PhoneNumber).HasDatabaseName("UX_Customers_PhoneNumber").IsUnique()
            .HasFilter("[PhoneNumber] IS NOT NULL");
        builder.HasIndex(x => x.Email).HasDatabaseName("UX_Customers_Email").IsUnique()
            .HasFilter("[Email] IS NOT NULL");
        builder.HasIndex(x => x.UserId).HasDatabaseName("UX_Customers_UserId").IsUnique()
            .HasFilter("[UserId] IS NOT NULL");
        builder.HasIndex(x => x.IsWalkIn).HasDatabaseName("UX_Customers_IsWalkIn").IsUnique()
            .HasFilter("[IsWalkIn] = 1");
        builder.HasIndex(x => new { x.OriginBranchId, x.IsActive }).HasDatabaseName("IX_Customers_OriginBranchId_IsActive");
        builder.HasIndex(x => x.FullName).HasDatabaseName("IX_Customers_FullName");
    }
}
