GRANT INSERT ON OBJECT::dbo.Users TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Branches TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Courts TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Customers TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.ExternalLogins TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.VerificationChallenges TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Users (FailedLoginCount, LockoutEnd, LastLoginAt, PasswordHash, SecurityStamp, MustChangePassword, Username, FullName, Role, BranchId, IsActive) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Branches (Name, Address, Phone, IsActive, BankName, BankBin, BankAccountName, BankAccountNumber) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Courts (Name, CourtType, IsActive) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Customers (Email, EmailVerifiedAt, PhoneNumber, PhoneVerifiedAt) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.ExternalLogins (LastLoginAt) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.VerificationChallenges (SentAt, ExpiresAt, NextResendAt, FailedAttempts, ConsumedAt, InvalidatedAt) TO [aerozone_app];
-- The security binding is revoked by UC-39 after both proofs have been checked.
GRANT DELETE ON OBJECT::dbo.ExternalLogins TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.AuditLogs TO [aerozone_app];
