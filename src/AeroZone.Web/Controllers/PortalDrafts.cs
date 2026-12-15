using System.Security.Cryptography;
using AeroZone.Application.Abstractions;

namespace AeroZone.Web.Controllers;

public sealed record PortalQuote(int BranchId, int CourtId, string Branch, string Court, DateTime Start, DateTime End,
    decimal Original, decimal DiscountPercent, decimal Final, decimal Deposit)
{
    public decimal Discount => Original - Final;
    public static PortalQuote From(BookingPreview preview)
    {
        var q = preview.Quote;
        return new(preview.Court.BranchId, preview.Court.Id, preview.Court.BranchName, preview.Court.Name,
            q.Interval.Start, q.Interval.End, q.OriginalAmount, q.DiscountPercent, q.FinalAmount, q.DepositAmount);
    }
}

public sealed record DraftOwner(int CustomerId, string Session, string Stamp);
public sealed record PortalDraft(string Id, PortalQuote Quote, DateTimeOffset Expires)
{
    public string RequestKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
    public BookingSlot Slot => new(Quote.CourtId, new(Quote.Start, Quote.End));
}

public sealed class PortalDrafts(TimeProvider clock, IConfiguration configuration)
{
    private readonly TimeSpan lifetime = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("BookingDraft:LifetimeMinutes", 20), 1, 120));
    private readonly Dictionary<string, (DraftOwner Owner, PortalDraft Draft)> entries = new(StringComparer.Ordinal);
    private const int Capacity = 1024;

    public PortalDraft? Issue(DraftOwner owner, PortalQuote quote)
    {
        lock (entries)
        {
            var now = clock.GetUtcNow();
            foreach (var key in entries.Where(x => x.Value.Draft.Expires <= now || x.Value.Owner == owner)
                         .Select(x => x.Key).ToArray()) entries.Remove(key);
            if (entries.Count >= Capacity) return null;
            var draft = new PortalDraft(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), quote, now + lifetime);
            entries.Add(draft.Id, (owner, draft));
            return draft;
        }
    }

    public PortalDraft? Read(string? id, DraftOwner owner)
    {
        lock (entries)
        {
            if (id?.Length != 64 || !entries.TryGetValue(id, out var entry)) return null;
            if (entry.Draft.Expires > clock.GetUtcNow()) return entry.Owner == owner ? entry.Draft : null;
            entries.Remove(id);
            return null;
        }
    }

    public void Revoke(string session)
    {
        lock (entries)
            foreach (var key in entries.Where(x => x.Value.Owner.Session == session).Select(x => x.Key).ToArray())
                entries.Remove(key);
    }

    public void Complete(string id, DraftOwner owner)
    {
        lock (entries)
            if (entries.TryGetValue(id, out var entry) && entry.Owner == owner)
                entries.Remove(id);
    }
}
