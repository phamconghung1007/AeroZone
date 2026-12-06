using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task HubRevalidatesScopeSwitchesBranchesAndIsolatesSignals() => WithScheduleAsync(async (db, host, seed, probe) =>
    {
        const string hub = "/hubs/schedule";
        using var guest = NewClient(host);
        using var customer = NewClient(host);
        await SignInAsync(customer, "customer1");
        using var guestNegotiation = await guest.PostAsync(hub + "/negotiate?negotiateVersion=1", null);
        using var customerNegotiation = await customer.PostAsync(hub + "/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, guestNegotiation.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, customerNegotiation.StatusCode);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = deadline.Token;
        async Task<WebSocket> ConnectAsync(string username)
        {
            using var http = NewClient(host);
            using var signIn = await PostAsync(http, "/account/login", await TokenAsync(http),
                [new("Identifier", username), new("Password", FixturePassword)]);
            var cookie = string.Join("; ", signIn.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]));
            var client = host.Server.CreateWebSocketClient();
            client.ConfigureRequest = request => request.Headers.Cookie = cookie;
            var socket = await client.ConnectAsync(new Uri("wss://localhost" + hub), ct);
            await SendAsync(socket, new { protocol = "json", version = 1 }, ct);
            using var handshake = await ReceiveAsync(socket, ct);
            Assert.False(handshake.RootElement.TryGetProperty("error", out _));
            return socket;
        }

        using var staff = await ConnectAsync("staff1_1");
        using var manager = await ConnectAsync("manager1");
        using var admin = await ConnectAsync("admin");
        Assert.False(await JoinAsync(staff, seed.ForeignBranchId, ct));
        Assert.True(await JoinAsync(staff, seed.BranchId, ct));
        Assert.True(await JoinAsync(manager, seed.BranchId, ct));
        Assert.True(await JoinAsync(admin, seed.BranchId, ct));
        Assert.True(await JoinAsync(admin, seed.ForeignBranchId, ct));

        var notifier = host.Services.GetRequiredService<IBookingNotifier>();
        var day = new DateOnly(2026, 12, 4);
        await notifier.ChangedAsync([new(seed.BranchId, day), new(seed.ForeignBranchId, day)], ct);
        await ExpectSignalAsync(staff, seed.BranchId, day, ct);
        await ExpectSignalAsync(manager, seed.BranchId, day, ct);
        await ExpectSignalAsync(admin, seed.ForeignBranchId, day, ct);
        await db.Users.Where(x => x.Username == "staff1_1").ExecuteUpdateAsync(set => set.SetProperty(x => x.SecurityStamp, new string('F', 64)), ct);
        await SendAsync(staff, new { type = 1, invocationId = "revoked", target = "JoinBranch", arguments = new[] { seed.BranchId } }, ct);
        using var revoked = await ReceiveAsync(staff, ct);
        Assert.True(revoked.RootElement.TryGetProperty("error", out _) || revoked.RootElement.GetProperty("type").GetInt32() == 7);
    }, TimeProvider.System);

    private static async Task<bool> JoinAsync(WebSocket socket, int branch, CancellationToken ct)
    {
        await SendAsync(socket, new { type = 1, invocationId = "join", target = "JoinBranch", arguments = new[] { branch } }, ct);
        using var reply = await ReceiveAsync(socket, ct);
        Assert.True(reply.RootElement.TryGetProperty("invocationId", out var id), "Connection closed before the Hub returned the subscription result.");
        Assert.Equal("join", id.GetString());
        return !reply.RootElement.TryGetProperty("error", out _);
    }

    private static async Task ExpectSignalAsync(WebSocket socket, int branch, DateOnly day, CancellationToken ct)
    {
        using var signal = await ReceiveAsync(socket, ct);
        Assert.Equal("bookingChanged", signal.RootElement.GetProperty("target").GetString());
        var payload = signal.RootElement.GetProperty("arguments")[0];
        Assert.Equal(new[] { "branchId", "day" }, payload.EnumerateObject().Select(x => x.Name));
        Assert.Equal(branch, payload.GetProperty("branchId").GetInt32());
        Assert.Equal(day, payload.GetProperty("day").Deserialize<DateOnly>());
    }

    private static Task SendAsync(WebSocket socket, object data, CancellationToken ct) => socket.SendAsync(
        new ArraySegment<byte>(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data) + '\u001e')), WebSocketMessageType.Text, true, ct);

    private static async Task<JsonDocument> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (true)
        {
            var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
                return JsonDocument.Parse("{\"type\":7}");
            Assert.True(result.EndOfMessage);
            var payload = Encoding.UTF8.GetString(buffer, 0, result.Count).Split('\u001e')[0];
            var message = JsonDocument.Parse(payload);
            if (!message.RootElement.TryGetProperty("type", out var type) || type.GetInt32() != 6)
                return message;
            message.Dispose();
        }
    }
}
