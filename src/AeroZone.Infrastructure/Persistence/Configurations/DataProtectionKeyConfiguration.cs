using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class DataProtectionKeyConfiguration : IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<DataProtectionKey> builder)
    {
        builder.ToTable("DataProtectionKeys");
        builder.HasKey(x => x.Id).HasName("PK_DataProtectionKeys");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(DataProtectionKey.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.FriendlyName)
            .HasColumnName(nameof(DataProtectionKey.FriendlyName)).HasColumnType("nvarchar(200)").IsRequired(false).HasMaxLength(200).IsUnicode();
        builder.Property(x => x.Xml)
            .HasColumnName(nameof(DataProtectionKey.Xml)).HasColumnType("nvarchar(max)").IsRequired(false).IsUnicode();
    }
}
