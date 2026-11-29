using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class CourtConfiguration : IEntityTypeConfiguration<Court>
{
    public void Configure(EntityTypeBuilder<Court> builder)
    {
        builder.ToTable("Courts", table =>
        {
            table.HasCheckConstraint("CK_Courts_CourtType", "DATALENGTH([CourtType]) = LEN([CourtType]) AND [CourtType] COLLATE Latin1_General_100_BIN2 IN ('Standard', 'VIP')");
        });
        builder.HasKey(x => x.Id).HasName("PK_Courts");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(Court.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BranchId)
            .HasColumnName(nameof(Court.BranchId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.Name)
            .HasColumnName(nameof(Court.Name)).HasColumnType("nvarchar(80)").IsRequired().HasMaxLength(80).IsUnicode();
        builder.Property(x => x.CourtType)
            .HasColumnName(nameof(Court.CourtType)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(Court.IsActive)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(Court.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(Court.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Courts_Branches_BranchId");

        builder.HasIndex(x => new { x.BranchId, x.Name }).HasDatabaseName("UX_Courts_BranchId_Name").IsUnique();
        builder.HasIndex(x => new { x.BranchId, x.IsActive }).HasDatabaseName("IX_Courts_BranchId_IsActive");
    }
}
