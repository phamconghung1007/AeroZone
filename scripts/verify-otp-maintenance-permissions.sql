-- Run in the intended database as an administrator after deliberate provisioning.
DECLARE @unsafe int = 0, @expected int = 0;
EXECUTE AS USER = 'aerozone_otp_maintenance';
SELECT @unsafe = COUNT(*)
FROM sys.tables AS t
CROSS APPLY (VALUES ('SELECT'), ('INSERT'), ('UPDATE'), ('DELETE'), ('ALTER'), ('CONTROL')) AS p([name])
WHERE t.schema_id = SCHEMA_ID('dbo') AND t.[name] <> 'VerificationChallenges' AND
    HAS_PERMS_BY_NAME('dbo.' + QUOTENAME(t.[name]), 'OBJECT', p.[name]) = 1;
SELECT @expected = COUNT(*)
FROM sys.columns AS c
WHERE c.object_id = OBJECT_ID('dbo.VerificationChallenges') AND
    COALESCE(HAS_PERMS_BY_NAME('dbo.VerificationChallenges', 'OBJECT', 'UPDATE', c.[name], 'COLUMN'), 0) <>
        CASE WHEN c.[name] = 'InvalidatedAt' THEN 1 ELSE 0 END;
IF COALESCE(HAS_PERMS_BY_NAME('dbo.VerificationChallenges', 'OBJECT', 'SELECT'), 0) <> 1 OR
   COALESCE(HAS_PERMS_BY_NAME('dbo.VerificationChallenges', 'OBJECT', 'DELETE'), 0) <> 1 OR
   COALESCE(HAS_PERMS_BY_NAME('dbo.VerificationChallenges', 'OBJECT', 'INSERT'), 0) <> 0 OR
   COALESCE(HAS_PERMS_BY_NAME('dbo.VerificationChallenges', 'OBJECT', 'ALTER'), 0) <> 0 OR
   COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE'), 0) <> 0
    SET @expected += 1;
REVERT;
IF @unsafe <> 0 OR @expected <> 0
    THROW 51000, 'OTP maintenance permissions are outside the approved scope.', 1;
SELECT 'OTP maintenance permissions verified.';
