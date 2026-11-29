using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class BookingCodeSequenceConfiguration : IEntityTypeConfiguration<BookingCodeSequence>
{
    public void Configure(EntityTypeBuilder<BookingCodeSequence> builder)
    {
        builder.ToTable("BookingCodeSequences", table =>
        {
            table.HasCheckConstraint("CK_BookingCodeSequences_LastSequence", "[LastSequence] BETWEEN 1 AND 999999999");
        });
        builder.HasKey(x => x.BookingDate).HasName("PK_BookingCodeSequences");

        builder.Property(x => x.BookingDate)
            .HasColumnName(nameof(BookingCodeSequence.BookingDate)).HasColumnType("date").IsRequired().ValueGeneratedNever();
        builder.Property(x => x.LastSequence)
            .HasColumnName(nameof(BookingCodeSequence.LastSequence)).HasColumnType("int").IsRequired();
    }
}
