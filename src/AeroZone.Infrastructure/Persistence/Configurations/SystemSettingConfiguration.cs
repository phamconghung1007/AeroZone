using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class SystemSettingConfiguration : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> builder)
    {
        builder.ToTable("SystemSettings", table =>
        {
            table.HasCheckConstraint("CK_SystemSettings_Key",
                """
                DATALENGTH([Key]) = LEN([Key])
                AND [Key] COLLATE Latin1_General_100_BIN2 IN ('DepositPercent', 'MinDurationMinutes', 'MaxDurationMinutes',
                    'DepositDeadlineHours', 'FreeCancelHours', 'NoShowGraceMinutes', 'MaxPendingPerCustomer',
                    'LoginMaxAttempts', 'LoginLockoutMinutes', 'BankTransferGraceMinutes', 'MinOnlineLeadMinutes')
                """);
        });
        builder.HasKey(x => x.Key).HasName("PK_SystemSettings");

        builder.Property(x => x.Key)
            .HasColumnName(nameof(SystemSetting.Key)).HasColumnType("varchar(80)").IsRequired().HasMaxLength(80).IsUnicode(false).ValueGeneratedNever();
        builder.Property(x => x.Value)
            .HasColumnName(nameof(SystemSetting.Value)).HasColumnType("nvarchar(200)").IsRequired().HasMaxLength(200).IsUnicode();
        builder.Property(x => x.Description)
            .HasColumnName(nameof(SystemSetting.Description)).HasColumnType("nvarchar(250)").IsRequired().HasMaxLength(250).IsUnicode();
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(SystemSetting.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();
    }
}
