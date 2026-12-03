GRANT UPDATE ON OBJECT::dbo.Users (FailedLoginCount, LockoutEnd, LastLoginAt, PasswordHash, SecurityStamp) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.ExternalLogins (LastLoginAt) TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.AuditLogs TO [aerozone_app];
