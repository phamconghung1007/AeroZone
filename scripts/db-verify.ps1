#Requires -Version 7
param(
    [ValidateSet('ApplyMigration', 'GrantAuthentication', 'Seed', 'Verify', 'VerifyFixtures', 'VerifyPermissions', 'Counts', 'SqlTests', 'AllTests', 'ListMigrations')]
    [string] $Action = 'Verify'
)
if ($Action -in @('SqlTests', 'AllTests')) {
    $mode = if ($Action -eq 'SqlTests') { 'Sql' } else { 'Full' }
    & "$PSScriptRoot/test.ps1" -Mode $mode
    return
}
. "$PSScriptRoot/db-common.ps1"

function Invoke-ContainerSql([string] $Statement) {
    ($Statement + "`nGO") | & docker exec -i aerozone-sql sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 5 -h -1 -W -r 1'
    if ($LASTEXITCODE -ne 0) { throw "AeroZone container SQL command failed (exit $LASTEXITCODE)." }
}

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet command failed (exit $LASTEXITCODE)." }
}

function Grant-AuthenticationPermissions {
    $grant = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'auth-permissions.sql')
    Invoke-ContainerSql ("USE [AeroZoneDb];`n" + $grant)
}

function Test-RuntimePermissions([string] $Password) {
    $statement = @'
SET NOCOUNT ON;
IF ORIGINAL_LOGIN() <> N'aerozone_app' OR USER_NAME() <> N'aerozone_app'
    OR DB_NAME() <> N'AeroZoneDb'
    OR COALESCE(IS_SRVROLEMEMBER(N'sysadmin'), -1) <> 0
    OR COALESCE(IS_SRVROLEMEMBER(N'securityadmin'), -1) <> 0
    OR COALESCE(IS_ROLEMEMBER(N'db_owner'), -1) <> 0
    OR COALESCE(IS_ROLEMEMBER(N'db_ddladmin'), -1) <> 0
    OR COALESCE(IS_ROLEMEMBER(N'db_datawriter'), -1) <> 0
    OR COALESCE(IS_ROLEMEMBER(N'db_datareader'), -1) <> 1
    THROW 51005, 'Runtime login or role membership is unexpected.', 1;

IF EXISTS (
    SELECT 1 FROM sys.fn_my_permissions(NULL, N'SERVER')
    WHERE permission_name IN (N'CONTROL SERVER', N'ALTER ANY LOGIN', N'CREATE LOGIN', N'ALTER ANY SERVER ROLE', N'IMPERSONATE ANY LOGIN')
) OR EXISTS (
    SELECT 1 FROM sys.fn_my_permissions(NULL, N'DATABASE')
    WHERE permission_name IN (N'CONTROL', N'ALTER', N'CREATE TABLE', N'CREATE SCHEMA', N'ALTER ANY SCHEMA',
        N'ALTER ANY USER', N'ALTER ANY ROLE', N'INSERT', N'UPDATE', N'DELETE', N'TAKE OWNERSHIP')
) OR COALESCE(HAS_PERMS_BY_NAME(N'dbo', N'SCHEMA', N'ALTER'), -1) <> 0
    THROW 51006, 'Runtime login has unexpected administration or write permissions.', 1;

IF (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo')) <> 20
    OR EXISTS (
        SELECT 1
        FROM sys.tables AS t
        CROSS APPLY (VALUES (N'SELECT', 1),
            (N'INSERT', CASE WHEN t.name IN (N'AuditLogs', N'Users', N'Customers', N'ExternalLogins', N'VerificationChallenges', N'Branches', N'Courts', N'MembershipTiers', N'PriceRules', N'FixedSchedules', N'Bookings', N'BookingPriceDetails', N'BookingCodeSequences', N'Payments', N'PointTransactions', N'RefundRequests') THEN 1 ELSE 0 END),
            (N'UPDATE', 0), (N'DELETE', CASE WHEN t.name IN (N'ExternalLogins', N'MembershipTiers') THEN 1 ELSE 0 END),
            (N'ALTER', 0), (N'CONTROL', 0), (N'TAKE OWNERSHIP', 0)) AS p(permission_name, expected)
        WHERE t.schema_id = SCHEMA_ID(N'dbo')
            AND COALESCE(HAS_PERMS_BY_NAME(N'dbo.' + QUOTENAME(t.name), N'OBJECT', p.permission_name), -1) <> p.expected
    )
    THROW 51007, 'Runtime table permissions differ from the approved policy.', 1;

IF EXISTS (
    SELECT 1 FROM sys.tables AS t JOIN sys.columns AS c ON c.object_id = t.object_id
    WHERE t.schema_id = SCHEMA_ID(N'dbo') AND
      COALESCE(HAS_PERMS_BY_NAME(N'dbo.' + QUOTENAME(t.name), N'OBJECT', N'UPDATE', c.name, N'COLUMN'), -1)
        <> CASE WHEN t.name = N'Users' AND c.name IN (N'FailedLoginCount', N'LockoutEnd', N'LastLoginAt', N'PasswordHash', N'SecurityStamp', N'MustChangePassword', N'Username', N'FullName', N'Role', N'BranchId', N'IsActive')
                 OR t.name = N'Branches' AND c.name IN (N'Name', N'Address', N'Phone', N'IsActive', N'BankName', N'BankBin', N'BankAccountName', N'BankAccountNumber')
                 OR t.name = N'Courts' AND c.name IN (N'Name', N'CourtType', N'IsActive')
                 OR t.name = N'Customers' AND c.name IN (N'Email', N'EmailVerifiedAt', N'PhoneNumber', N'PhoneVerifiedAt', N'FullName', N'IsActive', N'TotalPoints', N'MembershipTierId')
                 OR t.name = N'MembershipTiers' AND c.name IN (N'Name', N'MinPoints', N'DiscountPercent', N'Description')
                 OR t.name = N'SystemSettings' AND c.name = N'Value'
                 OR t.name = N'PriceRules' AND c.name = N'IsActive'
                 OR t.name = N'BookingCodeSequences' AND c.name = N'LastSequence'
                 OR t.name = N'FixedSchedules' AND c.name = N'IsActive'
                 OR t.name = N'Bookings' AND c.name IN (N'PaidAmount', N'Status', N'UpdatedAt', N'CheckedInAt', N'CompletedAt', N'CancelledAt', N'CancelReason')
                 OR t.name = N'RefundRequests' AND c.name IN (N'Status', N'ApprovedAt', N'ApprovedByUserId', N'ResolvedAt', N'ResolvedByUserId', N'ResolutionNote', N'PaymentId', N'RefundMethod', N'ReferenceCode', N'SettledAt')
                 OR t.name = N'BankTransactions' AND c.name = N'RefundedAmount'
                 OR t.name = N'ExternalLogins' AND c.name = N'LastLoginAt'
                 OR t.name = N'VerificationChallenges' AND c.name IN (N'SentAt', N'ExpiresAt', N'NextResendAt', N'FailedAttempts', N'ConsumedAt', N'InvalidatedAt')
                 THEN 1 ELSE 0 END
)
    THROW 51008, 'Runtime column permissions differ from the approved policy.', 1;

SELECT 'aerozone_app permissions verified: scoped authentication, management and booking writes.', COUNT_BIG(*) AS Branches FROM dbo.Branches;
GO
'@
    # Pass the password on stdin, not on the Docker or sqlcmd command line.
    ($Password + "`n" + $statement) | & docker exec -i aerozone-sql sh -c 'IFS= read -r pw && SQLCMDPASSWORD="$(printf "%s" "$pw" | tr -d "\r")" /opt/mssql-tools18/bin/sqlcmd -S localhost -d AeroZoneDb -U aerozone_app -C -b -l 5 -h -1 -W -r 1'
    if ($LASTEXITCODE -ne 0) { throw "Runtime login verification failed (exit $LASTEXITCODE)." }
}

Assert-LocalDocker
if (-not (Test-OwnedSqlContainer) -or -not (Test-OwnedSqlVolume) -or
    (Invoke-Docker inspect --format '{{.State.Health.Status}}' aerozone-sql) -ne 'healthy') {
    throw 'Start the healthy, owned AeroZone SQL container first.'
}
Invoke-ContainerSql @'
SET NOCOUNT ON;
IF CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')) <> N'aerozone-sql'
    OR CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) <> 16
    OR CONVERT(nvarchar(128), SERVERPROPERTY('Edition')) NOT LIKE N'%Developer%'
    OR @@VERSION NOT LIKE N'%Linux%'
    THROW 51002, 'Unexpected SQL Server identity.', 1;
'@

$secrets = Read-DbSecrets
$previousMaintenance = $env:ConnectionStrings__Maintenance
$previousDefault = $env:ConnectionStrings__Default
$previousEnvironment = $env:ASPNETCORE_ENVIRONMENT
$previousDotnetEnvironment = $env:DOTNET_ENVIRONMENT
$previousAllowSeed = $env:AeroZone__Database__AllowDemoSeed
Push-Location $DbRoot
try {
    $env:ConnectionStrings__Maintenance = New-DbConnectionString 'AeroZoneDb' 'sa' $secrets.MSSQL_SA_PASSWORD
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    switch ($Action) {
        'ApplyMigration' {
            $migrationFile = @(Get-ChildItem -LiteralPath src/AeroZone.Infrastructure/Persistence/Migrations -Filter '*_InitialCreate.cs')
            if ($migrationFile.Count -ne 1 -or $migrationFile[0].BaseName -notmatch '^[0-9]{14}_InitialCreate$') {
                throw 'Expected exactly one reviewed InitialCreate migration.'
            }
            $migration = $migrationFile[0].BaseName
            Invoke-ContainerSql @"
SET NOCOUNT ON;
IF DB_ID(N'AeroZoneDb') IS NOT NULL
BEGIN
    EXEC(N'USE [AeroZoneDb];
      IF OBJECT_ID(N''dbo.__EFMigrationsHistory'', N''U'') IS NULL
      BEGIN
        IF EXISTS (SELECT 1 FROM sys.tables) THROW 51003, ''Existing database has no recognized migration history.'', 1;
      END
      ELSE IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) <> 1
           OR NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N''$migration'')
        THROW 51004, ''Existing database migration history does not match InitialCreate.'', 1;');
END;
"@
            $env:ConnectionStrings__Default = $env:ConnectionStrings__Maintenance
            Invoke-Dotnet ef database update --project src/AeroZone.Infrastructure --startup-project src/AeroZone.Web --configuration Release --no-build

            # The password comes from the generated, validated .env. SQL is sent over stdin.
            $appPassword = $secrets.AEROZONE_APP_DB_PASSWORD
            Invoke-ContainerSql @"
SET NOCOUNT ON;
IF SUSER_ID(N'aerozone_app') IS NULL
    CREATE LOGIN [aerozone_app] WITH PASSWORD = N'$appPassword', CHECK_POLICY = ON, DEFAULT_DATABASE = [AeroZoneDb];
USE [AeroZoneDb];
IF USER_ID(N'aerozone_app') IS NULL CREATE USER [aerozone_app] FOR LOGIN [aerozone_app];
IF IS_ROLEMEMBER(N'db_datareader', N'aerozone_app') = 0 ALTER ROLE [db_datareader] ADD MEMBER [aerozone_app];
"@
            Grant-AuthenticationPermissions
            Test-RuntimePermissions $appPassword
        }
        'GrantAuthentication' {
            Grant-AuthenticationPermissions
            Test-RuntimePermissions $secrets.AEROZONE_APP_DB_PASSWORD
        }
        'Seed' {
            $env:AeroZone__Database__AllowDemoSeed = 'true'
            Invoke-Dotnet run --project src/AeroZone.Web --configuration Release --no-build --no-launch-profile -- --seed-only
        }
        'Verify' {
            Invoke-Dotnet run --project src/AeroZone.Web --configuration Release --no-build --no-launch-profile -- --verify
        }
        'VerifyFixtures' {
            Invoke-Dotnet run --project src/AeroZone.Web --configuration Release --no-build --no-launch-profile -- --verify --fixtures
        }
        'VerifyPermissions' {
            Test-RuntimePermissions $secrets.AEROZONE_APP_DB_PASSWORD
        }
        'Counts' {
            Invoke-ContainerSql @'
USE [AeroZoneDb];
SET NOCOUNT ON;
SELECT 'Application tables', COUNT(*) FROM sys.tables WHERE name <> '__EFMigrationsHistory';
SELECT 'Application columns', COUNT(*) FROM sys.columns c
JOIN sys.tables t ON t.object_id=c.object_id WHERE t.name <> '__EFMigrationsHistory';
SELECT 'Application foreign keys', COUNT(*) FROM sys.foreign_keys;
SELECT 'EF history', COUNT(*) FROM dbo.__EFMigrationsHistory;
SELECT MigrationId FROM dbo.__EFMigrationsHistory;
DECLARE @sql nvarchar(max);
SELECT @sql = STRING_AGG(CONVERT(nvarchar(max), N'SELECT N' + QUOTENAME(name, '''') +
    N',COUNT_BIG(*) FROM dbo.' + QUOTENAME(name)), N' UNION ALL ') WITHIN GROUP (ORDER BY name)
FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND name <> '__EFMigrationsHistory';
EXEC sys.sp_executesql @sql;
'@
        }
        'ListMigrations' {
            $env:ConnectionStrings__Default = $env:ConnectionStrings__Maintenance
            Invoke-Dotnet ef migrations list --project src/AeroZone.Infrastructure --startup-project src/AeroZone.Web --configuration Release --no-build
            Invoke-Dotnet ef migrations has-pending-model-changes --project src/AeroZone.Infrastructure --startup-project src/AeroZone.Web --configuration Release --no-build
        }
    }
}
finally {
    Pop-Location
    $env:ConnectionStrings__Maintenance = $previousMaintenance
    $env:ConnectionStrings__Default = $previousDefault
    $env:ASPNETCORE_ENVIRONMENT = $previousEnvironment
    $env:DOTNET_ENVIRONMENT = $previousDotnetEnvironment
    $env:AeroZone__Database__AllowDemoSeed = $previousAllowSeed
}
