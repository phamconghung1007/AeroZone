using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class PriceCoverageValidator
{
    public const int Opening = 360;
    public const int Closing = 1440;
    public const int Step = 30;
    public const int MaxRows = (Closing - Opening) / Step;

    public static PriceDraftRow Draft(PriceBand band) => new(band.DayType.ToString(),
        band.StartMinute.ToString(CultureInfo.InvariantCulture), band.EndMinute.ToString(CultureInfo.InvariantCulture),
        band.PricePerHour.ToString("0.############################", CultureInfo.InvariantCulture));

    public static bool TryDay(string? value, out DayType day)
    {
        day = value switch { "Weekday" => DayType.Weekday, "Weekend" => DayType.Weekend, _ => default };
        return day != default;
    }

    public static PriceCoverage CheckCoverage(string? day, IReadOnlyList<PriceDraftRow> rules)
    {
        if (!TryDay(day, out var dayType))
            return new([], [new("VAL_FORMAT", "Loại ngày không hợp lệ.", Field: "dayType")]);
        if (rules.Count == 0)
            return new([], [new("VAL_REQUIRED", "Thêm ít nhất một khung giá."),
                new("PRC_NOT_COVERED", "Thiếu khung giá", StartMinute: Opening, EndMinute: Closing)]);
        if (rules.Count > MaxRows)
            return new([], [new("VAL_FORMAT", "Mỗi bộ giá có tối đa 36 khung.")]);

        var issues = new List<PriceDiagnostic>();
        var bands = new List<PriceBand>();
        for (var i = 0; i < rules.Count; i++)
        {
            var row = rules[i];
            var priorCount = issues.Count;
            if (row.DayType != day)
                issues.Add(new("VAL_FORMAT", "Khung giá phải thuộc loại ngày đang chọn.", i, "dayType"));
            var startOk = Whole(row.StartMinute, Opening, Closing - Step, out var start) && start % Step == 0;
            var endOk = Whole(row.EndMinute, Opening + Step, Closing, out var end) && end % Step == 0;
            if (!startOk)
                issues.Add(new("VAL_FORMAT", "Giờ bắt đầu phải nằm trong các mốc từ 06:00 đến 23:30.", i, "startMinute"));
            if (!endOk || startOk && start >= end)
                issues.Add(new("VAL_FORMAT", "Giờ kết thúc phải sau giờ bắt đầu và nằm trong các mốc đến 24:00.", i, "endMinute"));
            if (!Whole(row.PricePerHour, 0, 100_000_000, out var price))
                issues.Add(new("VAL_FORMAT", "Giá phải là số nguyên từ 0 đến 100.000.000 ₫.", i, "pricePerHour"));
            if (priorCount == issues.Count)
                bands.Add(new(dayType, start, end, price));
        }
        if (issues.Count != 0)
            return new([], issues);

        var ordered = bands.OrderBy(band => band.StartMinute).ThenBy(band => band.EndMinute).ThenBy(band => band.PricePerHour).ToArray();
        var slots = new int[MaxRows];
        foreach (var band in ordered)
            for (var minute = band.StartMinute; minute < band.EndMinute; minute += Step)
                slots[(minute - Opening) / Step]++;

        for (var slot = 0; slot < MaxRows;)
        {
            var category = Math.Min(slots[slot], 2);
            var first = slot++;
            while (slot < MaxRows && Math.Min(slots[slot], 2) == category)
                slot++;
            if (category != 1)
                issues.Add(new(category == 0 ? "PRC_NOT_COVERED" : "PRC_OVERLAP",
                    category == 0 ? "Thiếu khung giá" : "Các khung giá bị chồng lấn",
                    StartMinute: Opening + first * Step, EndMinute: Opening + slot * Step));
        }
        return new(ordered, issues);
    }

    private static bool Whole(string? value, int min, int max, out int number)
    {
        number = 0;
        return value is { Length: > 0 and <= 9 } && (value.Length == 1 || value[0] != '0') &&
            value.All(char.IsAsciiDigit) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
            number >= min && number <= max;
    }
}
