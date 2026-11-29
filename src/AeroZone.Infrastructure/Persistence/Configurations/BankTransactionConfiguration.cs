using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class BankTransactionConfiguration : IEntityTypeConfiguration<BankTransaction>
{
    public void Configure(EntityTypeBuilder<BankTransaction> builder)
    {
        builder.ToTable("BankTransactions", table =>
        {
            table.HasCheckConstraint("CK_BankTransactions_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Received', 'Matched', 'Partial', 'Excess', 'NeedsReview', 'LateOrInvalid', 'Unmatched', 'Ignored', 'Resolved')");
            table.HasCheckConstraint("CK_BankTransactions_BankBin", "[BankBin] IS NULL OR (DATALENGTH([BankBin]) = 6 AND LEN([BankBin]) = 6 AND [BankBin] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
            table.HasCheckConstraint("CK_BankTransactions_Amounts",
                """
                [Amount] > 0 AND [AppliedAmount] >= 0 AND [RefundedAmount] >= 0
                AND [AppliedAmount] + [RefundedAmount] <= [Amount]
                AND ([IsIncoming] = 1 OR ([AppliedAmount] = 0 AND [RefundedAmount] = 0))
                """);
            table.HasCheckConstraint("CK_BankTransactions_ManualPayment", "[ManualPaymentId] IS NULL OR ([IsIncoming] = 1 AND [BankBin] IS NOT NULL)");
        });
        builder.HasKey(x => x.Id).HasName("PK_BankTransactions");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(BankTransaction.Id)).HasColumnType("bigint").IsRequired().UseIdentityColumn();
        builder.Property(x => x.Provider)
            .HasColumnName(nameof(BankTransaction.Provider)).HasColumnType("varchar(30)").IsRequired().HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.ProviderTxnId)
            .HasColumnName(nameof(BankTransaction.ProviderTxnId)).HasColumnType("varchar(100)").IsRequired().HasMaxLength(100).IsUnicode(false);
        builder.Property(x => x.ReferenceCode)
            .HasColumnName(nameof(BankTransaction.ReferenceCode)).HasColumnType("varchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode(false);
        builder.Property(x => x.BankBin)
            .HasColumnName(nameof(BankTransaction.BankBin)).HasColumnType("varchar(6)").IsRequired(false).HasMaxLength(6).IsUnicode(false);
        builder.Property(x => x.AccountNumber)
            .HasColumnName(nameof(BankTransaction.AccountNumber)).HasColumnType("varchar(30)").IsRequired().HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.Amount)
            .HasColumnName(nameof(BankTransaction.Amount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.IsIncoming)
            .HasColumnName(nameof(BankTransaction.IsIncoming)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.Content)
            .HasColumnName(nameof(BankTransaction.Content)).HasColumnType("nvarchar(500)").IsRequired(false).HasMaxLength(500).IsUnicode();
        builder.Property(x => x.PayloadHash)
            .HasColumnName(nameof(BankTransaction.PayloadHash)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.TransactionTime)
            .HasColumnName(nameof(BankTransaction.TransactionTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.ReceivedAt)
            .HasColumnName(nameof(BankTransaction.ReceivedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.ProcessedAt)
            .HasColumnName(nameof(BankTransaction.ProcessedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.Status)
            .HasColumnName(nameof(BankTransaction.Status)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.BranchId)
            .HasColumnName(nameof(BankTransaction.BranchId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.BookingId)
            .HasColumnName(nameof(BankTransaction.BookingId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ResolvedByUserId)
            .HasColumnName(nameof(BankTransaction.ResolvedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ResolutionNote)
            .HasColumnName(nameof(BankTransaction.ResolutionNote)).HasColumnType("nvarchar(500)").IsRequired(false).HasMaxLength(500).IsUnicode();
        builder.Property(x => x.AppliedAmount)
            .HasColumnName(nameof(BankTransaction.AppliedAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.RefundedAmount)
            .HasColumnName(nameof(BankTransaction.RefundedAmount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.ManualPaymentId)
            .HasColumnName(nameof(BankTransaction.ManualPaymentId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(BankTransaction.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_BankTransactions_Branches_BranchId");
        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_BankTransactions_Bookings_BookingId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ResolvedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_BankTransactions_Users_ResolvedByUserId");
        builder.HasOne<Payment>().WithOne().HasForeignKey<BankTransaction>(x => x.ManualPaymentId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_BankTransactions_Payments_ManualPaymentId");

        builder.HasIndex(x => new { x.Provider, x.ProviderTxnId }).HasDatabaseName("UX_BankTransactions_Provider_ProviderTxnId").IsUnique();
        builder.HasIndex(x => x.ManualPaymentId).HasDatabaseName("UX_BankTransactions_ManualPaymentId").IsUnique()
            .HasFilter("[ManualPaymentId] IS NOT NULL");
        builder.HasIndex(x => new { x.Status, x.ReceivedAt }).HasDatabaseName("IX_BankTransactions_Status_ReceivedAt");
        builder.HasIndex(x => x.BookingId).HasDatabaseName("IX_BankTransactions_BookingId");
        builder.HasIndex(x => new { x.BranchId, x.Status, x.ReceivedAt }).HasDatabaseName("IX_BankTransactions_BranchId_Status_ReceivedAt");
        builder.HasIndex(x => new { x.BankBin, x.AccountNumber, x.TransactionTime }).HasDatabaseName("IX_BankTransactions_BankBin_AccountNumber_TransactionTime");
    }
}
