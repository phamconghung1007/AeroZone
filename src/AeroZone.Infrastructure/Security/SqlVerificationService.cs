using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Security;

internal sealed class SqlVerificationService(IDbContextFactory<AppDbContext> contexts, IClock clock,
    OtpCryptography crypto, IEnumerable<IEmailSender> email, IEnumerable<ISmsSender> sms) : IVerificationService
{
    internal static readonly Error Invalid = new("OTP_INVALID", "Mã xác minh không hợp lệ hoặc đã hết hạn.");
    private static readonly Error Unavailable = new("OTP_UNAVAILABLE", "Chưa thể gửi mã. Vui lòng thử lại sau.");
    internal const int LeaseSeconds = 20;
    private const int CooldownSeconds = 30;
    private const int LifetimeMinutes = 15;
    private const int FailedAttemptsPerHour = 10;

    public async Task<Result<VerificationDelivery>> SendAsync(VerificationScope scope, CancellationToken cancellationToken)
    {
        if (!Valid(scope) || !crypto.Enabled || crypto.ActiveVersion is not { } version)
            return Result<VerificationDelivery>.Fail(Unavailable);
        var reservation = await ReserveAsync(scope, version, cancellationToken);
        if (reservation is null)
            return Result<VerificationDelivery>.Fail(Unavailable);

        // The reservation is committed before provider I/O. A late completion has no promotion path.
        var outcome = await DeliverAsync(scope, reservation.Code, cancellationToken);
        using var completion = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        return await FinishAsync(scope, reservation.Id, outcome, completion.Token);
    }

    private sealed record Reservation(int Id, string Code)
    {
        public override string ToString() => nameof(Reservation);
    }

    private Task<Reservation?> ReserveAsync(VerificationScope scope, string version, CancellationToken ct) =>
        RetryAsync<Reservation?>(async () =>
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await LockAsync(db, Keys(scope), ct);
            var now = Now;
            if (!await CanSendAsync(db, scope, now, ct))
                return null;

            var inUse = await db.VerificationChallenges.AsNoTracking()
                .Where(x => x.Destination == scope.Destination && x.Channel == scope.Channel &&
                    x.InvalidatedAt == null && x.ConsumedAt == null &&
                    (x.ExpiresAt > now || x.SentAt == null && x.CreatedAt > now.AddSeconds(-LeaseSeconds)))
                .ToArrayAsync(ct);
            var abandoned = await Scoped(db, scope)
                .Where(x => x.SentAt == null && x.InvalidatedAt == null && x.CreatedAt <= now.AddSeconds(-LeaseSeconds))
                .ToArrayAsync(ct);
            var item = new VerificationChallenge
            {
                UserId = scope.UserId, Destination = scope.Destination, Channel = scope.Channel, Purpose = scope.Purpose,
                FlowHash = Flow(scope), OperationHash = Operation(scope), KeyVersion = version, CreatedAt = now
            };
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var code = OtpCryptography.Generate();
                var conflicts = inUse.Select(x => crypto.Matches(x, code)).ToArray();
                if (conflicts.Any(x => x is null))
                    return null;
                if (conflicts.Contains(true))
                    continue;
                var hash = crypto.Sign(item, code);
                if (hash is null)
                    return null;
                item.CodeHash = Convert.ToHexString(hash);
                foreach (var previous in abandoned)
                    previous.InvalidatedAt = now;
                db.VerificationChallenges.Add(item);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return new Reservation(item.Id, code);
            }
            return null;
        }, ct);

    private async Task<bool> CanSendAsync(AppDbContext db, VerificationScope scope, DateTime now, CancellationToken ct)
    {
        var owner = await LockUserAsync(db, scope.UserId, ct);
        if (scope.UserId is not null && (owner is not { IsActive: true, Role: Role.Customer } ||
            owner.SecurityStamp != scope.OwnerStamp || await ReadSessionAsync(db, owner, ct) is null))
            return false;
        if (scope.Purpose == VerificationPurpose.ResetPassword &&
            !await db.Customers.AnyAsync(x => x.UserId == scope.UserId && x.IsActive && !x.IsWalkIn &&
                (scope.Channel == VerificationChannel.Email
                    ? x.EmailVerifiedAt != null && x.Email == scope.Destination
                    : x.PhoneVerifiedAt != null && x.PhoneNumber == scope.Destination), ct))
            return false;

        var recent = db.VerificationChallenges.Where(x => x.CreatedAt > now.AddHours(-1) && x.Purpose == scope.Purpose);
        var destination = recent.Where(x => x.Destination == scope.Destination && x.Channel == scope.Channel);
        if (await destination.CountAsync(ct) >= 5 ||
            await destination.AnyAsync(x => x.CreatedAt > now.AddSeconds(-CooldownSeconds), ct))
            return false;
        var flow = Flow(scope);
        if (await recent.CountAsync(x => x.FlowHash == flow ||
                (scope.UserId != null && x.UserId == scope.UserId), ct) >= 5)
            return false;
        return !await Scoped(db, scope).AnyAsync(x => x.ConsumedAt != null ||
            x.InvalidatedAt == null && x.NextResendAt > now, ct);
    }

    private async Task<DeliveryStatus> DeliverAsync(VerificationScope scope, string code, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var body = $"Mã xác minh AeroZone: {code}";
            var send = scope.Channel == VerificationChannel.Email
                ? email.SingleOrDefault()?.SendAsync(new EmailMessage(scope.Destination, "Mã xác minh AeroZone", body), timeout.Token)
                : sms.SingleOrDefault()?.SendAsync(new SmsMessage(scope.Destination, body), timeout.Token);
            return send is null ? DeliveryStatus.Rejected : await send.WaitAsync(timeout.Token);
        }
        catch (Exception)
        {
            // Provider exceptions may carry message content. Only the outcome is retained.
            return DeliveryStatus.Uncertain;
        }
    }

    private Task<Result<VerificationDelivery>> FinishAsync(VerificationScope scope, int reservation, DeliveryStatus outcome,
        CancellationToken ct) => RetryAsync(async () =>
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, Keys(scope), ct);
        var now = Now;
        var related = Scoped(db, scope);
        var item = await related.SingleOrDefaultAsync(x => x.Id == reservation, ct);
        if (item is null || item.SentAt is not null || item.InvalidatedAt is not null)
            return Result<VerificationDelivery>.Fail(Unavailable);
        if (outcome != DeliveryStatus.Accepted || now < item.CreatedAt || now >= item.CreatedAt.AddSeconds(LeaseSeconds) ||
            await related.AnyAsync(x => x.Id > reservation || x.ConsumedAt != null, ct))
        {
            item.InvalidatedAt = now >= item.CreatedAt ? now : item.CreatedAt;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Result<VerificationDelivery>.Fail(Unavailable);
        }

        var previous = await Open(db, scope).SingleOrDefaultAsync(ct);
        if (previous is not null)
        {
            previous.InvalidatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        item.SentAt = now;
        item.ExpiresAt = now.AddMinutes(LifetimeMinutes);
        item.NextResendAt = now.AddSeconds(CooldownSeconds);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result<VerificationDelivery>.Ok(new(new DateTimeOffset(item.ExpiresAt.Value, clock.Now.Offset),
            new DateTimeOffset(item.NextResendAt.Value, clock.Now.Offset)));
    }, ct);

    // Account flows can supply additional identity locks and perform their mutation in this transaction.
    internal Task<Result<T>> ConsumeAsync<T>(VerificationScope scope, string code, IEnumerable<string> identityKeys,
        Func<AppDbContext, User?, DateTime, CancellationToken, Task<Result<T>>> mutate, CancellationToken ct,
        string? sharedConfiguration = null)
    {
        if (!Valid(scope) || !OtpCryptography.IsCode(code))
            return Task.FromResult(Result<T>.Fail(Invalid));
        return RetryAsync(async () =>
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (sharedConfiguration is not null)
                await LockAsync(db, [sharedConfiguration], ct, shared: true);
            await LockAsync(db, Keys(scope).Concat(identityKeys), ct);
            var owner = await LockUserAsync(db, scope.UserId, ct);
            var now = Now;
            var (item, rejected) = await CheckCodeAsync(db, scope, code, owner, now, ct);
            if (item is null)
            {
                if (rejected)
                {
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                return Result<T>.Fail(Invalid);
            }

            item.ConsumedAt = now;
            var result = await mutate(db, owner, now, ct);
            if (!result.IsSuccess)
                return result;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }, ct);
    }

    // The caller holds the scope and user locks. A rejected code changes only failure accounting.
    internal async Task<(VerificationChallenge? Item, bool WrongCode)> CheckCodeAsync(
        AppDbContext db, VerificationScope scope, string code, User? owner, DateTime now, CancellationToken ct)
    {
        if (!Valid(scope) || !OtpCryptography.IsCode(code)) return (null, false);
        var item = await Open(db, scope).SingleOrDefaultAsync(ct);
        if (item is null || item.SentAt > now || item.ExpiresAt <= now || item.FailedAttempts >= 5 ||
            scope.UserId is not null && (owner is null || owner.SecurityStamp != scope.OwnerStamp))
            return (null, false);
        var recent = db.VerificationChallenges.Where(x => x.CreatedAt > now.AddHours(-1) && x.Purpose == scope.Purpose);
        var destinationFailures = await recent.Where(x => x.Destination == scope.Destination && x.Channel == scope.Channel)
            .SumAsync(x => (int)x.FailedAttempts, ct);
        if (destinationFailures >= FailedAttemptsPerHour || scope.UserId != null &&
            await recent.Where(x => x.UserId == scope.UserId).SumAsync(x => (int)x.FailedAttempts, ct) >= FailedAttemptsPerHour)
            return (null, false);
        var matches = crypto.Matches(item, code);
        if (matches is null)
            return (null, false);
        if (!matches.Value)
        {
            item.FailedAttempts++;
            if (item.FailedAttempts == 5)
                item.InvalidatedAt = now;
            return (null, true);
        }

        return (item, false);
    }

    internal DateTime Now
    {
        get
        {
            var time = clock.Now.DateTime;
            return time.AddTicks(-(time.Ticks % TimeSpan.TicksPerSecond));
        }
    }

    private static bool Valid(VerificationScope scope) =>
        scope.Flow is { Length: >= 32 and <= 128 } && scope.Operation is { Length: >= 32 and <= 128 } &&
        Enum.IsDefined(scope.Purpose) &&
        (scope.UserId is null ? scope.Purpose == VerificationPurpose.Register && scope.OwnerStamp is null
            : scope.Purpose != VerificationPurpose.Register && scope.OwnerStamp is { Length: 64 }) &&
        (scope.Purpose switch
        {
            VerificationPurpose.VerifyEmail or VerificationPurpose.ChangeEmail => scope.Channel == VerificationChannel.Email,
            VerificationPurpose.VerifyPhone or VerificationPurpose.ChangePhone => scope.Channel == VerificationChannel.Sms,
            _ => true
        }) &&
        VerificationScope.Create(scope.UserId, scope.Destination, scope.Purpose, scope.Flow, scope.Operation)
            is { } normalized && normalized with { OwnerStamp = scope.OwnerStamp } == scope;

    private static string Flow(VerificationScope scope) => OtpCryptography.Hash("flow", scope.Flow);
    private static string Operation(VerificationScope scope) => OtpCryptography.Hash("operation", scope.Operation,
        scope.Purpose.ToString(), scope.Channel.ToString(), scope.Destination, Flow(scope),
        scope.UserId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", scope.OwnerStamp ?? "");
    internal static IEnumerable<string> Keys(VerificationScope scope) =>
        Keys(scope.Destination, scope.Channel, scope.Purpose, Flow(scope), scope.UserId);

    internal static IEnumerable<string> Keys(string destination, VerificationChannel channel, VerificationPurpose purpose,
        string flowHash, int? user)
    {
        yield return IdentityKey(channel == VerificationChannel.Email ? "Email" : "Phone", destination);
        yield return IdentityKey("OtpDestination", OtpCryptography.Hash(channel.ToString(), purpose.ToString(), destination));
        yield return IdentityKey("OtpFlow", flowHash);
        if (user is int userId)
            yield return IdentityKey("OtpUser", userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static IQueryable<VerificationChallenge> Scoped(AppDbContext db, VerificationScope scope)
    {
        var flow = Flow(scope);
        var operation = Operation(scope);
        return db.VerificationChallenges.Where(x => x.UserId == scope.UserId && x.Destination == scope.Destination &&
            x.Channel == scope.Channel && x.Purpose == scope.Purpose && x.FlowHash == flow && x.OperationHash == operation);
    }

    private static IQueryable<VerificationChallenge> Open(AppDbContext db, VerificationScope scope) =>
        Scoped(db, scope).Where(x => x.SentAt != null && x.InvalidatedAt == null && x.ConsumedAt == null);
}
