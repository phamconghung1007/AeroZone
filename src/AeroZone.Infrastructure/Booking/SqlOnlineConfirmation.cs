using System.Data;
using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Management;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingService
{
    private const string OnlineConfirmationOperation = "ConfirmOnlineBooking";
    private static readonly Error ConfirmationMissing = new("BKG_NOT_FOUND", "Không tìm thấy bản nháp hoặc kết quả đặt sân.");
    private static readonly Error PhoneProofRequired = new("OTP_REQUIRED", "Hãy xác thực lại và xác minh số điện thoại bằng SMS.");
    private static readonly Error PhoneUnavailable = new("OTP_UNAVAILABLE", "Không thể cập nhật số điện thoại này.");

    public Task<Result<CreatedBooking>> ConfirmOnlineAsync(OnlineBookingConfirmation confirmation, string requestKey,
        Guid correlationId, CancellationToken ct)
    {
        if (confirmation.DraftId is not { Length: 64 } || confirmation.Terms is not { Length: 64 } ||
            !Enum.IsDefined(confirmation.PaymentMethod) || string.IsNullOrEmpty(current.SessionBinding))
            return Task.FromResult(Result<CreatedBooking>.Fail(Invalid));
        return CreateAsync(confirmation.Slot, null, confirmation.Contact, BookingChannel.Online, requestKey,
            correlationId, ct, confirmation: confirmation);
    }

    public Task<Result<CreatedBooking>> ReadOnlineConfirmationAsync(string requestKey, CancellationToken ct) =>
        ReadOnlineConfirmationAsync(requestKey, null, ct);

    public Task<Result<CreatedBooking>> ReplayOnlineConfirmationAsync(string draftId, BookingContact contact, bool updatePhone,
        string requestKey, CancellationToken ct, OnlinePaymentMethod paymentMethod = OnlinePaymentMethod.PayAtCounter)
    {
        var normalized = ValidateContact(contact, BookingChannel.Online);
        if (draftId is not { Length: 64 } || !Enum.IsDefined(paymentMethod) || normalized.Data is not { } snapshot ||
            current.Identity is not { } identity)
            return Task.FromResult(Result<CreatedBooking>.Fail(ConfirmationMissing));
        return ReadOnlineConfirmationAsync(requestKey, OnlineReceipt(identity.Id, requestKey, draftId, snapshot, updatePhone, paymentMethod), ct);
    }

    private async Task<Result<CreatedBooking>> ReadOnlineConfirmationAsync(string requestKey, ReceiptScope? replay, CancellationToken ct)
    {
        if (!BookingRequest.IsValidKey(requestKey) || string.IsNullOrEmpty(current.SessionBinding) ||
            current.Identity is not { Role: Role.Customer } identity)
            return Result<CreatedBooking>.Fail(ConfirmationMissing);
        try
        {
            await using var db = await store.OpenAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var scope = replay ?? ReceiptScope.Create(identity.Id, requestKey, "", OnlineConfirmationOperation);
            await LockAsync(db, [scope.Resource], ct);
            await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
            var owner = await store.ReadOnlineOwnerAsync(db, LocalSecond(clock.Now), ct);
            if (owner is null) return Result<CreatedBooking>.Fail(ConfirmationMissing);
            return await FindAsync(db, owner.Actor, scope, ct, verifyHash: replay is not null)
                ?? Result<CreatedBooking>.Fail(ConfirmationMissing);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
        {
            return Result<CreatedBooking>.Fail(OutcomeUnknown);
        }
    }

    // The server-issued draft ID identifies an immutable court and interval, even after the draft expires.
    private static ReceiptScope OnlineReceipt(int actorId, string key, string draftId, BookingContact contact, bool updatePhone,
        OnlinePaymentMethod paymentMethod) =>
        ReceiptScope.Create(actorId, key, HashPayload(new
        {
            DraftId = draftId, contact.Name, contact.Phone, contact.Notes, UpdatePhone = updatePhone, Payment = paymentMethod.ToString()
        }), OnlineConfirmationOperation);

    private BookingPhoneProof? BoundPhoneProof(OnlineBookingConfirmation? confirmation, int userId, int customerId, string? phone)
    {
        if (confirmation is not { UpdatePhone: true, Proof: { } proof } ||
            phone is null || proof.CustomerId != customerId || proof.Owner.Id != userId ||
            proof.Owner.SecurityStamp != current.SecurityStamp || proof.Session != current.SessionBinding ||
            proof.DraftId != confirmation.DraftId)
            return null;
        var expected = BookingRequest.BookingPhoneScope(proof.Owner, customerId, proof.Session, proof.DraftId, phone, proof.Nonce);
        return proof.Scope == expected ? proof : null;
    }

    private static void ApplyPhoneUpdate(AppDbContext db, User actor, Customer customer, VerificationChallenge challenge,
        string phone, DateTime now, Guid correlation)
    {
        db.Users.Attach(actor);
        db.Customers.Attach(customer);
        var prior = new { Present = customer.PhoneNumber is not null, Verified = customer.PhoneVerifiedAt is not null };
        var replaced = customer.PhoneNumber != phone;
        customer.PhoneNumber = phone;
        customer.PhoneVerifiedAt = now;
        actor.SecurityStamp = Security.SqlAccountLifecycle.NewStamp();
        challenge.ConsumedAt = now;
        var audit = Audit(db, "Authentication.ContactVerified", AuditOutcome.Succeeded, correlation, now, actor);
        audit.EntityType = "Customer";
        audit.EntityId = customer.Id.ToString(CultureInfo.InvariantCulture);
        audit.OldValues = System.Text.Json.JsonSerializer.Serialize(prior);
        audit.NewValues = System.Text.Json.JsonSerializer.Serialize(new
        {
            Channel = VerificationChannel.Sms.ToString(), Present = true, Verified = true, Replaced = replaced
        });
    }
}
