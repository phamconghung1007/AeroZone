using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Bookings;

internal static class BookingReads
{
    internal static readonly Error Forbidden = new("BKG_FORBIDDEN", "Bạn không có quyền thực hiện thao tác này.");
    internal static readonly Error Unavailable = new("VAL_FORMAT", "Sân hoặc chi nhánh không còn khả dụng.");
    internal static readonly Error Invalid = new("VAL_FORMAT", "Dữ liệu đặt sân không hợp lệ.");
    internal static readonly Error InvalidSettings = new("VAL_FORMAT", "Cấu hình đặt sân không hợp lệ.");
    internal static readonly Error CourtNotFound = new("BKG_COURT_NOT_FOUND", "Không tìm thấy sân đang hoạt động.");

    internal static async Task<Error> MissingCounterCourtAsync(AppDbContext db, User actor, int courtId, CancellationToken ct)
    {
        var branch = await db.Courts.AsNoTracking().Where(x => x.Id == courtId)
            .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
        return branch is int id && !ManagementStore.InBranch(actor, id) ? Forbidden : CourtNotFound;
    }

    internal static async Task<User?> ActorAsync(ManagementStore store, AppDbContext db, BookingChannel channel,
        DateTime now, CancellationToken ct)
    {
        var actor = await store.ReadActorAsync(db, false, ct, channel == BookingChannel.Online ? Role.Customer : Role.Staff, now);
        return channel == BookingChannel.Online
            ? actor?.Role == Role.Customer ? actor : null
            : actor is { Role: Role.Admin or Role.Manager or Role.Staff } ? actor : null;
    }

    internal static IQueryable<Customer> OwnedCustomer(AppDbContext db, int userId) =>
        db.Customers.AsNoTracking().Where(customer => customer.UserId == userId && customer.IsActive && !customer.IsWalkIn);

    internal static IQueryable<BookingCourt> Courts(AppDbContext db, User actor, int? branchId, int? courtId) =>
        Courts(db, branchId, courtId, actor.Role is Role.Admin or Role.Customer ? null : actor.BranchId ?? 0);

    internal static IQueryable<BookingCourt> Courts(AppDbContext db, int? branchId, int? courtId, int? allowedBranch = null) =>
        from court in db.Courts.AsNoTracking()
        join branch in db.Branches.AsNoTracking() on court.BranchId equals branch.Id
        where court.IsActive && branch.IsActive && (branchId == null || branch.Id == branchId) &&
            (courtId == null || court.Id == courtId) &&
            (allowedBranch == null || branch.Id == allowedBranch)
        orderby court.Name, court.Id
        select new BookingCourt(court.Id, court.Name, court.CourtType, branch.Id, branch.Name);

    internal static Task<ExistingBookingInterval[]> OccupancyAsync(AppDbContext db, DateOnly date, int[] courts,
        CancellationToken ct, bool courtWriteLockHeld = false)
    {
        var start = date.ToDateTime(TimeOnly.MinValue);
        var close = start.AddDays(1);
        // The booking writer already holds the transaction-owned exclusive lock for this court.
        // Read committed rows without retaining SQL index gaps that also cover other empty courts.
        var bookings = courtWriteLockHeld
            ? db.Bookings.FromSqlRaw("SELECT * FROM dbo.Bookings WITH (READCOMMITTEDLOCK)")
            : db.Bookings;
        var rows = bookings.AsNoTracking().Where(x => x.StartTime >= start && x.StartTime < close && x.Status != BookingStatus.Cancelled);
        rows = courts.Length == 1 ? rows.Where(x => x.CourtId == courts[0]) : rows.Where(x => courts.Contains(x.CourtId));
        return rows.Select(x => new ExistingBookingInterval(x.Id, x.CourtId, x.StartTime, x.EndTime, x.Status)).ToArrayAsync(ct);
    }

    internal static async Task<SettingsSnapshot?> SettingsAsync(AppDbContext db, CancellationToken ct)
    {
        var settings = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, StringComparer.Ordinal, ct);
        return SystemSettingRules.Parse(settings);
    }

    internal static DateTime LocalSecond(DateTimeOffset instant)
    {
        var local = instant.ToOffset(TimeSpan.FromHours(7)).DateTime;
        return local.AddTicks(-(local.Ticks % TimeSpan.TicksPerSecond));
    }
}
