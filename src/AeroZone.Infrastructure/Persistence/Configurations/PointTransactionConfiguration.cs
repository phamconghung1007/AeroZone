using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class PointTransactionConfiguration : IEntityTypeConfiguration<PointTransaction>
{
    public void Configure(EntityTypeBuilder<PointTransaction> builder)
    {
        builder.ToTable("PointTransactions", table =>
        {
            table.HasCheckConstraint("CK_PointTransactions_Kind", "DATALENGTH([Kind]) = LEN([Kind]) AND [Kind] COLLATE Latin1_General_100_BIN2 IN ('Opening', 'Award', 'Adjustment', 'Manual')");
            table.HasCheckConstraint("CK_PointTransactions_Points", "[Points] <> 0");
            table.HasCheckConstraint("CK_PointTransactions_KindSource",
                """
                ([Kind] = 'Award' AND [BookingId] IS NOT NULL AND [Points] > 0)
                OR ([Kind] = 'Adjustment' AND [BookingId] IS NOT NULL)
                OR ([Kind] = 'Opening' AND [BookingId] IS NULL AND [Points] > 0)
                OR ([Kind] = 'Manual' AND [BookingId] IS NULL)
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_PointTransactions");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(PointTransaction.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.CustomerId)
            .HasColumnName(nameof(PointTransaction.CustomerId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.BookingId)
            .HasColumnName(nameof(PointTransaction.BookingId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.Kind)
            .HasColumnName(nameof(PointTransaction.Kind)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.Points)
            .HasColumnName(nameof(PointTransaction.Points)).HasColumnType("int").IsRequired();
        builder.Property(x => x.Reason)
            .HasColumnName(nameof(PointTransaction.Reason)).HasColumnType("nvarchar(250)").IsRequired().HasMaxLength(250).IsUnicode();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(PointTransaction.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.CreatedByUserId)
            .HasColumnName(nameof(PointTransaction.CreatedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.AdjustmentKey)
            .HasColumnName(nameof(PointTransaction.AdjustmentKey)).HasColumnType("varchar(128)").IsRequired().HasMaxLength(128).IsUnicode(false);

        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PointTransactions_Customers_CustomerId");
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PointTransactions_Bookings_BookingId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_PointTransactions_Users_CreatedByUserId");

        builder.HasIndex(x => x.AdjustmentKey).HasDatabaseName("UX_PointTransactions_AdjustmentKey").IsUnique();
        builder.HasIndex(x => x.BookingId, "UX_PointTransactions_BookingId").IsUnique()
            .HasFilter("[Kind] = 'Award' AND [BookingId] IS NOT NULL");
        builder.HasIndex(x => x.CustomerId).HasDatabaseName("UX_PointTransactions_CustomerId").IsUnique()
            .HasFilter("[Kind] = 'Opening'");
        builder.HasIndex(x => new { x.CustomerId, x.CreatedAt }).HasDatabaseName("IX_PointTransactions_CustomerId_CreatedAt");
        builder.HasIndex(x => x.BookingId, "IX_PointTransactions_BookingId");
    }
}
