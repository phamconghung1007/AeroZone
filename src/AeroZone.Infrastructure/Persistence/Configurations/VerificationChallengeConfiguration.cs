using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AeroZone.Infrastructure.Persistence.Configurations;

internal sealed class VerificationChallengeConfiguration : IEntityTypeConfiguration<VerificationChallenge>
{
    public void Configure(EntityTypeBuilder<VerificationChallenge> builder)
    {
        builder.ToTable("VerificationChallenges", table =>
        {
            table.HasCheckConstraint("CK_VerificationChallenges_Channel", "DATALENGTH([Channel]) = LEN([Channel]) AND [Channel] COLLATE Latin1_General_100_BIN2 IN ('Email', 'Sms')");
            table.HasCheckConstraint("CK_VerificationChallenges_Purpose", "DATALENGTH([Purpose]) = LEN([Purpose]) AND [Purpose] COLLATE Latin1_General_100_BIN2 IN ('Register', 'VerifyEmail', 'VerifyPhone', 'ChangeEmail', 'ChangePhone', 'ResetPassword')");
            table.HasCheckConstraint("CK_VerificationChallenges_Scope",
                """
                (([Purpose] = 'Register' AND [UserId] IS NULL)
                 OR ([Purpose] <> 'Register' AND [UserId] IS NOT NULL))
                AND ([Purpose] IN ('Register', 'ResetPassword')
                    OR ([Purpose] IN ('VerifyEmail', 'ChangeEmail') AND [Channel] = 'Email')
                    OR ([Purpose] IN ('VerifyPhone', 'ChangePhone') AND [Channel] = 'Sms'))
                """);
            table.HasCheckConstraint("CK_VerificationChallenges_Destination",
                """
                LEN(LTRIM(RTRIM([Destination]))) > 0
                AND ([Channel] <> 'Sms' OR (DATALENGTH([Destination]) = 20 AND LEN([Destination]) = 10
                    AND [Destination] COLLATE Latin1_General_100_BIN2 LIKE N'0%'
                    AND [Destination] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9]%'))
                """);
            table.HasCheckConstraint("CK_VerificationChallenges_VerificationValues",
                """
                DATALENGTH([FlowHash]) = 64 AND LEN([FlowHash]) = 64
                AND [FlowHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'
                AND DATALENGTH([OperationHash]) = 64 AND LEN([OperationHash]) = 64
                AND [OperationHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'
                AND DATALENGTH([CodeHash]) = 64 AND LEN([CodeHash]) = 64
                AND [CodeHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'
                AND LEN(LTRIM(RTRIM([KeyVersion]))) > 0
                """);
            table.HasCheckConstraint("CK_VerificationChallenges_SendWindow",
                """
                ([SentAt] IS NULL AND [ExpiresAt] IS NULL AND [NextResendAt] IS NULL)
                OR ([SentAt] IS NOT NULL AND [ExpiresAt] IS NOT NULL AND [NextResendAt] IS NOT NULL
                    AND [SentAt] >= [CreatedAt]
                    AND DATEDIFF_BIG(second, [SentAt], [ExpiresAt]) = 900
                    AND DATEDIFF_BIG(second, [SentAt], [NextResendAt]) = 30)
                """);
            table.HasCheckConstraint("CK_VerificationChallenges_Attempts",
                """
                [FailedAttempts] BETWEEN 0 AND 5
                AND ([FailedAttempts] = 0 OR [SentAt] IS NOT NULL)
                AND ([FailedAttempts] < 5 OR [InvalidatedAt] IS NOT NULL)
                """);
            table.HasCheckConstraint("CK_VerificationChallenges_TerminalState",
                """
                ([ConsumedAt] IS NULL OR ([InvalidatedAt] IS NULL AND [SentAt] IS NOT NULL
                    AND [ExpiresAt] IS NOT NULL AND [ConsumedAt] >= [SentAt] AND [ConsumedAt] < [ExpiresAt]))
                AND ([InvalidatedAt] IS NULL OR [InvalidatedAt] >= COALESCE([SentAt], [CreatedAt]))
                """);
        });
        builder.HasKey(x => x.Id).HasName("PK_VerificationChallenges");

        builder.Property(x => x.Id)
            .HasColumnName(nameof(VerificationChallenge.Id)).HasColumnType("int").IsRequired().UseIdentityColumn();
        builder.Property(x => x.UserId)
            .HasColumnName(nameof(VerificationChallenge.UserId)).HasColumnType("int").IsRequired(false);
        builder.Property(x => x.Destination)
            .HasColumnName(nameof(VerificationChallenge.Destination)).HasColumnType("nvarchar(254)").IsRequired().HasMaxLength(254).IsUnicode().UseCollation("Latin1_General_100_CI_AS");
        builder.Property(x => x.Channel)
            .HasColumnName(nameof(VerificationChallenge.Channel)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.Purpose)
            .HasColumnName(nameof(VerificationChallenge.Purpose)).HasColumnType("varchar(20)").IsRequired().HasMaxLength(20).IsUnicode(false).HasConversion<string>();
        builder.Property(x => x.FlowHash)
            .HasColumnName(nameof(VerificationChallenge.FlowHash)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.OperationHash)
            .HasColumnName(nameof(VerificationChallenge.OperationHash)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.CodeHash)
            .HasColumnName(nameof(VerificationChallenge.CodeHash)).HasColumnType("varchar(64)").IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(x => x.KeyVersion)
            .HasColumnName(nameof(VerificationChallenge.KeyVersion)).HasColumnType("varchar(32)").IsRequired().HasMaxLength(32).IsUnicode(false);
        builder.Property(x => x.CreatedAt)
            .HasColumnName(nameof(VerificationChallenge.CreatedAt)).HasColumnType("datetime2(0)").IsRequired().HasPrecision(0);
        builder.Property(x => x.SentAt)
            .HasColumnName(nameof(VerificationChallenge.SentAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.ExpiresAt)
            .HasColumnName(nameof(VerificationChallenge.ExpiresAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.NextResendAt)
            .HasColumnName(nameof(VerificationChallenge.NextResendAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.FailedAttempts)
            .HasColumnName(nameof(VerificationChallenge.FailedAttempts)).HasColumnType("tinyint").IsRequired();
        builder.Property(x => x.ConsumedAt)
            .HasColumnName(nameof(VerificationChallenge.ConsumedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.InvalidatedAt)
            .HasColumnName(nameof(VerificationChallenge.InvalidatedAt)).HasColumnType("datetime2(0)").IsRequired(false).HasPrecision(0);
        builder.Property(x => x.RowVersion)
            .HasColumnName(nameof(VerificationChallenge.RowVersion)).HasColumnType("rowversion").IsRequired().IsRowVersion();

        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_VerificationChallenges_Users_UserId");

        builder.HasIndex(x => new { x.Destination, x.Channel, x.Purpose, x.CreatedAt })
            .HasDatabaseName("IX_VerificationChallenges_Destination_Channel_Purpose_CreatedAt");
        builder.HasIndex(x => new { x.UserId, x.CreatedAt })
            .HasDatabaseName("IX_VerificationChallenges_UserId_CreatedAt");
        builder.HasIndex(x => x.CreatedAt)
            .HasDatabaseName("IX_VerificationChallenges_CreatedAt");
        builder.HasIndex(x => new { x.FlowHash, x.OperationHash, x.Destination, x.Channel, x.Purpose })
            .HasDatabaseName("UX_VerificationChallenges_OpenFlow").IsUnique()
            .HasFilter("[SentAt] IS NOT NULL AND [ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL");
    }
}
