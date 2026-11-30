using System.Data;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class SqlServerModelTests : IDisposable
{
    private readonly AppDbContext context = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer().Options);

    private IModel Model => context.GetService<IDesignTimeModel>().Model;

    // DATABASE_DESIGN v2.3 §2. A question mark marks an optional column.
    public static TheoryData<Type, string, string> Tables => new()
    {
        { typeof(Branch), "Branches",
            """
            Id:int Name:nvarchar(100) Address:nvarchar(250) Phone:varchar(20) IsActive:bit CreatedAt:datetime2(0)
            BankName:nvarchar(50)? BankBin:varchar(6)? BankAccountNumber:varchar(30)? BankAccountName:nvarchar(100)?
            RowVersion:rowversion
            """ },
        { typeof(Court), "Courts",
            """
            Id:int BranchId:int Name:nvarchar(80) CourtType:varchar(20) IsActive:bit CreatedAt:datetime2(0)
            RowVersion:rowversion
            """ },
        { typeof(User), "Users",
            """
            Id:int BranchId:int? Username:varchar(30) PasswordHash:nvarchar(100)? FullName:nvarchar(100)
            Role:varchar(20) IsActive:bit FailedLoginCount:int LockoutEnd:datetime2(0)? LastLoginAt:datetime2(0)?
            MustChangePassword:bit SecurityStamp:varchar(64) CreatedAt:datetime2(0) RowVersion:rowversion
            """ },
        { typeof(MembershipTier), "MembershipTiers",
            """
            Id:int Name:nvarchar(50) MinPoints:int DiscountPercent:decimal(5,2) Description:nvarchar(250)?
            RowVersion:rowversion
            """ },
        { typeof(Customer), "Customers",
            """
            Id:int UserId:int? MembershipTierId:int OriginBranchId:int? CreatedByUserId:int? FullName:nvarchar(100)
            PhoneNumber:varchar(20)? Email:nvarchar(254)? PhoneVerifiedAt:datetime2(0)? EmailVerifiedAt:datetime2(0)?
            TotalPoints:int IsActive:bit IsWalkIn:bit
            CreatedAt:datetime2(0) RowVersion:rowversion
            """ },
        { typeof(PriceRule), "PriceRules",
            """
            Id:int DayType:varchar(20) StartMinute:int EndMinute:int PricePerHour:decimal(18,0) IsActive:bit
            """ },
        { typeof(FixedSchedule), "FixedSchedules",
            """
            Id:int CourtId:int CustomerId:int DayOfWeek:int StartMinute:int EndMinute:int StartDate:date
            EndDate:date IsActive:bit CreatedByUserId:int CreatedAt:datetime2(0) RowVersion:rowversion
            """ },
        { typeof(Booking), "Bookings",
            """
            Id:int BookingCode:varchar(20) CourtId:int CustomerId:int FixedScheduleId:int? StartTime:datetime2(0)
            EndTime:datetime2(0) OriginalAmount:decimal(18,0) DiscountPercent:decimal(5,2) FinalAmount:decimal(18,0)
            DepositAmount:decimal(18,0) PaidAmount:decimal(18,0) DepositPercentSnapshot:decimal(5,2)
            DepositDeadlineHoursSnapshot:int FreeCancelHoursSnapshot:int NoShowGraceMinutesSnapshot:int
            BankTransferGraceMinutesSnapshot:int Status:varchar(20) BookingType:varchar(20) Channel:varchar(20)
            PayRef:varchar(10)? BankBinSnapshot:varchar(6)? BankAccountNumberSnapshot:varchar(30)?
            BankAccountNameSnapshot:nvarchar(100)? BankNameSnapshot:nvarchar(50)? CreatedAt:datetime2(0)
            CreatedByUserId:int? UpdatedAt:datetime2(0)? CancelledAt:datetime2(0)? CancelReason:nvarchar(250)?
            ContactName:nvarchar(100) ContactPhone:varchar(20)? Notes:nvarchar(500)? PriceRevision:int
            DepositDeadlineAt:datetime2(0)? HoldExpiresAt:datetime2(0)?
            CheckedInAt:datetime2(0)? CompletedAt:datetime2(0)? RowVersion:rowversion
            """ },
        { typeof(BookingPriceDetail), "BookingPriceDetails",
            """
            Id:int BookingId:int StartTime:datetime2(0) EndTime:datetime2(0) PricePerHour:decimal(18,0)
            Amount:decimal(18,1) Revision:int IsCurrent:bit
            """ },
        { typeof(Payment), "Payments",
            """
            Id:int BookingId:int Amount:decimal(18,0) PaymentMethod:varchar(20) PaymentType:varchar(20)
            PaymentTime:datetime2(0) BankBinSnapshot:varchar(6)? BankAccountNumberSnapshot:varchar(30)?
            Notes:nvarchar(500)? CreatedByUserId:int? ReferenceCode:varchar(100)? BankTransactionId:bigint?
            """ },
        { typeof(BankTransaction), "BankTransactions",
            """
            Id:bigint Provider:varchar(30) ProviderTxnId:varchar(100) ReferenceCode:varchar(100)?
            BankBin:varchar(6)? AccountNumber:varchar(30) Amount:decimal(18,0) IsIncoming:bit Content:nvarchar(500)?
            PayloadHash:varchar(64) TransactionTime:datetime2(0) ReceivedAt:datetime2(0) ProcessedAt:datetime2(0)?
            Status:varchar(20) BranchId:int? BookingId:int? ResolvedByUserId:int? ResolutionNote:nvarchar(500)?
            AppliedAmount:decimal(18,0) RefundedAmount:decimal(18,0) ManualPaymentId:int? RowVersion:rowversion
            """ },
        { typeof(RefundRequest), "RefundRequests",
            """
            Id:int BookingId:int? BankTransactionId:bigint? Amount:decimal(18,0) Reason:nvarchar(250)
            Status:varchar(20) RequestedAt:datetime2(0) RequestedByUserId:int? ApprovedAt:datetime2(0)?
            ApprovedByUserId:int? ResolvedAt:datetime2(0)? ResolvedByUserId:int? ResolutionNote:nvarchar(500)?
            PaymentId:int? RefundMethod:varchar(20)? ReferenceCode:varchar(100)? SettledAt:datetime2(0)?
            RowVersion:rowversion
            """ },
        { typeof(PointTransaction), "PointTransactions",
            """
            Id:int CustomerId:int BookingId:int? Kind:varchar(20) Points:int Reason:nvarchar(250)
            CreatedAt:datetime2(0) CreatedByUserId:int? AdjustmentKey:varchar(128)
            """ },
        { typeof(SystemSetting), "SystemSettings",
            """
            Key:varchar(80) Value:nvarchar(200) Description:nvarchar(250) RowVersion:rowversion
            """ },
        { typeof(AuditLog), "AuditLogs",
            """
            Id:bigint UserId:int? Username:nvarchar(30) ActorRole:varchar(20) ActorBranchId:int?
            Action:varchar(80) EntityType:varchar(80) EntityId:varchar(80)? Outcome:varchar(20)
            OldValues:nvarchar(max)? NewValues:nvarchar(max)? IpAddress:varchar(45)? CorrelationId:varchar(64)
            CreatedAt:datetime2(0) ActorKey:varchar(80)? Operation:varchar(80)? RequestKey:varchar(64)?
            RequestHash:varchar(64)? ResultJson:nvarchar(max)?
            """ },
        { typeof(DataProtectionKey), "DataProtectionKeys",
            """
            Id:int FriendlyName:nvarchar(200)? Xml:nvarchar(max)?
            """ },
        { typeof(BookingCodeSequence), "BookingCodeSequences",
            """
            BookingDate:date LastSequence:int
            """ },
        { typeof(ExternalLogin), "ExternalLogins",
            """
            Id:int UserId:int Provider:varchar(20) ProviderSubject:varchar(255) CreatedAt:datetime2(0) LastLoginAt:datetime2(0)?
            """ },
        { typeof(VerificationChallenge), "VerificationChallenges",
            """
            Id:int UserId:int? Destination:nvarchar(254) Channel:varchar(20) Purpose:varchar(20)
            FlowHash:varchar(64) OperationHash:varchar(64) CodeHash:varchar(64) KeyVersion:varchar(32)
            CreatedAt:datetime2(0) SentAt:datetime2(0)? ExpiresAt:datetime2(0)? NextResendAt:datetime2(0)?
            FailedAttempts:tinyint ConsumedAt:datetime2(0)? InvalidatedAt:datetime2(0)? RowVersion:rowversion
            """ },
    };

    [Fact]
    public void ModelContainsOnlyContractTablesAndNoSeedData()
    {
        Assert.Equal(19, Model.GetEntityTypes().Count());
        Assert.Equal(Tables.Select(row => (string)row[1]).Order(),
            Model.GetRelationalModel().Tables.Select(table => table.Name).Order());
        Assert.All(Model.GetEntityTypes(), entity => Assert.Empty(entity.GetSeedData()));
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void TablesHaveContractColumnsKeysAndConcurrency(Type clrType, string tableName, string columnContract)
    {
        var entity = Model.FindEntityType(clrType)!;
        Assert.Equal(tableName, entity.GetTableName());
        var table = StoreObjectIdentifier.Table(tableName, entity.GetSchema());
        var columns = columnContract.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(columns.Length, entity.GetProperties().Count());

        foreach (var column in columns)
        {
            var parts = column.Split(':');
            var property = entity.FindProperty(parts[0])!;
            var type = parts[1].TrimEnd('?');
            Assert.Equal(parts[0], property.GetColumnName(table));
            Assert.Equal(type, property.GetColumnType(table));
            Assert.Equal(parts[1].EndsWith('?'), property.IsNullable);
            Assert.False(property.IsShadowProperty());
            Assert.Null(property.GetDefaultValueSql());
            Assert.Equal(type == "rowversion", property.IsConcurrencyToken);

            if (type == "rowversion")
                Assert.Equal(ValueGenerated.OnAddOrUpdate, property.ValueGenerated);

            if (type == "datetime2(0)")
                Assert.Equal(0, property.GetPrecision());

            if (type.StartsWith("decimal(", StringComparison.Ordinal))
            {
                var numbers = type[8..^1].Split(',');
                Assert.Equal(int.Parse(numbers[0]), property.GetPrecision());
                Assert.Equal(int.Parse(numbers[1]), property.GetScale());
            }

            if (type.StartsWith("varchar(", StringComparison.Ordinal) || type.StartsWith("nvarchar(", StringComparison.Ordinal))
            {
                Assert.Equal(type[0] == 'n', property.IsUnicode());
                var length = type[(type.IndexOf('(') + 1)..^1];
                Assert.Equal(length == "max" ? null : (int?)int.Parse(length), property.GetMaxLength());
            }
        }

        var key = entity.FindPrimaryKey()!;
        var keyProperty = Assert.Single(key.Properties);
        var expectedKey = columns[0].Split(':')[0];
        Assert.Equal($"PK_{tableName}", key.GetName());
        Assert.Equal(expectedKey, keyProperty.Name);
        Assert.Equal(expectedKey == "Id" ? SqlServerValueGenerationStrategy.IdentityColumn : SqlServerValueGenerationStrategy.None,
            keyProperty.GetValueGenerationStrategy());
        Assert.Equal(expectedKey == "Id" ? ValueGenerated.OnAdd : ValueGenerated.Never, keyProperty.ValueGenerated);
    }

    [Fact]
    public void RelationalColumnsUseOnlySqlServerTypesFromThePhysicalContract()
    {
        // DATABASE_DESIGN §1 defines the permitted SQL type families, independently of the EF mapping.
        string[] allowedTypes = ["int", "bigint", "tinyint", "bit", "date", "datetime2", "decimal", "varchar", "nvarchar", "rowversion"];
        foreach (var table in Model.GetRelationalModel().Tables)
        {
            foreach (var column in table.Columns)
            {
                var typeFamily = column.StoreType.Split('(', 2)[0];
                Assert.True(allowedTypes.Contains(typeFamily, StringComparer.Ordinal),
                    $"{table.Name}.{column.Name} has an unsupported SQL type '{column.StoreType}'.");
            }
        }
    }

    // DATABASE_DESIGN §1 and §2.11/§2.15 define the two bigint identity exceptions.
    [Theory]
    [InlineData(typeof(BankTransaction), "BankTransactions")]
    [InlineData(typeof(AuditLog), "AuditLogs")]
    public void BigintPrimaryKeysAreGeneratedIdentities(Type clrType, string tableName)
    {
        var entity = Model.FindEntityType(clrType)!;
        var id = Assert.Single(entity.FindPrimaryKey()!.Properties);
        var table = Model.GetRelationalModel().FindTable(tableName, entity.GetSchema())!;
        var column = Assert.Single(table.PrimaryKey!.Columns);

        Assert.Equal("Id", id.Name);
        Assert.Equal(typeof(long), id.ClrType);
        Assert.Equal(ValueGenerated.OnAdd, id.ValueGenerated);
        Assert.Equal(SqlServerValueGenerationStrategy.IdentityColumn, id.GetValueGenerationStrategy());
        Assert.Equal("Id", column.Name);
        Assert.Equal("bigint", column.StoreType);
        Assert.False(column.IsNullable);
    }

    [Fact]
    public void BankTransactionAndAuditForeignKeysMatchTheirPrincipalTypes()
    {
        // DATABASE_DESIGN §2.10–§2.12 and §2.15. AuditLogs has outgoing FKs only.
        string[] expected =
        [
            "Payments.BankTransactionId:bigint->BankTransactions.Id",
            "RefundRequests.BankTransactionId:bigint->BankTransactions.Id",
            "BankTransactions.BranchId:int->Branches.Id",
            "BankTransactions.BookingId:int->Bookings.Id",
            "BankTransactions.ResolvedByUserId:int->Users.Id",
            "BankTransactions.ManualPaymentId:int->Payments.Id",
            "AuditLogs.UserId:int->Users.Id",
            "AuditLogs.ActorBranchId:int->Branches.Id",
        ];

        string[] tables = ["BankTransactions", "AuditLogs"];
        var constraints = Model.GetRelationalModel().Tables.SelectMany(table => table.ForeignKeyConstraints)
            .Where(fk => tables.Contains(fk.Table.Name) || tables.Contains(fk.PrincipalTable.Name));
        var actual = new List<string>();
        foreach (var constraint in constraints)
        {
            var dependent = Assert.Single(constraint.Columns);
            var principal = Assert.Single(constraint.PrincipalColumns);
            var fk = Assert.Single(constraint.MappedForeignKeys);
            var dependentProperty = Assert.Single(fk.Properties);
            var principalProperty = Assert.Single(fk.PrincipalKey.Properties);
            var expectedClrType = principal.StoreType == "bigint" ? typeof(long) : typeof(int);

            Assert.Equal(expectedClrType, principalProperty.ClrType);
            Assert.Equal(expectedClrType, Nullable.GetUnderlyingType(dependentProperty.ClrType));
            Assert.Equal(principal.StoreType, dependent.StoreType);
            Assert.True(dependent.IsNullable);
            Assert.False(principal.IsNullable);
            Assert.Equal(ReferentialAction.NoAction, constraint.OnDeleteAction);
            actual.Add($"{constraint.Table.Name}.{dependent.Name}:{dependent.StoreType}->" +
                $"{constraint.PrincipalTable.Name}.{principal.Name}");
        }

        Assert.Equal(expected.Order(), actual.Order());
    }

    [Fact]
    public void DC10_ForeignKeysMatchTheContractAndUseNoAction()
    {
        string[] expected =
        [
            "Courts.BranchId->Branches.Id",
            "Users.BranchId->Branches.Id",
            "Customers.UserId->Users.Id",
            "Customers.MembershipTierId->MembershipTiers.Id",
            "Customers.OriginBranchId->Branches.Id",
            "Customers.CreatedByUserId->Users.Id",
            "FixedSchedules.CourtId->Courts.Id",
            "FixedSchedules.CustomerId->Customers.Id",
            "FixedSchedules.CreatedByUserId->Users.Id",
            "Bookings.CourtId->Courts.Id",
            "Bookings.CustomerId->Customers.Id",
            "Bookings.FixedScheduleId->FixedSchedules.Id",
            "Bookings.CreatedByUserId->Users.Id",
            "BookingPriceDetails.BookingId->Bookings.Id",
            "Payments.BookingId->Bookings.Id",
            "Payments.CreatedByUserId->Users.Id",
            "Payments.BankTransactionId->BankTransactions.Id",
            "BankTransactions.BranchId->Branches.Id",
            "BankTransactions.BookingId->Bookings.Id",
            "BankTransactions.ResolvedByUserId->Users.Id",
            "BankTransactions.ManualPaymentId->Payments.Id",
            "RefundRequests.BookingId->Bookings.Id",
            "RefundRequests.BankTransactionId->BankTransactions.Id",
            "RefundRequests.RequestedByUserId->Users.Id",
            "RefundRequests.ApprovedByUserId->Users.Id",
            "RefundRequests.ResolvedByUserId->Users.Id",
            "RefundRequests.PaymentId->Payments.Id",
            "PointTransactions.CustomerId->Customers.Id",
            "PointTransactions.BookingId->Bookings.Id",
            "PointTransactions.CreatedByUserId->Users.Id",
            "AuditLogs.UserId->Users.Id",
            "AuditLogs.ActorBranchId->Branches.Id",
            "ExternalLogins.UserId->Users.Id",
            "VerificationChallenges.UserId->Users.Id",
        ];

        var foreignKeys = Model.GetEntityTypes().SelectMany(entity => entity.GetForeignKeys()).ToArray();
        Assert.Equal(expected.Order(), foreignKeys.Select(fk =>
            $"{fk.DeclaringEntityType.GetTableName()}.{Assert.Single(fk.Properties).Name}->" +
            $"{fk.PrincipalEntityType.GetTableName()}.{Assert.Single(fk.PrincipalKey.Properties).Name}").Order());
        Assert.All(foreignKeys, fk =>
        {
            Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior);
            Assert.False(Assert.Single(fk.Properties).IsShadowProperty());
            Assert.StartsWith("FK_", fk.GetConstraintName());
        });
        Assert.All(Model.GetRelationalModel().Tables.SelectMany(table => table.ForeignKeyConstraints),
            fk => Assert.Equal(ReferentialAction.NoAction, fk.OnDeleteAction));
    }

    [Fact]
    public void ContractIndexesHaveExactKeysFiltersAndIncludes()
    {
        // A leading plus marks a unique index.
        string[] expected =
        [
            "+Branches.Name||",
            "+Branches.BankBin,BankAccountNumber|[BankBin] IS NOT NULL AND [BankAccountNumber] IS NOT NULL|",
            "+Courts.BranchId,Name||",
            "Courts.BranchId,IsActive||",
            "+Users.Username||",
            "Users.BranchId,Role,IsActive||",
            "+MembershipTiers.Name||",
            "+MembershipTiers.MinPoints||",
            "+Customers.PhoneNumber|[PhoneNumber] IS NOT NULL|",
            "+Customers.Email|[Email] IS NOT NULL|",
            "+Customers.UserId|[UserId] IS NOT NULL|",
            "+Customers.IsWalkIn|[IsWalkIn] = 1|",
            "Customers.OriginBranchId,IsActive||",
            "Customers.FullName||",
            "PriceRules.DayType,IsActive,StartMinute||",
            "+PriceRules.DayType,StartMinute|[IsActive] = 1|",
            "FixedSchedules.CourtId,DayOfWeek,IsActive||",
            "FixedSchedules.CustomerId||",
            "+Bookings.BookingCode||",
            "+Bookings.PayRef|[PayRef] IS NOT NULL|",
            "+Bookings.FixedScheduleId,StartTime|[FixedScheduleId] IS NOT NULL|",
            "Bookings.CourtId,StartTime||EndTime,Status",
            "Bookings.CustomerId,Status,Channel||",
            "Bookings.CustomerId,StartTime||",
            "Bookings.Status,HoldExpiresAt||",
            "Bookings.Status,StartTime||",
            "Bookings.BankBinSnapshot,BankAccountNumberSnapshot|[BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL|",
            "+BookingPriceDetails.BookingId,Revision,StartTime||",
            "+BookingPriceDetails.BookingId,StartTime|[IsCurrent] = 1|",
            "+Payments.BankTransactionId|[BankTransactionId] IS NOT NULL|",
            "Payments.BookingId,PaymentTime||",
            "Payments.PaymentTime||BookingId,Amount,PaymentType",
            "+BankTransactions.Provider,ProviderTxnId||",
            "+BankTransactions.ManualPaymentId|[ManualPaymentId] IS NOT NULL|",
            "BankTransactions.Status,ReceivedAt||",
            "BankTransactions.BookingId||",
            "BankTransactions.BranchId,Status,ReceivedAt||",
            "BankTransactions.BankBin,AccountNumber,TransactionTime||",
            "+RefundRequests.PaymentId|[PaymentId] IS NOT NULL|",
            "+RefundRequests.BookingId,ReferenceCode|[BookingId] IS NOT NULL AND [ReferenceCode] IS NOT NULL|",
            "+RefundRequests.BankTransactionId,ReferenceCode|[BankTransactionId] IS NOT NULL AND [ReferenceCode] IS NOT NULL|",
            "RefundRequests.BookingId,Status||",
            "RefundRequests.BankTransactionId,Status||",
            "RefundRequests.Status,RequestedAt||",
            "+PointTransactions.AdjustmentKey||",
            "+PointTransactions.BookingId|[Kind] = 'Award' AND [BookingId] IS NOT NULL|",
            "+PointTransactions.CustomerId|[Kind] = 'Opening'|",
            "PointTransactions.CustomerId,CreatedAt||",
            "PointTransactions.BookingId||",
            "AuditLogs.CreatedAt||",
            "AuditLogs.EntityType,EntityId,CreatedAt||",
            "AuditLogs.UserId,CreatedAt||",
            "+AuditLogs.ActorKey,Operation,RequestKey|[RequestKey] IS NOT NULL|",
            "+ExternalLogins.Provider,ProviderSubject||",
            "+ExternalLogins.UserId,Provider||",
            "VerificationChallenges.Destination,Channel,Purpose,CreatedAt||",
            "VerificationChallenges.UserId,CreatedAt||",
            "VerificationChallenges.CreatedAt||",
            "+VerificationChallenges.FlowHash,OperationHash,Destination,Channel,Purpose|[SentAt] IS NOT NULL AND [ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL|",
        ];

        var indexes = Model.GetEntityTypes().SelectMany(entity => entity.GetIndexes()).ToArray();
        Assert.Equal(expected.Order(), indexes.Select(index =>
            $"{(index.IsUnique ? "+" : "")}{index.DeclaringEntityType.GetTableName()}." +
            $"{string.Join(",", index.Properties.Select(property => property.Name))}|{index.GetFilter()}|" +
            $"{string.Join(",", index.GetIncludeProperties() ?? [])}").Order());

        Assert.All(indexes, index => Assert.StartsWith(index.IsUnique ? "UX_" : "IX_", index.GetDatabaseName()));
        Assert.Equal("Latin1_General_100_CI_AS", Model.FindEntityType(typeof(User))!.FindProperty(nameof(User.Username))!.GetCollation());
    }

    [Fact]
    public void DC06_EnumsUseStringConversionsAndApprovedCheckValues()
    {
        (Type Entity, string Property, string Values)[] expected =
        [
            (typeof(Court), "CourtType", "Standard,VIP"),
            (typeof(User), "Role", "Admin,Manager,Staff,Customer"),
            (typeof(PriceRule), "DayType", "Weekday,Weekend"),
            (typeof(Booking), "Status", "Pending,Confirmed,CheckedIn,Completed,Cancelled,NoShow"),
            (typeof(Booking), "BookingType", "Single,Fixed,WalkIn"),
            (typeof(Booking), "Channel", "Counter,Online,System"),
            (typeof(Payment), "PaymentMethod", "Cash,BankTransfer"),
            (typeof(Payment), "PaymentType", "Deposit,Final,Refund"),
            (typeof(BankTransaction), "Status", "Received,Matched,Partial,Excess,NeedsReview,LateOrInvalid,Unmatched,Ignored,Resolved"),
            (typeof(RefundRequest), "Status", "Pending,Approved,Completed,Rejected"),
            (typeof(RefundRequest), "RefundMethod", "Cash,BankTransfer"),
            (typeof(PointTransaction), "Kind", "Opening,Award,Adjustment,Manual"),
            (typeof(AuditLog), "Outcome", "Succeeded,Denied,Failed"),
            (typeof(ExternalLogin), "Provider", "Google"),
            (typeof(VerificationChallenge), "Channel", "Email,Sms"),
            (typeof(VerificationChallenge), "Purpose", "Register,VerifyEmail,VerifyPhone,ChangeEmail,ChangePhone,ResetPassword"),
        ];

        foreach (var (entityType, propertyName, values) in expected)
        {
            var entity = Model.FindEntityType(entityType)!;
            var property = entity.FindProperty(propertyName)!;
            var converter = property.GetTypeMapping().Converter!;
            var enumType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            var names = values.Split(',');
            Assert.Equal(names, Enum.GetNames(enumType));
            Assert.Equal(typeof(string), converter.ProviderClrType);
            foreach (var name in names)
            {
                Assert.Equal(name, converter.ConvertToProvider(Enum.Parse(enumType, name)));
            }

            var list = string.Join(", ", names.Select(name => $"'{name}'"));
            Assert.Contains($"IN ({list})", Check(entityType, propertyName));
        }
    }

    [Fact]
    public void BookingAndPricingChecksCoverSlotAndStateBoundaries()
    {
        Assert.Contains("[StartMinute] >= 360 AND [StartMinute] < [EndMinute] AND [EndMinute] <= 1440",
            Check(typeof(PriceRule), "Slot"));
        Assert.Contains("[StartMinute] % 30 = 0 AND [EndMinute] % 30 = 0", Check(typeof(PriceRule), "Slot"));
        Assert.Contains("[PricePerHour] BETWEEN 0 AND 100000000", Check(typeof(PriceRule), "PricePerHour"));

        var slot = Check(typeof(Booking), "Slot");
        Assert.Contains("[EndTime] > [StartTime]", slot);
        Assert.Contains("DATEPART(hour, [StartTime]) >= 6", slot);
        Assert.Contains("DATEDIFF(day, [StartTime], [EndTime]) = 1 AND CONVERT(time(0), [EndTime]) = '00:00:00'", slot);
        Assert.Contains("DATEDIFF_BIG(minute, [StartTime], [EndTime]) BETWEEN 60 AND 1080", slot);
        Assert.Contains("[DepositAmount] BETWEEN 0 AND [FinalAmount] AND [PaidAmount] >= 0", Check(typeof(Booking), "Amounts"));
        var deadlines = Check(typeof(Booking), "Deadlines");
        Assert.Contains("[DepositDeadlineAt] IS NOT NULL AND [HoldExpiresAt] IS NOT NULL AND [Channel] = 'Online'", deadlines);
        Assert.Contains("[HoldExpiresAt] <= [StartTime]", deadlines);
        Assert.Contains("[Status] <> 'Completed' OR [CompletedAt] IS NOT NULL", Check(typeof(Booking), "StateTimestamps"));
        Assert.Contains("[Amount] = [PricePerHour] / 2.0", Check(typeof(BookingPriceDetail), "Amount"));
    }

    [Fact]
    public void BranchScopeWalkInAndPointChecksHaveExplicitNullConditions()
    {
        var branch = Check(typeof(User), "RoleBranch");
        Assert.Contains("[Role] IN ('Manager', 'Staff') AND [BranchId] IS NOT NULL", branch);
        Assert.Contains("[Role] IN ('Admin', 'Customer') AND [BranchId] IS NULL", branch);

        var walkIn = Check(typeof(Customer), "WalkIn");
        Assert.Contains("[IsWalkIn] = 1 AND [PhoneNumber] IS NULL AND [Email] IS NULL AND [UserId] IS NULL", walkIn);
        Assert.Contains("[IsWalkIn] = 0 AND ([PhoneNumber] IS NOT NULL OR [Email] IS NOT NULL)", walkIn);
        Assert.Contains("[Kind] = 'Award' AND [BookingId] IS NOT NULL AND [Points] > 0",
            Check(typeof(PointTransaction), "KindSource"));
        Assert.Equal("[Points] <> 0", Check(typeof(PointTransaction), "Points"));
    }

    [Fact]
    public void DC12_OnlyCustomerCanOmitPasswordAndGoogleSubjectIsCaseSensitive()
    {
        var check = Check(typeof(User), "PasswordHash");
        Assert.Contains("[PasswordHash] IS NULL AND [Role] = 'Customer' AND [MustChangePassword] = 0", check);
        Assert.Contains("[PasswordHash] IS NOT NULL AND LEN(LTRIM(RTRIM([PasswordHash]))) > 0", check);

        var external = Model.FindEntityType(typeof(ExternalLogin))!;
        Assert.True(Assert.Single(external.GetForeignKeys()).IsRequired);
        Assert.Equal("Latin1_General_100_BIN2", external.FindProperty(nameof(ExternalLogin.ProviderSubject))!.GetCollation());
        Assert.Equal("[LastLoginAt] IS NULL OR [LastLoginAt] >= [CreatedAt]", Check(typeof(ExternalLogin), "LastLoginAt"));
    }

    [Fact]
    public void DC13_ChallengeChecksBindScopeAndGuardExactTimeWindowsAndTerminalState()
    {
        var entity = Model.FindEntityType(typeof(VerificationChallenge))!;
        Assert.False(Assert.Single(entity.GetForeignKeys()).IsRequired);
        Assert.Equal(typeof(byte), entity.FindProperty(nameof(VerificationChallenge.FailedAttempts))!.ClrType);

        var scope = Check(typeof(VerificationChallenge), "Scope");
        Assert.Contains("[Purpose] = 'Register' AND [UserId] IS NULL", scope);
        Assert.Contains("[Purpose] <> 'Register' AND [UserId] IS NOT NULL", scope);
        Assert.Contains("('VerifyEmail', 'ChangeEmail') AND [Channel] = 'Email'", scope);
        Assert.Contains("('VerifyPhone', 'ChangePhone') AND [Channel] = 'Sms'", scope);

        var window = Check(typeof(VerificationChallenge), "SendWindow");
        Assert.Contains("[SentAt] IS NULL AND [ExpiresAt] IS NULL AND [NextResendAt] IS NULL", window);
        Assert.Contains("[SentAt] IS NOT NULL AND [ExpiresAt] IS NOT NULL AND [NextResendAt] IS NOT NULL", window);
        Assert.Contains("DATEDIFF_BIG(second, [SentAt], [ExpiresAt]) = 900", window);
        Assert.Contains("DATEDIFF_BIG(second, [SentAt], [NextResendAt]) = 30", window);
        Assert.Contains("[FailedAttempts] < 5 OR [InvalidatedAt] IS NOT NULL", Check(typeof(VerificationChallenge), "Attempts"));
        Assert.Contains("[ConsumedAt] IS NULL OR ([InvalidatedAt] IS NULL AND [SentAt] IS NOT NULL", Check(typeof(VerificationChallenge), "TerminalState"));
        Assert.Contains("[ConsumedAt] < [ExpiresAt]", Check(typeof(VerificationChallenge), "TerminalState"));
    }

    [Fact]
    public void DC03_VerifiedContactRequiresItsOwnDestinationAndOneProofForLinkedUsers()
    {
        var entity = Model.FindEntityType(typeof(Customer))!;
        Assert.Equal("Latin1_General_100_CI_AS", entity.FindProperty(nameof(Customer.Email))!.GetCollation());
        var check = Check(typeof(Customer), "VerifiedContact");
        Assert.Contains("[UserId] IS NULL OR [PhoneVerifiedAt] IS NOT NULL OR [EmailVerifiedAt] IS NOT NULL", check);
        Assert.Contains("[PhoneVerifiedAt] IS NULL OR ([PhoneNumber] IS NOT NULL AND [PhoneVerifiedAt] >= [CreatedAt])", check);
        Assert.Contains("[EmailVerifiedAt] IS NULL OR ([Email] IS NOT NULL AND [EmailVerifiedAt] >= [CreatedAt])", check);
    }

    [Fact]
    public void DC14_ContactSnapshotRequiresNameAndAnExplicitlyPresentOnlinePhone()
    {
        var check = Check(typeof(Booking), "ContactSnapshot");
        Assert.Contains("LEN(LTRIM(RTRIM([ContactName]))) > 0", check);
        Assert.Contains("[Channel] <> 'Online' AND [ContactPhone] IS NULL", check);
        Assert.Contains("OR ([ContactPhone] IS NOT NULL AND DATALENGTH([ContactPhone]) = 10", check);
        Assert.Contains("[ContactPhone] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'", check);
    }

    [Fact]
    public void D17b_PaymentSnapshotAndInboxBinChecksAreNullSafe()
    {
        var snapshot = Check(typeof(Payment), "AccountSnapshot");
        Assert.Contains("[PaymentMethod] = 'Cash' AND [BankBinSnapshot] IS NULL AND [BankAccountNumberSnapshot] IS NULL", snapshot);
        Assert.Contains("[PaymentMethod] = 'BankTransfer' AND [BankBinSnapshot] IS NOT NULL AND [BankAccountNumberSnapshot] IS NOT NULL", snapshot);
        Assert.Contains("DATALENGTH([BankBinSnapshot]) = 6", snapshot);
        Assert.Contains("[BankBinSnapshot] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'", snapshot);
        Assert.Contains("LEN(LTRIM(RTRIM([BankAccountNumberSnapshot]))) > 0", snapshot);
        Assert.Equal("[Amount] > 0", Check(typeof(Payment), "Amount"));

        var inboxBin = Check(typeof(BankTransaction), "BankBin");
        Assert.Contains("[BankBin] IS NULL OR (DATALENGTH([BankBin]) = 6", inboxBin);
        Assert.Contains("[BankBin] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'", inboxBin);

        AssertBankLink<Payment, BankTransaction>(nameof(Payment.BankTransactionId));
        AssertBankLink<BankTransaction, Payment>(nameof(BankTransaction.ManualPaymentId));
    }

    [Fact]
    public void RefundChecksRequireOneSourceAndSettlementEvidenceByState()
    {
        var source = Check(typeof(RefundRequest), "Source");
        Assert.Contains("[BookingId] IS NOT NULL AND [BankTransactionId] IS NULL", source);
        Assert.Contains("[BookingId] IS NULL AND [BankTransactionId] IS NOT NULL", source);

        var states = Check(typeof(RefundRequest), "State").Split("OR ([Status] = '");
        Assert.Collection(states,
            pending =>
            {
                Assert.Contains("'Pending'", pending);
                Assert.Contains("[ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL", pending);
                Assert.Contains("[PaymentId] IS NULL AND [RefundMethod] IS NULL AND [ReferenceCode] IS NULL AND [SettledAt] IS NULL", pending);
            },
            approved =>
            {
                Assert.StartsWith("Approved'", approved);
                Assert.Contains("[ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL", approved);
                Assert.Contains("[ResolvedAt] IS NULL AND [ResolvedByUserId] IS NULL", approved);
                Assert.Contains("[SettledAt] IS NULL", approved);
            },
            completed =>
            {
                Assert.StartsWith("Completed'", completed);
                Assert.Contains("[ResolvedAt] IS NOT NULL AND [ResolvedByUserId] IS NOT NULL", completed);
                Assert.Contains("[RefundMethod] IS NOT NULL AND [ReferenceCode] IS NOT NULL AND [SettledAt] IS NOT NULL", completed);
                Assert.Contains("[BookingId] IS NOT NULL AND [PaymentId] IS NOT NULL", completed);
                Assert.Contains("[BankTransactionId] IS NOT NULL AND [PaymentId] IS NULL", completed);
            },
            rejected =>
            {
                Assert.StartsWith("Rejected'", rejected);
                Assert.Contains("[ResolutionNote] IS NOT NULL", rejected);
                Assert.Contains("[PaymentId] IS NULL", rejected);
                Assert.Contains("[SettledAt] IS NULL", rejected);
            });
    }

    [Fact]
    public void AuditReceiptFieldsAreAllNullOrAllPresentOnSuccess()
    {
        var check = Check(typeof(AuditLog), "Receipt");
        Assert.Contains("[ActorKey] IS NULL AND [Operation] IS NULL AND [RequestKey] IS NULL AND [RequestHash] IS NULL AND [ResultJson] IS NULL", check);
        Assert.Contains("[ActorKey] IS NOT NULL AND [Operation] IS NOT NULL AND [RequestKey] IS NOT NULL AND [RequestHash] IS NOT NULL AND [ResultJson] IS NOT NULL", check);
        Assert.Contains("AND [Outcome] = 'Succeeded'", check);
    }

    [Fact]
    public void D17a_UsesOfficialDataProtectionKeySetAndGeneratesSchemaOffline()
    {
        IDataProtectionKeyContext keyContext = context;
        Assert.Same(context.Set<DataProtectionKey>(), keyContext.DataProtectionKeys);
        var keyEntity = Model.FindEntityType(typeof(DataProtectionKey))!;
        Assert.Equal(typeof(int), keyEntity.FindProperty(nameof(DataProtectionKey.Id))!.ClrType);
        Assert.Equal(typeof(string), keyEntity.FindProperty(nameof(DataProtectionKey.FriendlyName))!.ClrType);
        Assert.Equal(typeof(string), keyEntity.FindProperty(nameof(DataProtectionKey.Xml))!.ClrType);

        var script = context.Database.GenerateCreateScript();
        Assert.Equal(19, script.Split("CREATE TABLE ").Length - 1);
        Assert.Contains("CREATE TABLE [DataProtectionKeys]", script);
        Assert.Contains("[FriendlyName] nvarchar(200) NULL", script);
        Assert.Contains("[Xml] nvarchar(max) NULL", script);
        Assert.Contains("CONSTRAINT [CK_RefundRequests_Source] CHECK", script);
        Assert.Contains("CREATE UNIQUE INDEX [UX_Payments_BankTransactionId]", script);
        Assert.Contains("CREATE UNIQUE INDEX [UX_BankTransactions_ManualPaymentId]", script);
        Assert.DoesNotContain("ON DELETE CASCADE", script);
        Assert.Equal(ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    private string Check(Type type, string suffix)
    {
        var entity = Model.FindEntityType(type)!;
        return Assert.Single(entity.GetCheckConstraints(), check => check.Name == $"CK_{entity.GetTableName()}_{suffix}").Sql;
    }

    private void AssertBankLink<TDependent, TPrincipal>(string foreignKey)
    {
        var entity = Model.FindEntityType(typeof(TDependent))!;
        var link = Assert.Single(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(TPrincipal));
        Assert.Equal(foreignKey, Assert.Single(link.Properties).Name);
        Assert.False(link.IsRequired);
        Assert.True(link.IsUnique);
        Assert.Equal(DeleteBehavior.NoAction, link.DeleteBehavior);
    }

    public void Dispose() => context.Dispose();
}
