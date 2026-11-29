using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class BookingPriceDetailConfiguration : IEntityTypeConfiguration<BookingPriceDetail>
{
    public void Configure(EntityTypeBuilder<BookingPriceDetail> builder)
    {
        builder.ToTable("BookingPriceDetails", table =>
        {
            table.HasCheckConstraint("CK_BookingPriceDetails_Revision", "[Revision] >= 1");
            table.HasCheckConstraint("CK_BookingPriceDetails_Slot",
                """
                DATEPART(second, [StartTime]) = 0 AND DATEPART(minute, [StartTime]) IN (0, 30)
                AND DATEPART(second, [EndTime]) = 0 AND DATEPART(minute, [EndTime]) IN (0, 30)
                AND DATEDIFF_BIG(minute, [StartTime], [EndTime]) = 30
                """);
            table.HasCheckConstraint("CK_BookingPriceDetails_Amount", "[PricePerHour] BETWEEN 0 AND 100000000 AND [Amount] = [PricePerHour] / 2.0");
        });
        builder.HasKey(x => x.Id).HasName("PK_BookingPriceDetails");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(BookingPriceDetail.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BookingId)
            .HasColumnName(nameof(BookingPriceDetail.BookingId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.StartTime)
            .HasColumnName(nameof(BookingPriceDetail.StartTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.EndTime)
            .HasColumnName(nameof(BookingPriceDetail.EndTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.PricePerHour)
            .HasColumnName(nameof(BookingPriceDetail.PricePerHour)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.Amount)
            .HasColumnName(nameof(BookingPriceDetail.Amount)).HasColumnType("decimal(18,1)").IsRequired().HasPrecision(18, 1);
        builder.Property(x => x.Revision)
            .HasColumnName(nameof(BookingPriceDetail.Revision)).HasColumnType("int").IsRequired();
        builder.Property(x => x.IsCurrent)
            .HasColumnName(nameof(BookingPriceDetail.IsCurrent)).HasColumnType("bit").IsRequired();

        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_BookingPriceDetails_Bookings_BookingId");

        builder.HasIndex(x => new { x.BookingId, x.Revision, x.StartTime }).HasDatabaseName("UX_BookingPriceDetails_BookingId_Revision_StartTime").IsUnique();
        builder.HasIndex(x => new { x.BookingId, x.StartTime }).HasDatabaseName("UX_BookingPriceDetails_BookingId_StartTime").IsUnique()
            .HasFilter("[IsCurrent] = 1");
    }
}
