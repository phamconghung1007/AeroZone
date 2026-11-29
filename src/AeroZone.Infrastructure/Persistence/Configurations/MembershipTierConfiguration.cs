using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class MembershipTierConfiguration : IEntityTypeConfiguration<MembershipTier>
{
    public void Configure(EntityTypeBuilder<MembershipTier> builder)
    {
        builder.ToTable("MembershipTiers", table =>
        {
            table.HasCheckConstraint("CK_MembershipTiers_MinPoints", "[MinPoints] >= 0");
            table.HasCheckConstraint("CK_MembershipTiers_DiscountPercent", "[DiscountPercent] BETWEEN 0 AND 100");
        });
        builder.HasKey(x => x.Id).HasName("PK_MembershipTiers");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(MembershipTier.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.Name)
            .HasColumnName(nameof(MembershipTier.Name)).HasColumnType("nvarchar(50)").IsRequired().HasMaxLength(50).IsUnicode();
        builder.Property(x => x.MinPoints)
            .HasColumnName(nameof(MembershipTier.MinPoints)).HasColumnType("int").IsRequired();
        builder.Property(x => x.DiscountPercent)
            .HasColumnName(nameof(MembershipTier.DiscountPercent)).HasColumnType("decimal(5,2)").IsRequired().HasPrecision(5, 2);
        builder.Property(x => x.Description)
            .HasColumnName(nameof(MembershipTier.Description)).HasColumnType("nvarchar(250)").IsRequired(false).HasMaxLength(250).IsUnicode();
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(MembershipTier.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasIndex(x => x.Name).HasDatabaseName("UX_MembershipTiers_Name").IsUnique();
        builder.HasIndex(x => x.MinPoints).HasDatabaseName("UX_MembershipTiers_MinPoints").IsUnique();
    }
}
