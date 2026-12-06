using System.Globalization;
using System.Security.Claims;
using AeroZone.Application.Abstractions;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AeroZone.Web.Operations;

[Authorize(Policy = "Operations")]
public sealed class ScheduleHub(IScheduleSubscription schedules) : Hub
{
    public async Task JoinBranch(int branchId)
    {
        var ct = Context.ConnectionAborted;
        if (Context.Items.Remove(nameof(JoinBranch), out var previous) && previous is int previousId)
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(previousId), ct);

        if (HttpContextCurrentUser.ReadIdentity(Context.User) is not { } identity ||
            Context.User?.Identity is not ClaimsIdentity claims ||
            !HttpContextCurrentUser.TryReadClaim(claims, "stamp", out var stamp) || string.IsNullOrEmpty(stamp))
        {
            Context.Abort();
            throw new HubException("Phiên vận hành không còn khả dụng.");
        }
        var result = await schedules.CanJoinAsync(identity, stamp, branchId, ct);
        if (!result.IsSuccess)
        {
            Context.Abort();
            throw new HubException("Phiên vận hành không còn khả dụng.");
        }
        if (!result.Data)
            throw new HubException("Chi nhánh không khả dụng.");

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(branchId), ct);
        Context.Items[nameof(JoinBranch)] = branchId;
    }

    internal static string Group(int branchId) => $"branch-{branchId.ToString(CultureInfo.InvariantCulture)}";
}

internal sealed class SignalRBookingNotifier(IHubContext<ScheduleHub> hub) : IBookingNotifier
{
    public async Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct)
    {
        foreach (var change in changes)
            await hub.Clients.Group(ScheduleHub.Group(change.BranchId)).SendAsync("bookingChanged",
                new { change.BranchId, change.Day }, ct);
    }
}
