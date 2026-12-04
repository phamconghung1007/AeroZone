using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class ExactPhoneSelectionProofs : IBookingLookupSessions, IDisposable
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 2048 });
    private readonly object synchronization = new();

    internal sealed record Match(int ActorId, Role Role, int? BranchId, string Stamp, int CustomerId, string Phone)
    {
        internal bool Matches(User actor, int customerId) => ActorId == actor.Id && Role == actor.Role &&
            BranchId == actor.BranchId && Stamp == actor.SecurityStamp && CustomerId == customerId;
    }

    internal sealed record Reservation(string Session, Guid Generation);
    private sealed record Entry(Guid? Generation, Guid? Token, Match? Selection, DateTimeOffset ExpiresAt);

    internal Reservation? Begin(string? session)
    {
        if (string.IsNullOrEmpty(session))
            return null;
        lock (synchronization)
        {
            if (cache.TryGetValue<Entry>(session, out var entry) && entry is not null)
                return entry.Generation is { } current ? new(session, current) : null;
            var generation = Guid.NewGuid();
            Save(session, new Entry(generation, null, null, default));
            return new(session, generation);
        }
    }

    internal Guid? Issue(Reservation reservation, Match selection, DateTimeOffset now)
    {
        lock (synchronization)
        {
            // Logout or eviction removes the generation captured before the SQL lookup.
            if (!cache.TryGetValue<Entry>(reservation.Session, out var entry) || entry?.Generation != reservation.Generation)
                return null;
            var token = Guid.NewGuid();
            Save(reservation.Session, new Entry(reservation.Generation, token, selection, now.Add(Lifetime)));
            return token;
        }
    }

    internal string? AuthorizedPhone(string? session, Guid? token, User actor, int customerId, DateTimeOffset now) =>
        session is not null && token is not null && cache.TryGetValue<Entry>(session, out var entry) &&
        entry is { Selection: { } selection } && entry.Token == token && now < entry.ExpiresAt &&
        selection.Matches(actor, customerId) ? selection.Phone : null;

    public void Revoke(string sessionBinding)
    {
        lock (synchronization)
        {
            cache.Remove(sessionBinding);
            Save(sessionBinding, new Entry(null, null, null, default));
        }
    }

    private void Save(string session, Entry entry) => cache.Set(session, entry,
        new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = Lifetime });

    public void Dispose() => cache.Dispose();
}
