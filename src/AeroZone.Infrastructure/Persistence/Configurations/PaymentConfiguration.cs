using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments", table =>
        {
            table.HasCheckConstraint("CK_Payments_PaymentMethod", "DATALENGTH([PaymentMethod]) = LEN([PaymentMethod]) AND [PaymentMethod] COLLATE Latin1_General_100_BIN2 IN ('Cash', 'BankTransfer')");
            table.HasCheckConstraint("CK_Payments_PaymentType", "DATALENGTH([PaymentType]) = LEN([PaymentType]) AND [PaymentType] COLLATE Latin1_General_100_BIN2 IN ('Deposit', 'Final', 'Refund')");
            table.HasCheckConstraint("CK_Payments_AccountSnapshot",
                """
                ([PaymentMethod] = 'Cash' AND [BankBinSnapshot] IS NULL AND [BankAccountNumberSnapshot] IS NULL)
                OR ([PaymentMethod] = 'BankTransfer' AND [BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL
                    AND DATALENGTH([BankBinSnapshot]) = 6 AND LEN([BankBinSnapshot]) = 6 AND [BankBinSnapshot] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'
                    AND LEN(LTRIM(RTRIM([BankAccountNumberSnapshot]))) > 0)
                """);
            table.HasCheckConstraint("CK_Payments_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_Payments_BankTransaction", "[BankTransactionId] IS NULL OR ([PaymentType] = 'Deposit' AND [PaymentMethod] = 'BankTransfer')");
            table.HasCheckConstraint("CK_Payments_RefundReference", "[PaymentType] <> 'Refund' OR ([ReferenceCode] IS NOT NULL AND LEN(LTRIM(RTRIM([ReferenceCode]))) > 0)");
        });
        builder.HasKey(x => x.Id).HasName("PK_Payments");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(Payment.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BookingId)
            .HasColumnName(nameof(Payment.BookingId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.Amount)
            .HasColumnName(nameof(Payment.Amount)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.PaymentMethod)
            .HasColumnName(nameof(Payment.PaymentMethod)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.PaymentType)
            .HasColumnName(nameof(Payment.PaymentType)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.PaymentTime)
            .HasColumnName(nameof(Payment.PaymentTime)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.BankBinSnapshot)
            .HasColumnName(nameof(Payment.BankBinSnapshot)).HasColumnType("varchar(6)").IsRequired(false).HasMaxLength(6).IsUnicode(false);
        builder.Property(x => x.BankAccountNumberSnapshot)
            .HasColumnName(nameof(Payment.BankAccountNumberSnapshot)).HasColumnType("varchar(30)").IsRequired(false).HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.Notes)
            .HasColumnName(nameof(Payment.Notes)).HasColumnType("nvarchar(500)").IsRequired(false).HasMaxLength(500).IsUnicode();
        builder.Property(x => x.CreatedByUserId)
            .HasColumnName(nameof(Payment.CreatedByUserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.ReferenceCode)
            .HasColumnName(nameof(Payment.ReferenceCode)).HasColumnType("varchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode(false);
        builder.Property(x => x.BankTransactionId)
            .HasColumnName(nameof(Payment.BankTransactionId)).HasColumnType("bigint").IsRequired(false);

        builder.HasOne<Booking>().WithMany().HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Payments_Bookings_BookingId");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Payments_Users_CreatedByUserId");
        builder.HasOne<BankTransaction>().WithOne().HasForeignKey<Payment>(x => x.BankTransactionId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Payments_BankTransactions_BankTransactionId");

        builder.HasIndex(x => x.BankTransactionId).HasDatabaseName("UX_Payments_BankTransactionId").IsUnique()
            .HasFilter("[BankTransactionId] IS NOT NULL");
        builder.HasIndex(x => new { x.BookingId, x.PaymentTime }).HasDatabaseName("IX_Payments_BookingId_PaymentTime");
        builder.HasIndex(x => x.PaymentTime).HasDatabaseName("IX_Payments_PaymentTime")
            .IncludeProperties(x => new { x.BookingId, x.Amount, x.PaymentType });
    }
}
