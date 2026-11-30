using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users", table =>
        {
            table.HasCheckConstraint("CK_Users_Role", "DATALENGTH([Role]) = LEN([Role]) AND [Role] COLLATE Latin1_General_100_BIN2 IN ('Admin', 'Manager', 'Staff', 'Customer')");
            table.HasCheckConstraint("CK_Users_RoleBranch",
                """
                ([Role] IN ('Manager', 'Staff') AND [BranchId] IS NOT NULL)
                OR ([Role] IN ('Admin', 'Customer') AND [BranchId] IS NULL)
                """);
            table.HasCheckConstraint("CK_Users_FailedLoginCount", "[FailedLoginCount] >= 0");
            table.HasCheckConstraint("CK_Users_PasswordHash",
                """
                ([PasswordHash] IS NULL AND [Role] = 'Customer' AND [MustChangePassword] = 0)
                OR ([PasswordHash] IS NOT NULL AND LEN(LTRIM(RTRIM([PasswordHash]))) > 0)
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_Users");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(User.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.BranchId)
            .HasColumnName(nameof(User.BranchId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.Username)
            .HasColumnName(nameof(User.Username)).HasColumnType("varchar(30)").IsRequired().HasMaxLength(30).IsUnicode(false).UseCollation("Latin1_General_100_CI_AS");
        builder.Property(x => x.PasswordHash)
            .HasColumnName(nameof(User.PasswordHash)).HasColumnType("nvarchar(100)").IsRequired(false).HasMaxLength(100).IsUnicode();
        builder.Property(x => x.FullName)
            .HasColumnName(nameof(User.FullName)).HasColumnType("nvarchar(100)").IsRequired().HasMaxLength(100).IsUnicode();
        builder.Property(x => x.Role)
            .HasColumnName(nameof(User.Role)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(User.IsActive)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.FailedLoginCount)
            .HasColumnName(nameof(User.FailedLoginCount)).HasColumnType("int").IsRequired();
        builder.Property(x => x.LockoutEnd)
            .HasColumnName(nameof(User.LockoutEnd)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.LastLoginAt)
            .HasColumnName(nameof(User.LastLoginAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.MustChangePassword)
            .HasColumnName(nameof(User.MustChangePassword)).HasColumnType("bit").IsRequired();
        builder.Property(x => x.SecurityStamp)
            .HasColumnName(nameof(User.SecurityStamp)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(User.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(User.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Users_Branches_BranchId");

        builder.HasIndex(x => x.Username).HasDatabaseName("UX_Users_Username").IsUnique();
        builder.HasIndex(x => new { x.BranchId, x.Role, x.IsActive }).HasDatabaseName("IX_Users_BranchId_Role_IsActive");
    }
}
