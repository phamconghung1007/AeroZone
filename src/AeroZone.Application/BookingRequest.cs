using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class BookingRequest
{
    public static bool IsValidKey(string? key) => key is { Length: >= 1 and <= 64 } &&
        key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9');

    // Reject malformed UTF-16 rather than allowing JSON's replacement character to alias distinct inputs.
    public static bool IsValidText(string? value)
    {
        try
        {
            if (value is not null)
                _ = StrictUtf8.GetByteCount(value);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string Fingerprint(OnlineBookingTerms terms) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(terms)));

    public static VerificationScope BookingPhoneScope(AccountOwner owner, int customerId, string session, string draftId, string phone, string nonce)
    {
        var operation = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Purpose = "ConfirmOnlineBooking", owner.Id, CustomerId = customerId, DraftId = draftId, Nonce = nonce
        })));
        return new(owner.Id, phone, VerificationChannel.Sms, VerificationPurpose.ChangePhone, session, operation, owner.SecurityStamp);
    }

    public static Error? ValidateInterval(BookingTimes times) =>
        BookingInterval.ValidateBounds(times.Start, times.End, SystemSettingRules.MaxDuration.Max);

    /// <summary>Hashes a validated local interval and an already normalized contact snapshot.</summary>
    public static string Hash(BookingSlot slot, int customerId, BookingChannel channel, BookingContact contact) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            slot.CourtId,
            Start = slot.Times.Start.Ticks,
            End = slot.Times.End.Ticks,
            Type = "Single",
            Channel = channel.ToString(),
            CustomerId = customerId,
            contact.Name,
            contact.Phone,
            contact.Notes,
            Payment = channel == BookingChannel.Online ? "PayAtCounter" : null
        })));
}
