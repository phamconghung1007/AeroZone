using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs", table =>
        {
            table.HasCheckConstraint("CK_AuditLogs_Outcome", "DATALENGTH([Outcome]) = LEN([Outcome]) AND [Outcome] COLLATE Latin1_General_100_BIN2 IN ('Succeeded', 'Denied', 'Failed')");
            table.HasCheckConstraint("CK_AuditLogs_ActorRole", "DATALENGTH([ActorRole]) = LEN([ActorRole]) AND [ActorRole] COLLATE Latin1_General_100_BIN2 IN ('Admin', 'Manager', 'Staff', 'Customer', 'System', 'Guest')");
            table.HasCheckConstraint("CK_AuditLogs_Receipt",
                """
                ([ActorKey] IS NULL AND [Operation] IS NULL AND [RequestKey] IS NULL AND [RequestHash] IS NULL AND [ResultJson] IS NULL)
                OR ([ActorKey] IS NOT NULL AND [Operation] IS NOT NULL AND [RequestKey] IS NOT NULL AND [RequestHash] IS NOT NULL AND [ResultJson] IS NOT NULL
                    AND [Outcome] = 'Succeeded')
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_AuditLogs");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(AuditLog.Id)).HasColumnType("bigint").IsRequired().UseIdentityColumn();
        builder.Property(x => x.UserId)
            .HasColumnName(nameof(AuditLog.UserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.Username)
            .HasColumnName(nameof(AuditLog.Username)).HasColumnType("nvarchar(30)").IsRequired().HasMaxLength(30).IsUnicode();
        builder.Property(x => x.ActorRole)
            .HasColumnName(nameof(AuditLog.ActorRole)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.ActorBranchId)
            .HasColumnName(nameof(AuditLog.ActorBranchId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.Action)
            .HasColumnName(nameof(AuditLog.Action)).HasColumnType("varchar(80)").IsRequired().HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.EntityType)
            .HasColumnName(nameof(AuditLog.EntityType)).HasColumnType("varchar(80)").IsRequired().HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.EntityId)
            .HasColumnName(nameof(AuditLog.EntityId)).HasColumnType("varchar(80)").IsRequired(false).HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.Outcome)
            .HasColumnName(nameof(AuditLog.Outcome)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.OldValues)
            .HasColumnName(nameof(AuditLog.OldValues)).HasColumnType("nvarchar(max)").IsRequired(false).IsUnicode();
        builder.Property(x => x.NewValues)
            .HasColumnName(nameof(AuditLog.NewValues)).HasColumnType("nvarchar(max)").IsRequired(false).IsUnicode();
        builder.Property(x => x.IpAddress)
            .HasColumnName(nameof(AuditLog.IpAddress)).HasColumnType("varchar(45)").IsRequired(false).HasMaxLength(45).IsUnicode(false);
        builder.Property(x => x.CorrelationId)
            .HasColumnName(nameof(AuditLog.CorrelationId)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(AuditLog.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.ActorKey)
            .HasColumnName(nameof(AuditLog.ActorKey)).HasColumnType("varchar(80)").IsRequired(false).HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.Operation)
            .HasColumnName(nameof(AuditLog.Operation)).HasColumnType("varchar(80)").IsRequired(false).HasMaxLength(80).IsUnicode(false);
        builder.Property(x => x.RequestKey)
            .HasColumnName(nameof(AuditLog.RequestKey)).HasColumnType("varchar(64)").IsRequired(false).HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.RequestHash)
            .HasColumnName(nameof(AuditLog.RequestHash)).HasColumnType("varchar(64)").IsRequired(false).HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.ResultJson)
            .HasColumnName(nameof(AuditLog.ResultJson)).HasColumnType("nvarchar(max)").IsRequired(false).IsUnicode();

        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_AuditLogs_Users_UserId");
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.ActorBranchId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_AuditLogs_Branches_ActorBranchId");

        builder.HasIndex(x => x.CreatedAt).HasDatabaseName("IX_AuditLogs_CreatedAt");
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.CreatedAt }).HasDatabaseName("IX_AuditLogs_EntityType_EntityId_CreatedAt");
        builder.HasIndex(x => new { x.UserId, x.CreatedAt }).HasDatabaseName("IX_AuditLogs_UserId_CreatedAt");
        builder.HasIndex(x => new { x.ActorKey, x.Operation, x.RequestKey }).HasDatabaseName("UX_AuditLogs_ActorKey_Operation_RequestKey").IsUnique()
            .HasFilter("[RequestKey] IS NOT NULL");
    }
}
