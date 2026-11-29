using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        builder.ToTable("Branches", table =>
        {
            table.HasCheckConstraint("CK_Branches_BankAccount",
                """
                ([BankName] IS NULL AND [BankBin] IS NULL AND [BankAccountNumber] IS NULL AND [BankAccountName] IS NULL)
                OR ([BankName] IS NOT NULL AND [BankBin] IS NOT NULL AND [BankAccountNumber] IS NOT NULL AND [BankAccountName] IS NOT NULL
                    AND DATALENGTH([BankBin]) = 6 AND LEN([BankBin]) = 6 AND [BankBin] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND LEN(LTRIM(RTRIM([BankAccountNumber]))) > 0)
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_Branches");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(Branch.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.Name)
            .HasColumnName(nameof(Branch.Name)).HasColumnType("nvarchar(100)").IsRequired().HasMaxLength(100).IsUnicode();
        builder.Property(x => x.Address)
            .HasColumnName(nameof(Branch.Address)).HasColumnType("nvarchar(250)").IsRequired().HasMaxLength(250).IsUnicode();
        builder.Property(x => x.Phone)
            .HasColumnName(nameof(Branch.Phone)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(Branch.IsActive)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(Branch.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.BankName)
            .HasColumnName(nameof(Branch.BankName)).HasColumnType("nvarchar(50)").IsRequired(false).HasMaxLength(50).IsUnicode();
        builder.Property(x => x.BankBin)
            .HasColumnName(nameof(Branch.BankBin)).HasColumnType("varchar(6)").IsRequired(false).HasMaxLength(6).IsUnicode(false);
        builder.Property(x => x.BankAccountNumber)
            .HasColumnName(nameof(Branch.BankAccountNumber)).HasColumnType("varchar(30)").IsRequired(false).HasMaxLength(30).IsUnicode(false);
        builder.Property(x => x.BankAccountName)
            .HasColumnName(nameof(Branch.BankAccountName)).HasColumnType("nvarchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode();
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(Branch.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasIndex(x => x.Name).HasDatabaseName("UX_Branches_Name").IsUnique();
        builder.HasIndex(x => new { x.BankBin, x.BankAccountNumber }).HasDatabaseName("UX_Branches_BankBin_BankAccountNumber").IsUnique()
            .HasFilter("[BankBin] IS NOT NULL AND [BankAccountNumber] IS NOT NULL");
    }
}
