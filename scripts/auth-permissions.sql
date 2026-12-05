GRANT INSERT ON OBJECT::dbo.Users TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Branches TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Courts TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Customers TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.MembershipTiers TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.PriceRules TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.ExternalLogins TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.VerificationChallenges TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Users (FailedLoginCount, LockoutEnd, LastLoginAt, PasswordHash, SecurityStamp, MustChangePassword, Username, FullName, Role, BranchId, IsActive) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Branches (Name, Address, Phone, IsActive, BankName, BankBin, BankAccountName, BankAccountNumber) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Courts (Name, CourtType, IsActive) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Customers (Email, EmailVerifiedAt, PhoneNumber, PhoneVerifiedAt, FullName, IsActive, TotalPoints, MembershipTierId) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.MembershipTiers (Name, MinPoints, DiscountPercent, Description) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.SystemSettings (Value) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.PriceRules (IsActive) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.ExternalLogins (LastLoginAt) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.VerificationChallenges (SentAt, ExpiresAt, NextResendAt, FailedAttempts, ConsumedAt, InvalidatedAt) TO [aerozone_app];
-- The security binding is revoked by UC-39 after both proofs have been checked.
GRANT DELETE ON OBJECT::dbo.ExternalLogins TO [aerozone_app];
-- AZ-009 permits deletion of an unreferenced non-root tier under the application configuration lock.
GRANT DELETE ON OBJECT::dbo.MembershipTiers TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.AuditLogs TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.FixedSchedules TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.FixedSchedules (IsActive) TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Bookings TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.BookingPriceDetails TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.BookingCodeSequences TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.BookingCodeSequences (LastSequence) TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.Payments TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.Bookings (PaidAmount, Status, UpdatedAt, CheckedInAt, CompletedAt, CancelledAt, CancelReason) TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.PointTransactions TO [aerozone_app];
GRANT INSERT ON OBJECT::dbo.RefundRequests TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.RefundRequests (Status, ApprovedAt, ApprovedByUserId, ResolvedAt, ResolvedByUserId,
    ResolutionNote, PaymentId, RefundMethod, ReferenceCode, SettledAt) TO [aerozone_app];
GRANT UPDATE ON OBJECT::dbo.BankTransactions (RefundedAmount) TO [aerozone_app];
