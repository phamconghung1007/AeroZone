namespace AeroZone.Domain;

public enum BankTxnStatus
{
    Received = 1,
    Matched,
    Partial,
    Excess,
    NeedsReview,
    LateOrInvalid,
    Unmatched,
    Ignored,
    Resolved
}
