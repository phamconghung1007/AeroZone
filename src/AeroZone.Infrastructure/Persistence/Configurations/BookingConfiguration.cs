using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("Bookings", table =>
        {
            table.HasCheckConstraint("CK_Bookings_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Pending', 'Confirmed', 'CheckedIn', 'Completed', 'Cancelled', 'NoShow')");
            table.HasCheckConstraint("CK_Bookings_BookingType", "DATALENGTH([BookingType]) = LEN([BookingType]) AND [BookingType] COLLATE Latin1_General_100_BIN2 IN ('Single', 'Fixed', 'WalkIn')");
            table.HasCheckConstraint("CK_Bookings_Channel", "DATALENGTH([Channel]) = LEN([Channel]) AND [Channel] COLLATE Latin1_General_100_BIN2 IN ('Counter', 'Online', 'System')");
            table.HasCheckConstraint("CK_Bookings_PriceRevision", "[PriceRevision] >= 1");
            table.HasCheckConstraint("CK_Bookings_Slot",
                """
                [EndTime] > [StartTime]
                AND DATEPART(second, [StartTime]) = 0 AND DATEPART(minute, [StartTime]) IN (0, 30)
                AND DATEPART(second, [EndTime]) = 0 AND DATEPART(minute, [EndTime]) IN (0, 30)
                AND DATEPART(hour, [StartTime]) >= 6
                AND (DATEDIFF(day, [StartTime], [EndTime]) = 0
                     OR (DATEDIFF(day, [StartTime], [EndTime]) = 1 AND CONVERT(time(0), [EndTime]) = '00:00:00'))
                AND DATEDIFF_BIG(minute, [StartTime], [EndTime]) BETWEEN 60 AND 1080
                """);
            table.HasCheckConstraint("CK_Bookings_Amounts",
                """
                [OriginalAmount] >= 0 AND [FinalAmount] BETWEEN 0 AND [OriginalAmount]
                AND [DepositAmount] BETWEEN 0 AND [FinalAmount] AND [PaidAmount] >= 0
                """);
            table.HasCheckConstraint("CK_Bookings_PolicySnapshot",
                """
                [DiscountPercent] BETWEEN 0 AND 100 AND [DepositPercentSnapshot] BETWEEN 0 AND 100
                AND [DepositDeadlineHoursSnapshot] BETWEEN 1 AND 24 AND [FreeCancelHoursSnapshot] BETWEEN 1 AND 168
                AND [NoShowGraceMinutesSnapshot] BETWEEN 0 AND 120 AND [BankTransferGraceMinutesSnapshot] BETWEEN 0 AND 60
                """);
            table.HasCheckConstraint("CK_Bookings_TypeAndChannel",
                """
                ([BookingType] = 'Fixed' AND [FixedScheduleId] IS NOT NULL AND [Channel] = 'System')
                OR ([BookingType] = 'WalkIn' AND [FixedScheduleId] IS NULL AND [Channel] = 'Counter' AND [DepositAmount] = 0)
                OR ([BookingType] = 'Single' AND [FixedScheduleId] IS NULL AND [Channel] IN ('Counter', 'Online'))
                """);
            table.HasCheckConstraint("CK_Bookings_PayRefSnapshot",
                """
                ([PayRef] IS NULL AND [BankBinSnapshot] IS NULL AND [BankAccountNumberSnapshot] IS NULL AND [BankAccountNameSnapshot] IS NULL AND [BankNameSnapshot] IS NULL)
                OR ([PayRef] IS NOT NULL AND [BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL AND [BankAccountNameSnapshot] IS NOT NULL AND [BankNameSnapshot] IS NOT NULL
                    AND [Channel] = 'Online' AND DATALENGTH([PayRef]) = 10 AND LEN([PayRef]) = 10
                    AND LEFT([PayRef], 2) COLLATE Latin1_General_100_BIN2 = 'AZ'
                    AND SUBSTRING([PayRef], 3, 8) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'
                    AND DATALENGTH([BankBinSnapshot]) = 6 AND LEN([BankBinSnapshot]) = 6 AND [BankBinSnapshot] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'
                    AND LEN(LTRIM(RTRIM([BankAccountNumberSnapshot]))) > 0)
                """);
            table.HasCheckConstraint("CK_Bookings_Deadlines",
                """
                (([DepositDeadlineAt] IS NULL AND [HoldExpiresAt] IS NULL
                      AND ([Channel] <> 'Online' OR [Status] <> 'Pending'))
                 OR ([DepositDeadlineAt] IS NOT NULL AND [HoldExpiresAt] IS NOT NULL AND [Channel] = 'Online'
                     AND [CreatedAt] <= [DepositDeadlineAt] AND [DepositDeadlineAt] <= [HoldExpiresAt]
                     AND [HoldExpiresAt] <= [StartTime]))
                """);
            table.HasCheckConstraint("CK_Bookings_StateTimestamps",
                """
                ([Status] <> 'Cancelled' OR ([CancelledAt] IS NOT NULL AND [CancelReason] IS NOT NULL
                    AND LEN(LTRIM(RTRIM([CancelReason]))) > 0))
                AND ([Status] NOT IN ('CheckedIn', 'Completed') OR [CheckedInAt] IS NOT NULL)
                AND ([Status] <> 'Completed' OR [CompletedAt] IS NOT NULL)
                AND ([UpdatedAt] IS NULL OR [UpdatedAt] >= [CreatedAt])
                AND ([CancelledAt] IS NULL OR [CancelledAt] >= [CreatedAt])
                AND ([CheckedInAt] IS NULL OR [CheckedInAt] >= [CreatedAt])
                AND ([CompletedAt] IS NULL OR [CompletedAt] >= [CreatedAt])
                """);
            table.HasCheckConstraint("CK_Bookings_Creator", "[CreatedByUserId] IS NOT NULL OR [Channel] = 'System'");
            table.HasCheckConstraint("CK_Bookings_ContactSnapshot",
                """
                LEN(LTRIM(RTRIM([ContactName]))) > 0
                AND (([Channel] <> 'Online' AND [ContactPhone] IS NULL)
                    OR ([ContactPhone] IS NOT NULL AND DATALENGTH([ContactPhone]) = 10 AND LEN([ContactPhone]) = 10
                        AND [ContactPhone] COLLATE Latin1_General_100_BIN2 LIKE '0%'
                        AND [ContactPhone] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_Bookings");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(Booking.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BookingCode)
            .HasColumnName(nameof(Booking.BookingCode)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.CourtId)
            .HasColumnName(nameof(Booking.CourtId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.CustomerId)
            .HasColumnName(nameof(Booking.CustomerId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.FixedScheduleId)
            .HasColumnName(nameof(Booking.FixedScheduleId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.StartTime)
            .HasColumnName(nameof(Booking.StartTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.EndTime)
            .HasColumnName(nameof(Booking.EndTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.OriginalAmount)
            .HasColumnName(nameof(Booking.OriginalAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.DiscountPercent)
            .HasColumnName(nameof(Booking.DiscountPercent)).HasColumnType("decimal(5,2)").IsRequired().HasPrecision(5, 2);
        builder.Property(x => x.FinalAmount)
            .HasColumnName(nameof(Booking.FinalAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.DepositAmount)
            .HasColumnName(nameof(Booking.DepositAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.PaidAmount)
            .HasColumnName(nameof(Booking.PaidAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.DepositPercentSnapshot)
            .HasColumnName(nameof(Booking.DepositPercentSnapshot)).HasColumnType("decimal(5,2)").IsRequired().HasPrecision(5, 2);
        builder.Property(x => x.DepositDeadlineHoursSnapshot)
            .HasColumnName(nameof(Booking.DepositDeadlineHoursSnapshot)).HasColumnType("int").IsRequired();
        builder.Property(x => x.FreeCancelHoursSnapshot)
            .HasColumnName(nameof(Booking.FreeCancelHoursSnapshot)).HasColumnType("int").IsRequired();
        builder.Property(x => x.NoShowGraceMinutesSnapshot)
            .HasColumnName(nameof(Booking.NoShowGraceMinutesSnapshot)).HasColumnType("int").IsRequired();
        builder.Property(x => x.BankTransferGraceMinutesSnapshot)
            .HasColumnName(nameof(Booking.BankTransferGraceMinutesSnapshot)).HasColumnType("int").IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName(nameof(Booking.Status)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.BookingType)
            .HasColumnName(nameof(Booking.BookingType)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.Channel)
            .HasColumnName(nameof(Booking.Channel)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.PayRef)
            .HasColumnName(nameof(Booking.PayRef)).HasColumnType("varchar(10)").IsRequired(false).HasMaxLength(10).IsUnicode(false);
        builder.Property(x => x.BankBinSnapshot)
            .HasColumnName(nameof(Booking.BankBinSnapshot)).HasColumnType("varchar(6)").IsRequired(false).HasMaxLength(6).IsUnicode(false);
        builder.Property(x => x.BankAccountNumberSnapshot)
            .HasColumnName(nameof(Booking.BankAccountNumberSnapshot)).HasColumnType("varchar(30)").IsRequired(false).HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.BankAccountNameSnapshot)
            .HasColumnName(nameof(Booking.BankAccountNameSnapshot)).HasColumnType("nvarchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode();
        builder.Property(x => x.BankNameSnapshot)
            .HasColumnName(nameof(Booking.BankNameSnapshot)).HasColumnType("nvarchar(50)").IsRequired(false).HasMaxLength(50).IsUnicode();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(Booking.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.CreatedByUserId)
            .HasColumnName(nameof(Booking.CreatedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.UpdatedAt)
            .HasColumnName(nameof(Booking.UpdatedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.CancelledAt)
            .HasColumnName(nameof(Booking.CancelledAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.CancelReason)
            .HasColumnName(nameof(Booking.CancelReason)).HasColumnType("nvarchar(250)").IsRequired(false).HasMaxLength(250).IsUnicode();
        builder.Property(x => x.ContactName)
            .HasColumnName(nameof(Booking.ContactName)).HasColumnType("nvarchar(100)").IsRequired().HasMaxLength(100).IsUnicode();
        builder.Property(x => x.ContactPhone)
            .HasColumnName(nameof(Booking.ContactPhone)).HasColumnType("varchar(20)").IsRequired(false).HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Notes)
            .HasColumnName(nameof(Booking.Notes)).HasColumnType("nvarchar(500)").IsRequired(false).HasMaxLength(500).IsUnicode();
        builder.Property(x => x.PriceRevision)
            .HasColumnName(nameof(Booking.PriceRevision)).HasColumnType("int").IsRequired();
        builder.Property(x => x.DepositDeadlineAt)
            .HasColumnName(nameof(Booking.DepositDeadlineAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.HoldExpiresAt)
            .HasColumnName(nameof(Booking.HoldExpiresAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.CheckedInAt)
            .HasColumnName(nameof(Booking.CheckedInAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.CompletedAt)
            .HasColumnName(nameof(Booking.CompletedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(Booking.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Court>().WithMany().HasForeignKey(x => x.CourtId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Bookings_Courts_CourtId");
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Bookings_Customers_CustomerId");
        builder.HasOne<FixedSchedule>().WithMany().HasForeignKey(x => x.FixedScheduleId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Bookings_FixedSchedules_FixedScheduleId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Bookings_Users_CreatedByUserId");

        builder.HasIndex(x => x.BookingCode).HasDatabaseName("UX_Bookings_BookingCode").IsUnique();
        builder.HasIndex(x => x.PayRef).HasDatabaseName("UX_Bookings_PayRef").IsUnique()
            .HasFilter("[PayRef] IS NOT NULL");
        builder.HasIndex(x => new { x.FixedScheduleId, x.StartTime }).HasDatabaseName("UX_Bookings_FixedScheduleId_StartTime").IsUnique()
            .HasFilter("[FixedScheduleId] IS NOT NULL");
        builder.HasIndex(x => new { x.CourtId, x.StartTime }).HasDatabaseName("IX_Bookings_CourtId_StartTime")
            .IncludeProperties(x => new { x.EndTime, x.Status });
        builder.HasIndex(x => new { x.CustomerId, x.Status, x.Channel }).HasDatabaseName("IX_Bookings_CustomerId_Status_Channel");
        builder.HasIndex(x => new { x.CustomerId, x.StartTime }).HasDatabaseName("IX_Bookings_CustomerId_StartTime");
        builder.HasIndex(x => new { x.Status, x.HoldExpiresAt }).HasDatabaseName("IX_Bookings_Status_HoldExpiresAt");
        builder.HasIndex(x => new { x.Status, x.StartTime }).HasDatabaseName("IX_Bookings_Status_StartTime");
        builder.HasIndex(x => new { x.BankBinSnapshot, x.BankAccountNumberSnapshot }).HasDatabaseName("IX_Bookings_BankBinSnapshot_BankAccountNumberSnapshot")
            .HasFilter("[BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL");
    }
}
