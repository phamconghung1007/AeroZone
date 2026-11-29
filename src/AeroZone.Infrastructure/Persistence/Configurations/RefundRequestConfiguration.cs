using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class RefundRequestConfiguration : IEntityTypeConfiguration<RefundRequest>
{
    public void Configure(EntityTypeBuilder<RefundRequest> builder)
    {
        builder.ToTable("RefundRequests", table =>
        {
            table.HasCheckConstraint("CK_RefundRequests_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Pending', 'Approved', 'Completed', 'Rejected')");
            table.HasCheckConstraint("CK_RefundRequests_RefundMethod", "[RefundMethod] IS NULL OR (DATALENGTH([RefundMethod]) = LEN([RefundMethod]) AND [RefundMethod] COLLATE Latin1_General_100_BIN2 IN ('Cash', 'BankTransfer'))");
            table.HasCheckConstraint("CK_RefundRequests_Source",
                """
                ([BookingId] IS NOT NULL AND [BankTransactionId] IS NULL)
                OR ([BookingId] IS NULL AND [BankTransactionId] IS NOT NULL)
                """);
            table.HasCheckConstraint("CK_RefundRequests_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_RefundRequests_State",
                """
                ([Status] = 'Pending'
                    AND [ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL
                    AND [ResolvedAt] IS NULL AND [ResolvedByUserId] IS NULL
                    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)
                OR ([Status] = 'Approved'
                    AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL
                    AND [ResolvedAt] IS NULL AND [ResolvedByUserId] IS NULL
                    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)
                OR ([Status] = 'Completed'
                    AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL
                    AND [ResolvedAt] IS NOT NULL AND [ResolvedByUserId] IS NOT NULL
                    AND [RefundMethod] IS NOT NULL AND [ReferenceCode] IS NOT NULL AND [SettledAt] IS NOT NULL
                    AND LEN(LTRIM(RTRIM([ReferenceCode]))) > 0
                    AND (([BookingId] IS NOT NULL AND [PaymentId] IS NOT NULL)
                         OR ([BankTransactionId] IS NOT NULL AND [PaymentId] IS NULL)))
                OR ([Status] = 'Rejected'
                    AND [ResolvedAt] IS NOT NULL AND [ResolvedByUserId] IS NOT NULL
                    AND [ResolutionNote] IS NOT NULL AND LEN(LTRIM(RTRIM([ResolutionNote]))) > 0
                    AND (([ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL) OR ([ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL))
                    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_RefundRequests");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(RefundRequest.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BookingId)
            .HasColumnName(nameof(RefundRequest.BookingId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.BankTransactionId)
            .HasColumnName(nameof(RefundRequest.BankTransactionId)).HasColumnType("bigint").IsRequired(false);
        builder.Property(x => x.Amount)
            .HasColumnName(nameof(RefundRequest.Amount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.Reason)
            .HasColumnName(nameof(RefundRequest.Reason)).HasColumnType("nvarchar(250)").IsRequired().HasMaxLength(250).IsUnicode();
        builder.Property(x => x.Status)
            .HasColumnName(nameof(RefundRequest.Status)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.RequestedAt)
            .HasColumnName(nameof(RefundRequest.RequestedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.RequestedByUserId)
            .HasColumnName(nameof(RefundRequest.RequestedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ApprovedAt)
            .HasColumnName(nameof(RefundRequest.ApprovedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.ApprovedByUserId)
            .HasColumnName(nameof(RefundRequest.ApprovedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ResolvedAt)
            .HasColumnName(nameof(RefundRequest.ResolvedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.ResolvedByUserId)
            .HasColumnName(nameof(RefundRequest.ResolvedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ResolutionNote)
            .HasColumnName(nameof(RefundRequest.ResolutionNote)).HasColumnType("nvarchar(500)").IsRequired(false).HasMaxLength(500).IsUnicode();
        builder.Property(x => x.PaymentId)
            .HasColumnName(nameof(RefundRequest.PaymentId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.RefundMethod)
            .HasColumnName(nameof(RefundRequest.RefundMethod)).HasColumnType("varchar(20)").IsRequired(false).HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.ReferenceCode)
            .HasColumnName(nameof(RefundRequest.ReferenceCode)).HasColumnType("varchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode(false);
        builder.Property(x => x.SettledAt)
            .HasColumnName(nameof(RefundRequest.SettledAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(RefundRequest.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_Bookings_BookingId");
        builder.HasOne<BankTransaction>().WithMany().HasForeignKey(x => x.BankTransactionId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_BankTransactions_BankTransactionId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_Users_RequestedByUserId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_Users_ApprovedByUserId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ResolvedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_Users_ResolvedByUserId");
        builder.HasOne<Payment>().WithOne().HasForeignKey<RefundRequest>(x => x.PaymentId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_RefundRequests_Payments_PaymentId");

        builder.HasIndex(x => x.PaymentId).HasDatabaseName("UX_RefundRequests_PaymentId").IsUnique()
            .HasFilter("[PaymentId] IS NOT NULL");
        builder.HasIndex(x => new { x.BookingId, x.ReferenceCode }).HasDatabaseName("UX_RefundRequests_BookingId_ReferenceCode").IsUnique()
            .HasFilter("[BookingId] IS NOT NULL AND [ReferenceCode] IS NOT NULL");
        builder.HasIndex(x => new { x.BankTransactionId, x.ReferenceCode }).HasDatabaseName("UX_RefundRequests_BankTransactionId_ReferenceCode").IsUnique()
            .HasFilter("[BankTransactionId] IS NOT NULL AND [ReferenceCode] IS NOT NULL");
        builder.HasIndex(x => new { x.BookingId, x.Status }).HasDatabaseName("IX_RefundRequests_BookingId_Status");
        builder.HasIndex(x => new { x.BankTransactionId, x.Status }).HasDatabaseName("IX_RefundRequests_BankTransactionId_Status");
        builder.HasIndex(x => new { x.Status, x.RequestedAt }).HasDatabaseName("IX_RefundRequests_Status_RequestedAt");
    }
}
