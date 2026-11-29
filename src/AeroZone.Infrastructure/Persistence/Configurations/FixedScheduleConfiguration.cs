using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class FixedScheduleConfiguration : IEntityTypeConfiguration<FixedSchedule>
{
    public void Configure(EntityTypeBuilder<FixedSchedule> builder)
    {
        builder.ToTable("FixedSchedules", table =>
        {
            table.HasCheckConstraint("CK_FixedSchedules_DayOfWeek", "[DayOfWeek] BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_FixedSchedules_Dates", "[StartDate] <= [EndDate]");
            table.HasCheckConstraint("CK_FixedSchedules_Slot",
                """
                [StartMinute] >= 360 AND [StartMinute] < [EndMinute] AND [EndMinute] <= 1440
                AND [StartMinute] % 30 = 0 AND [EndMinute] % 30 = 0
                AND ([EndMinute] - [StartMinute]) BETWEEN 60 AND 1080
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_FixedSchedules");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(FixedSchedule.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.CourtId)
            .HasColumnName(nameof(FixedSchedule.CourtId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.CustomerId)
            .HasColumnName(nameof(FixedSchedule.CustomerId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.DayOfWeek)
            .HasColumnName(nameof(FixedSchedule.DayOfWeek)).HasColumnType("int").IsRequired().HasConversion<int>();
        builder.Property(x => x.StartMinute)
            .HasColumnName(nameof(FixedSchedule.StartMinute)).HasColumnType("int").IsRequired();
        builder.Property(x => x.EndMinute)
            .HasColumnName(nameof(FixedSchedule.EndMinute)).HasColumnType("int").IsRequired();
        builder.Property(x => x.StartDate)
            .HasColumnName(nameof(FixedSchedule.StartDate)).HasColumnType("date").IsRequired();
        builder.Property(x => x.EndDate)
            .HasColumnName(nameof(FixedSchedule.EndDate)).HasColumnType("date").IsRequired();
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(FixedSchedule.IsActive)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.CreatedByUserId)
            .HasColumnName(nameof(FixedSchedule.CreatedByUserId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(FixedSchedule.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(FixedSchedule.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Court>().WithMany().HasForeignKey(x => x.CourtId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_FixedSchedules_Courts_CourtId");
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_FixedSchedules_Customers_CustomerId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_FixedSchedules_Users_CreatedByUserId");

        builder.HasIndex(x => new { x.CourtId, x.DayOfWeek, x.IsActive }).HasDatabaseName("IX_FixedSchedules_CourtId_DayOfWeek_IsActive");
        builder.HasIndex(x => x.CustomerId).HasDatabaseName("IX_FixedSchedules_CustomerId");
    }
}
