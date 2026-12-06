-- Run explicitly as a DBA in the intended database after provisioning the separate login securely.
IF SUSER_ID(N'aerozone_otp_maintenance') IS NULL
    THROW 51000, 'Provision the dedicated OTP maintenance login before applying grants.', 1;
IF USER_ID(N'aerozone_otp_maintenance') IS NULL
    CREATE USER [aerozone_otp_maintenance] FOR LOGIN [aerozone_otp_maintenance];
GRANT SELECT, DELETE ON OBJECT::dbo.VerificationChallenges TO [aerozone_otp_maintenance];
GRANT UPDATE ON OBJECT::dbo.VerificationChallenges (InvalidatedAt) TO [aerozone_otp_maintenance];
