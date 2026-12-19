using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Bookings;

internal static class BookingSqlFailures
{
    internal const int MaximumRetries = 3;
    internal const int MaximumRecoveryRetries = 2;

    internal static TimeSpan Backoff(int retry) => TimeSpan.FromMilliseconds(20 * (retry + 1));

    internal static bool IsDatabaseFailure(Exception error) => error is SqlException or DbUpdateException;

    internal static bool IsUncertainCommit(Exception error) =>
        IsDatabaseFailure(error) || error is IOException or TimeoutException or InvalidOperationException;

    internal static bool IsTransient(Exception error) =>
        SqlError(error)?.Errors.Cast<SqlError>().Any(x => IsTransientNumber(x.Number)) == true;

    internal static bool IsTransientNumber(int number) => number is 1205 or 1222 or 51020 or -2;

    internal static bool IsReceiptDuplicate(Exception error) =>
        SqlError(error)?.Errors.Cast<SqlError>().Any(x => x.Number is 2601 or 2627 &&
            x.Message.Contains($"'{BookingReceipts.UniqueIndex}'", StringComparison.Ordinal)) == true;

    internal static bool IsPayRefDuplicate(Exception error) =>
        SqlError(error)?.Errors.Cast<SqlError>().Any(x => x.Number is 2601 or 2627 &&
            x.Message.Contains("'UX_Bookings_PayRef'", StringComparison.Ordinal)) == true;

    private static SqlException? SqlError(Exception error) => error as SqlException ?? (error as DbUpdateException)?.InnerException as SqlException;
}
