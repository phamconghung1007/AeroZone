using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class PriceRuleConfiguration : IEntityTypeConfiguration<PriceRule>
{
    public void Configure(EntityTypeBuilder<PriceRule> builder)
    {
        builder.ToTable("PriceRules", table =>
        {
            table.HasCheckConstraint("CK_PriceRules_DayType", "DATALENGTH([DayType]) = LEN([DayType]) AND [DayType] COLLATE Latin1_General_100_BIN2 IN ('Weekday', 'Weekend')");
            table.HasCheckConstraint("CK_PriceRules_Slot",
                """
                [StartMinute] >= 360 AND [StartMinute] < [EndMinute] AND [EndMinute] <= 1440
                AND [StartMinute] % 30 = 0 AND [EndMinute] % 30 = 0
                """);
            table.HasCheckConstraint("CK_PriceRules_PricePerHour", "[PricePerHour] BETWEEN 0 AND 100000000");
        });
        builder.HasKey(x => x.Id).HasName("PK_PriceRules");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(PriceRule.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.DayType)
            .HasColumnName(nameof(PriceRule.DayType)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.StartMinute)
            .HasColumnName(nameof(PriceRule.StartMinute)).HasColumnType("int").IsRequired();
        builder.Property(x => x.EndMinute)
            .HasColumnName(nameof(PriceRule.EndMinute)).HasColumnType("int").IsRequired();
        builder.Property(x => x.PricePerHour)
            .HasColumnName(nameof(PriceRule.PricePerHour)).HasColumnType("decimal(18,0)").IsRequired().HasPrecision(18, 0);
        builder.Property(x => x.IsActive)
            .HasColumnName(nameof(PriceRule.IsActive)).HasColumnType("bit").IsRequired();

        builder.HasIndex(x => new { x.DayType, x.IsActive, x.StartMinute }).HasDatabaseName("IX_PriceRules_DayType_IsActive_StartMinute");
        builder.HasIndex(x => new { x.DayType, x.StartMinute }).HasDatabaseName("UX_PriceRules_DayType_StartMinute").IsUnique()
            .HasFilter("[IsActive] = 1");
    }
}
