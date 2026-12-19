using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public enum OnlinePaymentMethod
{
    PayAtCounter,
    BankTransfer
}

public sealed record OnlineBankOffer(string Terms, int GraceMinutes);

public sealed record OnlineBankRecipient(string Bin, string AccountNumber, string AccountName, string BankName)
{
    public override string ToString() => nameof(OnlineBankRecipient);
}

public enum OnlinePaymentWindow
{
    Closed,
    Invited,
    Reconciling,
    Expired
}

public sealed record OnlineBookingResult(int Id, string Code, BookingStatus Status, string Branch, string Court,
    DateTime Start, DateTime End, string ContactName, string? ContactPhone, decimal Original, decimal Final, decimal Deposit,
    decimal Paid, decimal RemainingDeposit, DateTime? Deadline, DateTime? HoldExpires, int FreeCancelHours,
    OnlinePaymentWindow PaymentWindow, string? PayRef, OnlineBankRecipient? Recipient)
{
    public override string ToString() => nameof(OnlineBookingResult);
    public bool IsBankTransfer => PayRef is not null;
    public TimeSpan? InvitationRemaining { get; init; }
    public bool CanShowQr => IsBankTransfer && Recipient is not null && PaymentWindow == OnlinePaymentWindow.Invited;
}
