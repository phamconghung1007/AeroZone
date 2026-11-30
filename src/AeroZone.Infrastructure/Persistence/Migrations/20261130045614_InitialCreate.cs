using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AeroZone.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BookingCodeSequences",
                columns: table => new
                {
                    BookingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    LastSequence = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingCodeSequences", x => x.BookingDate);
                    table.CheckConstraint("CK_BookingCodeSequences_LastSequence", "[LastSequence] BETWEEN 1 AND 999999999");
                });

            migrationBuilder.CreateTable(
                name: "Branches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Phone = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    BankBin = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                    BankAccountNumber = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    BankAccountName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Branches", x => x.Id);
                    table.CheckConstraint("CK_Branches_BankAccount", "([BankName] IS NULL AND [BankBin] IS NULL AND [BankAccountNumber] IS NULL AND [BankAccountName] IS NULL)\nOR ([BankName] IS NOT NULL AND [BankBin] IS NOT NULL AND [BankAccountNumber] IS NOT NULL AND [BankAccountName] IS NOT NULL\n    AND DATALENGTH([BankBin]) = 6 AND LEN([BankBin]) = 6 AND [BankBin] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND LEN(LTRIM(RTRIM([BankAccountNumber]))) > 0)");
                });

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MembershipTiers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MinPoints = table.Column<int>(type: "int", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MembershipTiers", x => x.Id);
                    table.CheckConstraint("CK_MembershipTiers_DiscountPercent", "[DiscountPercent] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_MembershipTiers_MinPoints", "[MinPoints] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "PriceRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DayType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    StartMinute = table.Column<int>(type: "int", nullable: false),
                    EndMinute = table.Column<int>(type: "int", nullable: false),
                    PricePerHour = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceRules", x => x.Id);
                    table.CheckConstraint("CK_PriceRules_DayType", "DATALENGTH([DayType]) = LEN([DayType]) AND [DayType] COLLATE Latin1_General_100_BIN2 IN ('Weekday', 'Weekend')");
                    table.CheckConstraint("CK_PriceRules_PricePerHour", "[PricePerHour] BETWEEN 0 AND 100000000");
                    table.CheckConstraint("CK_PriceRules_Slot", "[StartMinute] >= 360 AND [StartMinute] < [EndMinute] AND [EndMinute] <= 1440\nAND [StartMinute] % 30 = 0 AND [EndMinute] % 30 = 0");
                });

            migrationBuilder.CreateTable(
                name: "SystemSettings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSettings", x => x.Key);
                    table.CheckConstraint("CK_SystemSettings_Key", "DATALENGTH([Key]) = LEN([Key])\nAND [Key] COLLATE Latin1_General_100_BIN2 IN ('DepositPercent', 'MinDurationMinutes', 'MaxDurationMinutes',\n    'DepositDeadlineHours', 'FreeCancelHours', 'NoShowGraceMinutes', 'MaxPendingPerCustomer',\n    'LoginMaxAttempts', 'LoginLockoutMinutes', 'BankTransferGraceMinutes', 'MinOnlineLeadMinutes')");
                });

            migrationBuilder.CreateTable(
                name: "Courts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CourtType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Courts", x => x.Id);
                    table.CheckConstraint("CK_Courts_CourtType", "DATALENGTH([CourtType]) = LEN([CourtType]) AND [CourtType] COLLATE Latin1_General_100_BIN2 IN ('Standard', 'VIP')");
                    table.ForeignKey(
                        name: "FK_Courts_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    Username = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    PasswordHash = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Role = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    FailedLoginCount = table.Column<int>(type: "int", nullable: false),
                    LockoutEnd = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    LastLoginAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    MustChangePassword = table.Column<bool>(type: "bit", nullable: false),
                    SecurityStamp = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                    table.CheckConstraint("CK_Users_FailedLoginCount", "[FailedLoginCount] >= 0");
                    table.CheckConstraint("CK_Users_PasswordHash", "([PasswordHash] IS NULL AND [Role] = 'Customer' AND [MustChangePassword] = 0)\nOR ([PasswordHash] IS NOT NULL AND LEN(LTRIM(RTRIM([PasswordHash]))) > 0)");
                    table.CheckConstraint("CK_Users_Role", "DATALENGTH([Role]) = LEN([Role]) AND [Role] COLLATE Latin1_General_100_BIN2 IN ('Admin', 'Manager', 'Staff', 'Customer')");
                    table.CheckConstraint("CK_Users_RoleBranch", "([Role] IN ('Manager', 'Staff') AND [BranchId] IS NOT NULL)\nOR ([Role] IN ('Admin', 'Customer') AND [BranchId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_Users_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    Username = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ActorRole = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ActorBranchId = table.Column<int>(type: "int", nullable: true),
                    Action = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    EntityType = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    EntityId = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: true),
                    Outcome = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    OldValues = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NewValues = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IpAddress = table.Column<string>(type: "varchar(45)", unicode: false, maxLength: 45, nullable: true),
                    CorrelationId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    ActorKey = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: true),
                    Operation = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: true),
                    RequestKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    RequestHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                    table.CheckConstraint("CK_AuditLogs_ActorRole", "DATALENGTH([ActorRole]) = LEN([ActorRole]) AND [ActorRole] COLLATE Latin1_General_100_BIN2 IN ('Admin', 'Manager', 'Staff', 'Customer', 'System', 'Guest')");
                    table.CheckConstraint("CK_AuditLogs_Outcome", "DATALENGTH([Outcome]) = LEN([Outcome]) AND [Outcome] COLLATE Latin1_General_100_BIN2 IN ('Succeeded', 'Denied', 'Failed')");
                    table.CheckConstraint("CK_AuditLogs_Receipt", "([ActorKey] IS NULL AND [Operation] IS NULL AND [RequestKey] IS NULL AND [RequestHash] IS NULL AND [ResultJson] IS NULL)\nOR ([ActorKey] IS NOT NULL AND [Operation] IS NOT NULL AND [RequestKey] IS NOT NULL AND [RequestHash] IS NOT NULL AND [ResultJson] IS NOT NULL\n    AND [Outcome] = 'Succeeded')");
                    table.ForeignKey(
                        name: "FK_AuditLogs_Branches_ActorBranchId",
                        column: x => x.ActorBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AuditLogs_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Customers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    MembershipTierId = table.Column<int>(type: "int", nullable: false),
                    OriginBranchId = table.Column<int>(type: "int", nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    FullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PhoneNumber = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true, collation: "Latin1_General_100_CI_AS"),
                    PhoneVerifiedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    EmailVerifiedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    TotalPoints = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsWalkIn = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.Id);
                    table.CheckConstraint("CK_Customers_ContactFormat", "([PhoneNumber] IS NULL OR (DATALENGTH([PhoneNumber]) = 10 AND LEN([PhoneNumber]) = 10\n    AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 LIKE '0%'\n    AND [PhoneNumber] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))\nAND ([Email] IS NULL OR LEN(LTRIM(RTRIM([Email]))) > 0)");
                    table.CheckConstraint("CK_Customers_TotalPoints", "[TotalPoints] >= 0");
                    table.CheckConstraint("CK_Customers_VerifiedContact", "([UserId] IS NULL OR [PhoneVerifiedAt] IS NOT NULL OR [EmailVerifiedAt] IS NOT NULL)\nAND ([PhoneVerifiedAt] IS NULL OR ([PhoneNumber] IS NOT NULL AND [PhoneVerifiedAt] >= [CreatedAt]))\nAND ([EmailVerifiedAt] IS NULL OR ([Email] IS NOT NULL AND [EmailVerifiedAt] >= [CreatedAt]))");
                    table.CheckConstraint("CK_Customers_WalkIn", "([IsWalkIn] = 1 AND [PhoneNumber] IS NULL AND [Email] IS NULL AND [UserId] IS NULL AND [OriginBranchId] IS NULL\n    AND [TotalPoints] = 0 AND [IsActive] = 1)\nOR ([IsWalkIn] = 0 AND ([PhoneNumber] IS NOT NULL OR [Email] IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_Customers_Branches_OriginBranchId",
                        column: x => x.OriginBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Customers_MembershipTiers_MembershipTierId",
                        column: x => x.MembershipTierId,
                        principalTable: "MembershipTiers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Customers_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Customers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ExternalLogins",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    ProviderSubject = table.Column<string>(type: "varchar(255)", unicode: false, maxLength: 255, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    LastLoginAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalLogins", x => x.Id);
                    table.CheckConstraint("CK_ExternalLogins_LastLoginAt", "[LastLoginAt] IS NULL OR [LastLoginAt] >= [CreatedAt]");
                    table.CheckConstraint("CK_ExternalLogins_Provider", "DATALENGTH([Provider]) = LEN([Provider]) AND [Provider] COLLATE Latin1_General_100_BIN2 IN ('Google')");
                    table.CheckConstraint("CK_ExternalLogins_ProviderSubject", "LEN(LTRIM(RTRIM([ProviderSubject]))) > 0 AND DATALENGTH([ProviderSubject]) = LEN([ProviderSubject])");
                    table.ForeignKey(
                        name: "FK_ExternalLogins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VerificationChallenges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    Destination = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false, collation: "Latin1_General_100_CI_AS"),
                    Channel = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Purpose = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    FlowHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    OperationHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CodeHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    KeyVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    NextResendAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    FailedAttempts = table.Column<byte>(type: "tinyint", nullable: false),
                    ConsumedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    InvalidatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerificationChallenges", x => x.Id);
                    table.CheckConstraint("CK_VerificationChallenges_Attempts", "[FailedAttempts] BETWEEN 0 AND 5\nAND ([FailedAttempts] = 0 OR [SentAt] IS NOT NULL)\nAND ([FailedAttempts] < 5 OR [InvalidatedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_VerificationChallenges_Channel", "DATALENGTH([Channel]) = LEN([Channel]) AND [Channel] COLLATE Latin1_General_100_BIN2 IN ('Email', 'Sms')");
                    table.CheckConstraint("CK_VerificationChallenges_Destination", "LEN(LTRIM(RTRIM([Destination]))) > 0\nAND ([Channel] <> 'Sms' OR (DATALENGTH([Destination]) = 20 AND LEN([Destination]) = 10\n    AND [Destination] COLLATE Latin1_General_100_BIN2 LIKE N'0%'\n    AND [Destination] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9]%'))");
                    table.CheckConstraint("CK_VerificationChallenges_Purpose", "DATALENGTH([Purpose]) = LEN([Purpose]) AND [Purpose] COLLATE Latin1_General_100_BIN2 IN ('Register', 'VerifyEmail', 'VerifyPhone', 'ChangeEmail', 'ChangePhone', 'ResetPassword')");
                    table.CheckConstraint("CK_VerificationChallenges_Scope", "(([Purpose] = 'Register' AND [UserId] IS NULL)\n OR ([Purpose] <> 'Register' AND [UserId] IS NOT NULL))\nAND ([Purpose] IN ('Register', 'ResetPassword')\n    OR ([Purpose] IN ('VerifyEmail', 'ChangeEmail') AND [Channel] = 'Email')\n    OR ([Purpose] IN ('VerifyPhone', 'ChangePhone') AND [Channel] = 'Sms'))");
                    table.CheckConstraint("CK_VerificationChallenges_SendWindow", "([SentAt] IS NULL AND [ExpiresAt] IS NULL AND [NextResendAt] IS NULL)\nOR ([SentAt] IS NOT NULL AND [ExpiresAt] IS NOT NULL AND [NextResendAt] IS NOT NULL\n    AND [SentAt] >= [CreatedAt]\n    AND DATEDIFF_BIG(second, [SentAt], [ExpiresAt]) = 900\n    AND DATEDIFF_BIG(second, [SentAt], [NextResendAt]) = 30)");
                    table.CheckConstraint("CK_VerificationChallenges_TerminalState", "([ConsumedAt] IS NULL OR ([InvalidatedAt] IS NULL AND [SentAt] IS NOT NULL\n    AND [ExpiresAt] IS NOT NULL AND [ConsumedAt] >= [SentAt] AND [ConsumedAt] < [ExpiresAt]))\nAND ([InvalidatedAt] IS NULL OR [InvalidatedAt] >= COALESCE([SentAt], [CreatedAt]))");
                    table.CheckConstraint("CK_VerificationChallenges_VerificationValues", "DATALENGTH([FlowHash]) = 64 AND LEN([FlowHash]) = 64\nAND [FlowHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'\nAND DATALENGTH([OperationHash]) = 64 AND LEN([OperationHash]) = 64\nAND [OperationHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'\nAND DATALENGTH([CodeHash]) = 64 AND LEN([CodeHash]) = 64\nAND [CodeHash] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'\nAND LEN(LTRIM(RTRIM([KeyVersion]))) > 0");
                    table.ForeignKey(
                        name: "FK_VerificationChallenges_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FixedSchedules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CourtId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    StartMinute = table.Column<int>(type: "int", nullable: false),
                    EndMinute = table.Column<int>(type: "int", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FixedSchedules", x => x.Id);
                    table.CheckConstraint("CK_FixedSchedules_Dates", "[StartDate] <= [EndDate]");
                    table.CheckConstraint("CK_FixedSchedules_DayOfWeek", "[DayOfWeek] BETWEEN 0 AND 6");
                    table.CheckConstraint("CK_FixedSchedules_Slot", "[StartMinute] >= 360 AND [StartMinute] < [EndMinute] AND [EndMinute] <= 1440\nAND [StartMinute] % 30 = 0 AND [EndMinute] % 30 = 0\nAND ([EndMinute] - [StartMinute]) BETWEEN 60 AND 1080");
                    table.ForeignKey(
                        name: "FK_FixedSchedules_Courts_CourtId",
                        column: x => x.CourtId,
                        principalTable: "Courts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FixedSchedules_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FixedSchedules_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Bookings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookingCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    CourtId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    FixedScheduleId = table.Column<int>(type: "int", nullable: true),
                    StartTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    EndTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    FinalAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    DepositAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    DepositPercentSnapshot = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    DepositDeadlineHoursSnapshot = table.Column<int>(type: "int", nullable: false),
                    FreeCancelHoursSnapshot = table.Column<int>(type: "int", nullable: false),
                    NoShowGraceMinutesSnapshot = table.Column<int>(type: "int", nullable: false),
                    BankTransferGraceMinutesSnapshot = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    BookingType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Channel = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PayRef = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    BankBinSnapshot = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                    BankAccountNumberSnapshot = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    BankAccountNameSnapshot = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BankNameSnapshot = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    ContactName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ContactPhone = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PriceRevision = table.Column<int>(type: "int", nullable: false),
                    DepositDeadlineAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    HoldExpiresAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    CheckedInAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bookings", x => x.Id);
                    table.CheckConstraint("CK_Bookings_Amounts", "[OriginalAmount] >= 0 AND [FinalAmount] BETWEEN 0 AND [OriginalAmount]\nAND [DepositAmount] BETWEEN 0 AND [FinalAmount] AND [PaidAmount] >= 0");
                    table.CheckConstraint("CK_Bookings_BookingType", "DATALENGTH([BookingType]) = LEN([BookingType]) AND [BookingType] COLLATE Latin1_General_100_BIN2 IN ('Single', 'Fixed', 'WalkIn')");
                    table.CheckConstraint("CK_Bookings_Channel", "DATALENGTH([Channel]) = LEN([Channel]) AND [Channel] COLLATE Latin1_General_100_BIN2 IN ('Counter', 'Online', 'System')");
                    table.CheckConstraint("CK_Bookings_ContactSnapshot", "LEN(LTRIM(RTRIM([ContactName]))) > 0\nAND (([Channel] <> 'Online' AND [ContactPhone] IS NULL)\n    OR ([ContactPhone] IS NOT NULL AND DATALENGTH([ContactPhone]) = 10 AND LEN([ContactPhone]) = 10\n        AND [ContactPhone] COLLATE Latin1_General_100_BIN2 LIKE '0%'\n        AND [ContactPhone] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))");
                    table.CheckConstraint("CK_Bookings_Creator", "[CreatedByUserId] IS NOT NULL OR [Channel] = 'System'");
                    table.CheckConstraint("CK_Bookings_Deadlines", "(([DepositDeadlineAt] IS NULL AND [HoldExpiresAt] IS NULL\n      AND ([Channel] <> 'Online' OR [Status] <> 'Pending'))\n OR ([DepositDeadlineAt] IS NOT NULL AND [HoldExpiresAt] IS NOT NULL AND [Channel] = 'Online'\n     AND [CreatedAt] <= [DepositDeadlineAt] AND [DepositDeadlineAt] <= [HoldExpiresAt]\n     AND [HoldExpiresAt] <= [StartTime]))");
                    table.CheckConstraint("CK_Bookings_PayRefSnapshot", "([PayRef] IS NULL AND [BankBinSnapshot] IS NULL AND [BankAccountNumberSnapshot] IS NULL AND [BankAccountNameSnapshot] IS NULL AND [BankNameSnapshot] IS NULL)\nOR ([PayRef] IS NOT NULL AND [BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL AND [BankAccountNameSnapshot] IS NOT NULL AND [BankNameSnapshot] IS NOT NULL\n    AND [Channel] = 'Online' AND DATALENGTH([PayRef]) = 10 AND LEN([PayRef]) = 10\n    AND LEFT([PayRef], 2) COLLATE Latin1_General_100_BIN2 = 'AZ'\n    AND SUBSTRING([PayRef], 3, 8) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0123456789ABCDEFGHJKMNPQRSTVWXYZ]%'\n    AND DATALENGTH([BankBinSnapshot]) = 6 AND LEN([BankBinSnapshot]) = 6 AND [BankBinSnapshot] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'\n    AND LEN(LTRIM(RTRIM([BankAccountNumberSnapshot]))) > 0)");
                    table.CheckConstraint("CK_Bookings_PolicySnapshot", "[DiscountPercent] BETWEEN 0 AND 100 AND [DepositPercentSnapshot] BETWEEN 0 AND 100\nAND [DepositDeadlineHoursSnapshot] BETWEEN 1 AND 24 AND [FreeCancelHoursSnapshot] BETWEEN 1 AND 168\nAND [NoShowGraceMinutesSnapshot] BETWEEN 0 AND 120 AND [BankTransferGraceMinutesSnapshot] BETWEEN 0 AND 60");
                    table.CheckConstraint("CK_Bookings_PriceRevision", "[PriceRevision] >= 1");
                    table.CheckConstraint("CK_Bookings_Slot", "[EndTime] > [StartTime]\nAND DATEPART(second, [StartTime]) = 0 AND DATEPART(minute, [StartTime]) IN (0, 30)\nAND DATEPART(second, [EndTime]) = 0 AND DATEPART(minute, [EndTime]) IN (0, 30)\nAND DATEPART(hour, [StartTime]) >= 6\nAND (DATEDIFF(day, [StartTime], [EndTime]) = 0\n     OR (DATEDIFF(day, [StartTime], [EndTime]) = 1 AND CONVERT(time(0), [EndTime]) = '00:00:00'))\nAND DATEDIFF_BIG(minute, [StartTime], [EndTime]) BETWEEN 60 AND 1080");
                    table.CheckConstraint("CK_Bookings_StateTimestamps", "([Status] <> 'Cancelled' OR ([CancelledAt] IS NOT NULL AND [CancelReason] IS NOT NULL\n    AND LEN(LTRIM(RTRIM([CancelReason]))) > 0))\nAND ([Status] NOT IN ('CheckedIn', 'Completed') OR [CheckedInAt] IS NOT NULL)\nAND ([Status] <> 'Completed' OR [CompletedAt] IS NOT NULL)\nAND ([UpdatedAt] IS NULL OR [UpdatedAt] >= [CreatedAt])\nAND ([CancelledAt] IS NULL OR [CancelledAt] >= [CreatedAt])\nAND ([CheckedInAt] IS NULL OR [CheckedInAt] >= [CreatedAt])\nAND ([CompletedAt] IS NULL OR [CompletedAt] >= [CreatedAt])");
                    table.CheckConstraint("CK_Bookings_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Pending', 'Confirmed', 'CheckedIn', 'Completed', 'Cancelled', 'NoShow')");
                    table.CheckConstraint("CK_Bookings_TypeAndChannel", "([BookingType] = 'Fixed' AND [FixedScheduleId] IS NOT NULL AND [Channel] = 'System')\nOR ([BookingType] = 'WalkIn' AND [FixedScheduleId] IS NULL AND [Channel] = 'Counter' AND [DepositAmount] = 0)\nOR ([BookingType] = 'Single' AND [FixedScheduleId] IS NULL AND [Channel] IN ('Counter', 'Online'))");
                    table.ForeignKey(
                        name: "FK_Bookings_Courts_CourtId",
                        column: x => x.CourtId,
                        principalTable: "Courts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Bookings_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Bookings_FixedSchedules_FixedScheduleId",
                        column: x => x.FixedScheduleId,
                        principalTable: "FixedSchedules",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Bookings_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "BookingPriceDetails",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookingId = table.Column<int>(type: "int", nullable: false),
                    StartTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    EndTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    PricePerHour = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,1)", precision: 18, scale: 1, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingPriceDetails", x => x.Id);
                    table.CheckConstraint("CK_BookingPriceDetails_Amount", "[PricePerHour] BETWEEN 0 AND 100000000 AND [Amount] = [PricePerHour] / 2.0");
                    table.CheckConstraint("CK_BookingPriceDetails_Revision", "[Revision] >= 1");
                    table.CheckConstraint("CK_BookingPriceDetails_Slot", "DATEPART(second, [StartTime]) = 0 AND DATEPART(minute, [StartTime]) IN (0, 30)\nAND DATEPART(second, [EndTime]) = 0 AND DATEPART(minute, [EndTime]) IN (0, 30)\nAND DATEDIFF_BIG(minute, [StartTime], [EndTime]) = 30");
                    table.ForeignKey(
                        name: "FK_BookingPriceDetails_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PointTransactions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    BookingId = table.Column<int>(type: "int", nullable: true),
                    Kind = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Points = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    AdjustmentKey = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PointTransactions", x => x.Id);
                    table.CheckConstraint("CK_PointTransactions_Kind", "DATALENGTH([Kind]) = LEN([Kind]) AND [Kind] COLLATE Latin1_General_100_BIN2 IN ('Opening', 'Award', 'Adjustment', 'Manual')");
                    table.CheckConstraint("CK_PointTransactions_KindSource", "([Kind] = 'Award' AND [BookingId] IS NOT NULL AND [Points] > 0)\nOR ([Kind] = 'Adjustment' AND [BookingId] IS NOT NULL)\nOR ([Kind] = 'Opening' AND [BookingId] IS NULL AND [Points] > 0)\nOR ([Kind] = 'Manual' AND [BookingId] IS NULL)");
                    table.CheckConstraint("CK_PointTransactions_Points", "[Points] <> 0");
                    table.ForeignKey(
                        name: "FK_PointTransactions_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PointTransactions_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PointTransactions_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "BankTransactions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Provider = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    ProviderTxnId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    ReferenceCode = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    BankBin = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                    AccountNumber = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    IsIncoming = table.Column<bool>(type: "bit", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PayloadHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    TransactionTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    BookingId = table.Column<int>(type: "int", nullable: true),
                    ResolvedByUserId = table.Column<int>(type: "int", nullable: true),
                    ResolutionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AppliedAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    RefundedAmount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    ManualPaymentId = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankTransactions", x => x.Id);
                    table.CheckConstraint("CK_BankTransactions_Amounts", "[Amount] > 0 AND [AppliedAmount] >= 0 AND [RefundedAmount] >= 0\nAND [AppliedAmount] + [RefundedAmount] <= [Amount]\nAND ([IsIncoming] = 1 OR ([AppliedAmount] = 0 AND [RefundedAmount] = 0))");
                    table.CheckConstraint("CK_BankTransactions_BankBin", "[BankBin] IS NULL OR (DATALENGTH([BankBin]) = 6 AND LEN([BankBin]) = 6 AND [BankBin] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%')");
                    table.CheckConstraint("CK_BankTransactions_ManualPayment", "[ManualPaymentId] IS NULL OR ([IsIncoming] = 1 AND [BankBin] IS NOT NULL)");
                    table.CheckConstraint("CK_BankTransactions_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Received', 'Matched', 'Partial', 'Excess', 'NeedsReview', 'LateOrInvalid', 'Unmatched', 'Ignored', 'Resolved')");
                    table.ForeignKey(
                        name: "FK_BankTransactions_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BankTransactions_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BankTransactions_Users_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookingId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    PaymentMethod = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PaymentType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PaymentTime = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    BankBinSnapshot = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                    BankAccountNumberSnapshot = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReferenceCode = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    BankTransactionId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_AccountSnapshot", "([PaymentMethod] = 'Cash' AND [BankBinSnapshot] IS NULL AND [BankAccountNumberSnapshot] IS NULL)\nOR ([PaymentMethod] = 'BankTransfer' AND [BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL\n    AND DATALENGTH([BankBinSnapshot]) = 6 AND LEN([BankBinSnapshot]) = 6 AND [BankBinSnapshot] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'\n    AND LEN(LTRIM(RTRIM([BankAccountNumberSnapshot]))) > 0)");
                    table.CheckConstraint("CK_Payments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_Payments_BankTransaction", "[BankTransactionId] IS NULL OR ([PaymentType] = 'Deposit' AND [PaymentMethod] = 'BankTransfer')");
                    table.CheckConstraint("CK_Payments_PaymentMethod", "DATALENGTH([PaymentMethod]) = LEN([PaymentMethod]) AND [PaymentMethod] COLLATE Latin1_General_100_BIN2 IN ('Cash', 'BankTransfer')");
                    table.CheckConstraint("CK_Payments_PaymentType", "DATALENGTH([PaymentType]) = LEN([PaymentType]) AND [PaymentType] COLLATE Latin1_General_100_BIN2 IN ('Deposit', 'Final', 'Refund')");
                    table.CheckConstraint("CK_Payments_RefundReference", "[PaymentType] <> 'Refund' OR ([ReferenceCode] IS NOT NULL AND LEN(LTRIM(RTRIM([ReferenceCode]))) > 0)");
                    table.ForeignKey(
                        name: "FK_Payments_BankTransactions_BankTransactionId",
                        column: x => x.BankTransactionId,
                        principalTable: "BankTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Payments_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Payments_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RefundRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookingId = table.Column<int>(type: "int", nullable: true),
                    BankTransactionId = table.Column<long>(type: "bigint", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: false),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    ApprovedByUserId = table.Column<int>(type: "int", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    ResolvedByUserId = table.Column<int>(type: "int", nullable: true),
                    ResolutionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    RefundMethod = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    ReferenceCode = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    SettledAt = table.Column<DateTime>(type: "datetime2(0)", precision: 0, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefundRequests", x => x.Id);
                    table.CheckConstraint("CK_RefundRequests_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_RefundRequests_RefundMethod", "[RefundMethod] IS NULL OR (DATALENGTH([RefundMethod]) = LEN([RefundMethod]) AND [RefundMethod] COLLATE Latin1_General_100_BIN2 IN ('Cash', 'BankTransfer'))");
                    table.CheckConstraint("CK_RefundRequests_Source", "([BookingId] IS NOT NULL AND [BankTransactionId] IS NULL)\nOR ([BookingId] IS NULL AND [BankTransactionId] IS NOT NULL)");
                    table.CheckConstraint("CK_RefundRequests_State", "([Status] = 'Pending'\n    AND [ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL\n    AND [ResolvedAt] IS NULL AND [ResolvedByUserId] IS NULL\n    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)\nOR ([Status] = 'Approved'\n    AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL\n    AND [ResolvedAt] IS NULL AND [ResolvedByUserId] IS NULL\n    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)\nOR ([Status] = 'Completed'\n    AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL\n    AND [ResolvedAt] IS NOT NULL AND [ResolvedByUserId] IS NOT NULL\n    AND [RefundMethod] IS NOT NULL AND [ReferenceCode] IS NOT NULL AND [SettledAt] IS NOT NULL\n    AND LEN(LTRIM(RTRIM([ReferenceCode]))) > 0\n    AND (([BookingId] IS NOT NULL AND [PaymentId] IS NOT NULL)\n         OR ([BankTransactionId] IS NOT NULL AND [PaymentId] IS NULL)))\nOR ([Status] = 'Rejected'\n    AND [ResolvedAt] IS NOT NULL AND [ResolvedByUserId] IS NOT NULL\n    AND [ResolutionNote] IS NOT NULL AND LEN(LTRIM(RTRIM([ResolutionNote]))) > 0\n    AND (([ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL) OR ([ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL))\n    AND [PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL)");
                    table.CheckConstraint("CK_RefundRequests_Status", "DATALENGTH([Status]) = LEN([Status]) AND [Status] COLLATE Latin1_General_100_BIN2 IN ('Pending', 'Approved', 'Completed', 'Rejected')");
                    table.ForeignKey(
                        name: "FK_RefundRequests_BankTransactions_BankTransactionId",
                        column: x => x.BankTransactionId,
                        principalTable: "BankTransactions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RefundRequests_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RefundRequests_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RefundRequests_Users_ApprovedByUserId",
                        column: x => x.ApprovedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RefundRequests_Users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RefundRequests_Users_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CreatedAt",
                table: "AuditLogs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_EntityType_EntityId_CreatedAt",
                table: "AuditLogs",
                columns: new[] { "EntityType", "EntityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_UserId_CreatedAt",
                table: "AuditLogs",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_AuditLogs_ActorKey_Operation_RequestKey",
                table: "AuditLogs",
                columns: new[] { "ActorKey", "Operation", "RequestKey" },
                unique: true,
                filter: "[RequestKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BankTransactions_BankBin_AccountNumber_TransactionTime",
                table: "BankTransactions",
                columns: new[] { "BankBin", "AccountNumber", "TransactionTime" });

            migrationBuilder.CreateIndex(
                name: "IX_BankTransactions_BookingId",
                table: "BankTransactions",
                column: "BookingId");

            migrationBuilder.CreateIndex(
                name: "IX_BankTransactions_BranchId_Status_ReceivedAt",
                table: "BankTransactions",
                columns: new[] { "BranchId", "Status", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BankTransactions_Status_ReceivedAt",
                table: "BankTransactions",
                columns: new[] { "Status", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_BankTransactions_ManualPaymentId",
                table: "BankTransactions",
                column: "ManualPaymentId",
                unique: true,
                filter: "[ManualPaymentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_BankTransactions_Provider_ProviderTxnId",
                table: "BankTransactions",
                columns: new[] { "Provider", "ProviderTxnId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BookingPriceDetails_BookingId_Revision_StartTime",
                table: "BookingPriceDetails",
                columns: new[] { "BookingId", "Revision", "StartTime" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_BookingPriceDetails_BookingId_StartTime",
                table: "BookingPriceDetails",
                columns: new[] { "BookingId", "StartTime" },
                unique: true,
                filter: "[IsCurrent] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_BankBinSnapshot_BankAccountNumberSnapshot",
                table: "Bookings",
                columns: new[] { "BankBinSnapshot", "BankAccountNumberSnapshot" },
                filter: "[BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_CourtId_StartTime",
                table: "Bookings",
                columns: new[] { "CourtId", "StartTime" })
                .Annotation("SqlServer:Include", new[] { "EndTime", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_CustomerId_StartTime",
                table: "Bookings",
                columns: new[] { "CustomerId", "StartTime" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_CustomerId_Status_Channel",
                table: "Bookings",
                columns: new[] { "CustomerId", "Status", "Channel" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_Status_HoldExpiresAt",
                table: "Bookings",
                columns: new[] { "Status", "HoldExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_Status_StartTime",
                table: "Bookings",
                columns: new[] { "Status", "StartTime" });

            migrationBuilder.CreateIndex(
                name: "UX_Bookings_BookingCode",
                table: "Bookings",
                column: "BookingCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Bookings_FixedScheduleId_StartTime",
                table: "Bookings",
                columns: new[] { "FixedScheduleId", "StartTime" },
                unique: true,
                filter: "[FixedScheduleId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Bookings_PayRef",
                table: "Bookings",
                column: "PayRef",
                unique: true,
                filter: "[PayRef] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Branches_BankBin_BankAccountNumber",
                table: "Branches",
                columns: new[] { "BankBin", "BankAccountNumber" },
                unique: true,
                filter: "[BankBin] IS NOT NULL AND [BankAccountNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Branches_Name",
                table: "Branches",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Courts_BranchId_IsActive",
                table: "Courts",
                columns: new[] { "BranchId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_Courts_BranchId_Name",
                table: "Courts",
                columns: new[] { "BranchId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_FullName",
                table: "Customers",
                column: "FullName");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_OriginBranchId_IsActive",
                table: "Customers",
                columns: new[] { "OriginBranchId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_Customers_Email",
                table: "Customers",
                column: "Email",
                unique: true,
                filter: "[Email] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Customers_IsWalkIn",
                table: "Customers",
                column: "IsWalkIn",
                unique: true,
                filter: "[IsWalkIn] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_Customers_PhoneNumber",
                table: "Customers",
                column: "PhoneNumber",
                unique: true,
                filter: "[PhoneNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Customers_UserId",
                table: "Customers",
                column: "UserId",
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_ExternalLogins_Provider_ProviderSubject",
                table: "ExternalLogins",
                columns: new[] { "Provider", "ProviderSubject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ExternalLogins_UserId_Provider",
                table: "ExternalLogins",
                columns: new[] { "UserId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FixedSchedules_CourtId_DayOfWeek_IsActive",
                table: "FixedSchedules",
                columns: new[] { "CourtId", "DayOfWeek", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_FixedSchedules_CustomerId",
                table: "FixedSchedules",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "UX_MembershipTiers_MinPoints",
                table: "MembershipTiers",
                column: "MinPoints",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_MembershipTiers_Name",
                table: "MembershipTiers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_BookingId_PaymentTime",
                table: "Payments",
                columns: new[] { "BookingId", "PaymentTime" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_PaymentTime",
                table: "Payments",
                column: "PaymentTime")
                .Annotation("SqlServer:Include", new[] { "BookingId", "Amount", "PaymentType" });

            migrationBuilder.CreateIndex(
                name: "UX_Payments_BankTransactionId",
                table: "Payments",
                column: "BankTransactionId",
                unique: true,
                filter: "[BankTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PointTransactions_BookingId",
                table: "PointTransactions",
                column: "BookingId");

            migrationBuilder.CreateIndex(
                name: "IX_PointTransactions_CustomerId_CreatedAt",
                table: "PointTransactions",
                columns: new[] { "CustomerId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_PointTransactions_AdjustmentKey",
                table: "PointTransactions",
                column: "AdjustmentKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_PointTransactions_BookingId",
                table: "PointTransactions",
                column: "BookingId",
                unique: true,
                filter: "[Kind] = 'Award' AND [BookingId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_PointTransactions_CustomerId",
                table: "PointTransactions",
                column: "CustomerId",
                unique: true,
                filter: "[Kind] = 'Opening'");

            migrationBuilder.CreateIndex(
                name: "IX_PriceRules_DayType_IsActive_StartMinute",
                table: "PriceRules",
                columns: new[] { "DayType", "IsActive", "StartMinute" });

            migrationBuilder.CreateIndex(
                name: "UX_PriceRules_DayType_StartMinute",
                table: "PriceRules",
                columns: new[] { "DayType", "StartMinute" },
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_RefundRequests_BankTransactionId_Status",
                table: "RefundRequests",
                columns: new[] { "BankTransactionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RefundRequests_BookingId_Status",
                table: "RefundRequests",
                columns: new[] { "BookingId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RefundRequests_Status_RequestedAt",
                table: "RefundRequests",
                columns: new[] { "Status", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_RefundRequests_BankTransactionId_ReferenceCode",
                table: "RefundRequests",
                columns: new[] { "BankTransactionId", "ReferenceCode" },
                unique: true,
                filter: "[BankTransactionId] IS NOT NULL AND [ReferenceCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_RefundRequests_BookingId_ReferenceCode",
                table: "RefundRequests",
                columns: new[] { "BookingId", "ReferenceCode" },
                unique: true,
                filter: "[BookingId] IS NOT NULL AND [ReferenceCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_RefundRequests_PaymentId",
                table: "RefundRequests",
                column: "PaymentId",
                unique: true,
                filter: "[PaymentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Users_BranchId_Role_IsActive",
                table: "Users",
                columns: new[] { "BranchId", "Role", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_Users_Username",
                table: "Users",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerificationChallenges_CreatedAt",
                table: "VerificationChallenges",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_VerificationChallenges_Destination_Channel_Purpose_CreatedAt",
                table: "VerificationChallenges",
                columns: new[] { "Destination", "Channel", "Purpose", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VerificationChallenges_UserId_CreatedAt",
                table: "VerificationChallenges",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_VerificationChallenges_OpenFlow",
                table: "VerificationChallenges",
                columns: new[] { "FlowHash", "OperationHash", "Destination", "Channel", "Purpose" },
                unique: true,
                filter: "[SentAt] IS NOT NULL AND [ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_BankTransactions_Payments_ManualPaymentId",
                table: "BankTransactions",
                column: "ManualPaymentId",
                principalTable: "Payments",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BankTransactions_Branches_BranchId",
                table: "BankTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Courts_Branches_BranchId",
                table: "Courts");

            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Branches_OriginBranchId",
                table: "Customers");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Branches_BranchId",
                table: "Users");

            migrationBuilder.DropForeignKey(
                name: "FK_BankTransactions_Users_ResolvedByUserId",
                table: "BankTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Users_CreatedByUserId",
                table: "Bookings");

            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Users_CreatedByUserId",
                table: "Customers");

            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Users_UserId",
                table: "Customers");

            migrationBuilder.DropForeignKey(
                name: "FK_FixedSchedules_Users_CreatedByUserId",
                table: "FixedSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Users_CreatedByUserId",
                table: "Payments");

            migrationBuilder.DropForeignKey(
                name: "FK_BankTransactions_Bookings_BookingId",
                table: "BankTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Bookings_BookingId",
                table: "Payments");

            migrationBuilder.DropForeignKey(
                name: "FK_BankTransactions_Payments_ManualPaymentId",
                table: "BankTransactions");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "BookingCodeSequences");

            migrationBuilder.DropTable(
                name: "BookingPriceDetails");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "ExternalLogins");

            migrationBuilder.DropTable(
                name: "PointTransactions");

            migrationBuilder.DropTable(
                name: "PriceRules");

            migrationBuilder.DropTable(
                name: "RefundRequests");

            migrationBuilder.DropTable(
                name: "SystemSettings");

            migrationBuilder.DropTable(
                name: "VerificationChallenges");

            migrationBuilder.DropTable(
                name: "Branches");

            migrationBuilder.DropTable(
                name: "Users");

            migrationBuilder.DropTable(
                name: "Bookings");

            migrationBuilder.DropTable(
                name: "FixedSchedules");

            migrationBuilder.DropTable(
                name: "Courts");

            migrationBuilder.DropTable(
                name: "Customers");

            migrationBuilder.DropTable(
                name: "MembershipTiers");

            migrationBuilder.DropTable(
                name: "Payments");

            migrationBuilder.DropTable(
                name: "BankTransactions");
        }
    }
}
