using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.Json;
using AeroZone.Application.Common;

namespace AeroZone.Web.Resources;

public static class ScheduleText
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly ResourceManager Resources = new("AeroZone.Web.Resources.Schedule", typeof(ScheduleText).Assembly);

    public static string Get(string key) => Resources.GetString(key, Culture) ??
        throw new InvalidOperationException($"Missing schedule resource: {key}");

    public static string ClientJson { get; } = JsonSerializer.Serialize(
        Resources.GetResourceSet(Culture, createIfNotExists: true, tryParents: true)!
            .Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!));

    internal static string Detail(Error error) => Get(error.Code switch
    {
        "AUTH_REQUIRED" => "LoginRequired",
        "BKG_FORBIDDEN" => "ScopeDenied",
        "SCHEDULE_NOT_FOUND" => "Missing",
        "BKG_INVALID_STATE" => "Inconsistent",
        "VAL_FORMAT" => error.Field switch
        {
            "branchId" => "InvalidBranch",
            "date" => "InvalidDate",
            "id" => "InvalidBooking",
            _ => "InvalidQuery"
        },
        _ => "RequestFailed"
    });
}
