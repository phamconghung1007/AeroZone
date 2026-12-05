using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using static AeroZone.Application.PriceCoverageValidator;

namespace AeroZone.Application;

/// <summary>A validated half-open interval in Vietnam local time, with an exclusive end.</summary>
public sealed class BookingInterval
{
    private BookingInterval(DateTime start, DateTime end, bool isWalkIn)
    {
        Start = start;
        End = end;
        IsWalkIn = isWalkIn;
    }

    public DateTime Start { get; }
    public DateTime End { get; }
    public bool IsWalkIn { get; }
    public DateOnly OperatingDate => DateOnly.FromDateTime(Start);
    public int DurationMinutes => (int)((End - Start).Ticks / TimeSpan.TicksPerMinute);

    internal static Result<BookingInterval> Create(DateTime start, DateTime end, SettingsSnapshot settings, bool isWalkIn)
    {
        if (!SystemSettingRules.MinDuration.Accepts(settings.MinDurationMinutes) ||
            !SystemSettingRules.MaxDuration.Accepts(settings.MaxDurationMinutes))
            return Result<BookingInterval>.Fail(new Error("VAL_FORMAT", "Cấu hình thời lượng đặt sân không hợp lệ."));
        var error = ValidateBounds(start, end, settings.MaxDurationMinutes);
        return error is null
            ? Result<BookingInterval>.Ok(new BookingInterval(start, end, isWalkIn))
            : Result<BookingInterval>.Fail(error);
    }

    internal static Error? ValidateBounds(DateTime start, DateTime end, int maxDurationMinutes)
    {
        if (start.Kind != DateTimeKind.Unspecified || end.Kind != DateTimeKind.Unspecified)
            return new("VAL_FORMAT", "Giờ chơi phải là giờ địa phương Việt Nam.");

        var opening = start.Date.AddMinutes(Opening);
        var endFromMidnight = end - start.Date;
        if (start < opening || endFromMidnight < TimeSpan.FromMinutes(Opening) ||
            endFromMidnight > TimeSpan.FromMinutes(Closing))
            return BookingTimeRules.OutsideHours();
        const long slotTicks = Step * TimeSpan.TicksPerMinute;
        if (start.Ticks % slotTicks != 0 || end.Ticks % slotTicks != 0)
            return new("BKG_INVALID_MINUTE", "Giờ bắt đầu và kết thúc phải ở phút :00 hoặc :30.");

        var duration = end - start;
        var minDuration = SystemSettingRules.MinDuration.Min;
        if (duration < TimeSpan.FromMinutes(minDuration))
            return new("BKG_DURATION_MIN", $"Thời lượng tối thiểu là {minDuration} phút.");
        return duration > TimeSpan.FromMinutes(maxDurationMinutes)
            ? new("BKG_DURATION_MAX", $"Thời lượng tối đa là {maxDurationMinutes} phút.")
            : null;
    }
}

public static class BookingTimeRules
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private const long SlotTicks = Step * TimeSpan.TicksPerMinute;

    public static Result<BookingInterval> Validate(DateTime start, DateTime end, BookingChannel channel,
        DateTimeOffset now, SettingsSnapshot settings)
    {
        if (channel is not (BookingChannel.Counter or BookingChannel.Online or BookingChannel.System))
            return Fail("VAL_FORMAT", "Kênh đặt sân không hợp lệ.", nameof(channel));
        if (settings is null)
            return Fail("VAL_FORMAT", "Cấu hình thời lượng đặt sân không hợp lệ.");
        if (channel == BookingChannel.Online && !SystemSettingRules.OnlineLead.Accepts(settings.MinOnlineLeadMinutes))
            return Fail("VAL_FORMAT", "Cấu hình thời gian đặt trước không hợp lệ.", nameof(settings.MinOnlineLeadMinutes));

        var interval = BookingInterval.Create(start, end, settings, isWalkIn: false);
        if (!interval.IsSuccess)
            return interval;
        if (!TryLocalSecond(now, out var localNow))
            return Fail("VAL_FORMAT", "Thời điểm hiện tại không hợp lệ.");

        var lead = channel == BookingChannel.Online ? TimeSpan.FromMinutes(settings.MinOnlineLeadMinutes) : TimeSpan.Zero;
        return start - localNow < lead
            ? Fail("BKG_PAST", channel == BookingChannel.Online
                ? $"Vui lòng đặt sân trước ít nhất {settings.MinOnlineLeadMinutes} phút."
                : "Không thể đặt sân vào thời điểm đã qua.", nameof(start))
            : interval;
    }

    /// <summary>Derives the start from now. There is no caller-supplied start or operating date.</summary>
    public static Result<BookingInterval> NormalizeWalkIn(DateTime end, DateTimeOffset now, SettingsSnapshot settings)
    {
        if (!TryLocalSecond(now, out var localNow))
            return Fail("VAL_FORMAT", "Thời điểm hiện tại không hợp lệ.");
        if (localNow.TimeOfDay < TimeSpan.FromMinutes(Opening))
            return Result<BookingInterval>.Fail(OutsideHours());
        if (end.Kind != DateTimeKind.Unspecified)
            return Fail("VAL_FORMAT", "Giờ chơi phải là giờ địa phương Việt Nam.", nameof(end));
        if (end <= localNow)
            return Fail("BKG_PAST", "Giờ kết thúc phải sau thời điểm nhận sân.", nameof(end));
        if (settings is null)
            return Fail("VAL_FORMAT", "Cấu hình thời lượng đặt sân không hợp lệ.");

        return BookingInterval.Create(WalkInStart(localNow), end, settings, isWalkIn: true);
    }

    public static DateTime WalkInStart(DateTime localNow) => localNow.AddTicks(-(localNow.Ticks % SlotTicks));

    internal static bool TryLocalSecond(DateTimeOffset instant, out DateTime local)
    {
        var ticks = instant.UtcTicks + VietnamOffset.Ticks;
        local = default;
        if (ticks > DateTime.MaxValue.Ticks)
            return false;
        local = new DateTime(ticks - ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
        return true;
    }

    internal static Error OutsideHours() =>
        new("BKG_OUTSIDE_HOURS", "Chỉ nhận đặt sân trong khung 06:00 – 24:00.");

    private static Result<BookingInterval> Fail(string code, string message, string? field = null) =>
        Result<BookingInterval>.Fail(new Error(code, message, field));
}
