using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Security;

public sealed class OtpMaintenance(IDbContextFactory<AppDbContext> contexts, IClock clock)
{
    private const int BatchSize = 64;

    public async Task<(int Closed, int Deleted)> RunAsync(CancellationToken ct)
    {
        await using var discovery = await contexts.CreateDbContextAsync(ct);
        var now = BookingReads.LocalSecond(clock.Now);
        var close = await Candidates(discovery, now, close: true).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => x.Id).Take(BatchSize).ToArrayAsync(ct);
        var delete = await Candidates(discovery, now, close: false).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => x.Id).Take(BatchSize).ToArrayAsync(ct);
        var closed = 0;
        var deleted = 0;
        foreach (var id in close)
            closed += await ApplyAsync(id, close: true, ct);
        foreach (var id in delete)
            deleted += await ApplyAsync(id, close: false, ct);
        return (closed, deleted);
    }

    private Task<int> ApplyAsync(int id, bool close, CancellationToken ct) => RetryAsync(async () =>
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var scope = await db.VerificationChallenges.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Destination, x.Channel, x.Purpose, x.FlowHash, x.UserId }).SingleOrDefaultAsync(ct);
        if (scope is null)
            return 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, SqlVerificationService.Keys(scope.Destination, scope.Channel, scope.Purpose, scope.FlowHash, scope.UserId), ct);
        var now = BookingReads.LocalSecond(clock.Now);
        var row = Candidates(db, now, close).Where(x => x.Id == id);
        var count = close
            ? await row.ExecuteUpdateAsync(set => set.SetProperty(x => x.InvalidatedAt, now), ct)
            : await row.ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }, ct);

    private static IQueryable<VerificationChallenge> Candidates(AppDbContext db, DateTime now, bool close)
    {
        var challenges = db.VerificationChallenges.AsNoTracking();
        if (close)
        {
            var lease = now.AddSeconds(-SqlVerificationService.LeaseSeconds);
            return challenges.Where(x => x.SentAt == null && x.InvalidatedAt == null && x.CreatedAt <= lease);
        }

        // Retaining every timestamp for 24h also preserves the 1h quota and shorter cooldown windows.
        var retention = now.AddHours(-24);
        return challenges.Where(x => x.CreatedAt <= retention && (x.SentAt == null || x.SentAt <= retention) &&
            (x.ExpiresAt == null || x.ExpiresAt <= retention) && (x.ConsumedAt == null || x.ConsumedAt <= retention) &&
            (x.InvalidatedAt == null || x.InvalidatedAt <= retention) &&
            (x.ExpiresAt <= retention || x.ConsumedAt != null || x.InvalidatedAt != null));
    }
}
