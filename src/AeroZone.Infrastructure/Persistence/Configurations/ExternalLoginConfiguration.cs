using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class ExternalLoginConfiguration : IEntityTypeConfiguration<ExternalLogin>
{
    public void Configure(EntityTypeBuilder<ExternalLogin> builder)
    {
        builder.ToTable("ExternalLogins", table =>
        {
            table.HasCheckConstraint("CK_ExternalLogins_Provider", "DATALENGTH([Provider]) = LEN([Provider]) AND [Provider] COLLATE Latin1_General_100_BIN2 IN ('Google')");
            table.HasCheckConstraint("CK_ExternalLogins_ProviderSubject", "LEN(LTRIM(RTRIM([ProviderSubject]))) > 0 AND DATALENGTH([ProviderSubject]) = LEN([ProviderSubject])");
            table.HasCheckConstraint("CK_ExternalLogins_LastLoginAt", "[LastLoginAt] IS NULL OR [LastLoginAt] >= [CreatedAt]");
        });
        builder.HasKey(x => x.Id).HasName("PK_ExternalLogins");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(ExternalLogin.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.UserId)
            .HasColumnName(nameof(ExternalLogin.UserId)).HasColumnType("int").IsRequired();
        builder.Property(x => x.Provider)
            .HasColumnName(nameof(ExternalLogin.Provider)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.ProviderSubject)
            .HasColumnName(nameof(ExternalLogin.ProviderSubject)).HasColumnType("varchar(255)").IsRequired().HasMaxLength(255).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(ExternalLogin.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.LastLoginAt)
            .HasColumnName(nameof(ExternalLogin.LastLoginAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);

        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_ExternalLogins_Users_UserId");

        builder.HasIndex(x => new { x.UserId, x.Provider })
            .HasDatabaseName("UX_ExternalLogins_UserId_Provider").IsUnique();
        builder.HasIndex(x => new { x.Provider, x.ProviderSubject })
            .HasDatabaseName("UX_ExternalLogins_Provider_ProviderSubject").IsUnique();
    }
}
