using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Tessera.Online;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration.GetValue<bool>("FORWARDEDHEADERS_ENABLED"))
    throw new InvalidOperationException("Use Tessera:TrustLoopbackProxy for a same-machine HTTPS proxy.");

bool trustLoopbackProxy = builder.Configuration.GetValue<bool>("Tessera:TrustLoopbackProxy");
bool allowLoopbackHttp = !trustLoopbackProxy && builder.Configuration.GetValue("Tessera:AllowLoopbackHttp", true);
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://127.0.0.1:8080");
builder.WebHost.ConfigureKestrel(server =>
{
    server.Limits.MaxConcurrentConnections = 1024;
    server.Limits.MaxConcurrentUpgradedConnections = 768;
    server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
    server.ConfigureHttpsDefaults(https => https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<HttpContext, string>(context => context.Request.Path.StartsWithSegments("/ws")
            ? RateLimitPartition.GetFixedWindowLimiter(ClientAddress(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1)
            })
            : RateLimitPartition.GetNoLimiter("other")),
        PartitionedRateLimiter.Create<HttpContext, string>(context => context.Request.Path.StartsWithSegments("/ws")
            ? RateLimitPartition.GetConcurrencyLimiter(ClientAddress(context), _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = 8
            })
            : RateLimitPartition.GetNoLimiter("other")));
});
builder.Services.AddSingleton<MatchAuthority>();
builder.Services.AddHostedService(services => services.GetRequiredService<MatchAuthority>());
var app = builder.Build();
if (trustLoopbackProxy)
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1,
        RequireHeaderSymmetry = true
    };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    forwarded.KnownProxies.Add(IPAddress.Loopback);
    forwarded.KnownProxies.Add(IPAddress.IPv6Loopback);
    app.UseForwardedHeaders(forwarded);
}

app.UseRateLimiter();
var lobby = new Lobby(allowLoopbackHttp, app.Services.GetRequiredService<MatchAuthority>(),
    app.Lifetime.ApplicationStopping);
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(20),
    KeepAliveTimeout = TimeSpan.FromSeconds(20)
});
app.MapGet("/health", () => Results.Ok());
app.MapGet("/ws", lobby.Accept);
app.Run();

static string ClientAddress(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress;
    return (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString() ?? "unknown";
}

internal sealed class Lobby(bool allowLoopbackHttp, MatchAuthority authority, CancellationToken stopping)
{
    private const int MaxRooms = 256;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly Dictionary<string, Room> _rooms = new();
    private readonly object _gate = new();

    public async Task Accept(HttpContext context)
    {
        bool localHttp = allowLoopbackHttp && RoomProtocol.IsLoopback(context.Connection.RemoteIpAddress)
            && RoomProtocol.IsLoopback(context.Connection.LocalIpAddress)
            && RoomProtocol.IsLoopbackLiteral(context.Request.Host.Host);
        if ((!context.Request.IsHttps && !localHttp) || context.Request.Headers.ContainsKey("Origin")
            || context.Request.QueryString.HasValue)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
        using var messages = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = 48,
            TokensPerPeriod = 24,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            AutoReplenishment = true
        });
        var peer = new Peer(lifetime);
        var send = Send(socket, peer, lifetime.Token);

        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            var first = await Read(socket, handshake.Token);
            if (first == null || !Enter(peer, first)) return;

            while (await Read(socket, lifetime.Token) is { } message)
            {
                using var permit = messages.AttemptAcquire();
                if (!permit.IsAcquired)
                {
                    Reject(peer, "rate");
                    break;
                }
                if (!await Receive(peer, message)) break;
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException
            or JsonException or DecoderFallbackException)
        {
            // The socket has ended or sent an invalid message.
        }
        finally
        {
            Leave(peer);
            peer.Outbound.Writer.TryComplete();
            try
            {
                await send.WaitAsync(TimeSpan.FromSeconds(2));
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var close = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    var status = peer.Rejection != null
                        ? WebSocketCloseStatus.PolicyViolation
                        : WebSocketCloseStatus.NormalClosure;
                    await socket.CloseAsync(status, peer.Rejection ?? "", close.Token);
                }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or TimeoutException)
            {
                lifetime.Cancel();
            }
        }
    }

    private bool Enter(Peer peer, RoomMessage message)
    {
        lock (_gate)
        {
            if (message.Version != RoomProtocol.Version)
                return Reject(peer, "version");
            if (message.Action != null || message.Detail != null || message.State != null || message.Sequence != 0)
                return Reject(peer, "protocol");

            if (message.Type == RoomEvent.Create && message.Code == null)
            {
                if (_rooms.Count >= MaxRooms) return Reject(peer, "capacity");
                string code;
                do { code = RandomNumberGenerator.GetString(RoomProtocol.CodeAlphabet, RoomProtocol.CodeLength); }
                while (_rooms.ContainsKey(code));

                peer.Room = new Room(code, peer);
                _rooms.Add(code, peer.Room);
                peer.Lifetime.CancelAfter(TimeSpan.FromMinutes(10));
                peer.Post(new RoomMessage(RoomEvent.Created, code));
                return true;
            }

            if (message.Type != RoomEvent.Join || !RoomProtocol.IsCode(message.Code)
                || !_rooms.TryGetValue(message.Code, out var room))
                return Reject(peer, "missing");
            if (room.Guest != null) return Reject(peer, "full");

            peer.Room = room;
            room.Guest = peer;
            room.Host.Lifetime.CancelAfter(TimeSpan.FromSeconds(20));
            peer.Lifetime.CancelAfter(TimeSpan.FromSeconds(20));
            var matched = new RoomMessage(RoomEvent.Matched, room.Code);
            room.Host.Post(matched);
            peer.Post(matched);
            return true;
        }
    }

    private Task<bool> Receive(Peer peer, RoomMessage message)
    {
        lock (_gate)
        {
            var room = peer.Room;
            if (room == null || room.Closed) return Task.FromResult(false);
            if (message.Version != RoomProtocol.Version || message.Code != null || message.State != null)
                return Task.FromResult(Reject(peer, "protocol"));

            switch (message.Type)
            {
                case RoomEvent.Ready when room.Guest != null && !room.Active && !peer.Ready
                    && message.Sequence == 0 && message.Action == null && message.Detail == null:
                    peer.Ready = true;
                    if (!room.Host.Ready || !room.Guest.Ready) return Task.FromResult(true);
                    room.Operation = authority.Invoke(AuthorityOperation.Open, room.MatchId);
                    return CompleteOpen(room, room.Operation);

                case RoomEvent.Request when room.Active && message.Detail == null && RoomProtocol.IsAction(message.Action):
                    return Submit(room, peer, message);

                default:
                    return Task.FromResult(Reject(peer, "protocol"));
            }
        }
    }

    private async Task<bool> CompleteOpen(Room room, Task<AuthorityReply> operation)
    {
        var result = await operation;
        lock (_gate)
        {
            if (room.Closed) return false;
            if (!result.Accepted || !RoomProtocol.IsState(result.State) || result.Team != 0 || result.Ended)
            {
                CloseRoom(room, error: result.Detail == AuthorityProtocol.Capacity ? "capacity" : "authority");
                return false;
            }

            room.Active = true;
            room.State = result.State;
            room.Host.Lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
            room.Guest.Lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
            room.Broadcast(new RoomMessage(RoomEvent.Start, State: result.State));
            return true;
        }
    }

    private Task<bool> Submit(Room room, Peer peer, RoomMessage message)
    {
        int team = peer == room.Host ? 0 : 1;
        string error = room.Ended ? "Матч уже завершён."
            : room.Team != team ? "Сейчас ход другого игрока."
            : message.Sequence != room.NextSequence ? "Эта команда устарела."
            : room.Pending ? "Сервер ещё выполняет действие."
            : null;
        if (error != null)
        {
            peer.Post(new RoomMessage(RoomEvent.Rejected, Detail: error, Sequence: message.Sequence));
            return Task.FromResult(true);
        }

        room.Pending = true;
        room.Operation = authority.Invoke(AuthorityOperation.Apply, room.MatchId, team, message.Action);
        return CompleteOrder(room, peer, message, room.Operation);
    }

    private async Task<bool> CompleteOrder(Room room, Peer peer, RoomMessage order, Task<AuthorityReply> operation)
    {
        var result = await operation;
        lock (_gate)
        {
            if (room.Closed) return false;
            room.Pending = false;
            if (!RoomProtocol.IsState(result.State) || (uint)result.Team > 1
                || !result.Accepted && (result.State != room.State || !RoomProtocol.IsRejection(result.Detail)))
            {
                CloseRoom(room, error: "authority");
                return false;
            }
            if (!result.Accepted)
            {
                peer.Post(new RoomMessage(RoomEvent.Rejected, Detail: result.Detail, Sequence: order.Sequence));
                return true;
            }

            room.State = result.State;
            room.Team = result.Team;
            room.Ended = result.Ended;
            room.Broadcast(new RoomMessage(RoomEvent.Applied, Action: order.Action,
                Sequence: room.NextSequence++, State: result.State));
            return true;
        }
    }

    private static bool Reject(Peer peer, string detail)
    {
        peer.Rejection = detail;
        peer.Post(new RoomMessage(RoomEvent.Error, Detail: detail));
        return false;
    }

    private void Leave(Peer peer)
    {
        lock (_gate)
        {
            var room = peer.Room;
            if (room != null && !room.Closed) CloseRoom(room, peer);
        }
    }

    private void CloseRoom(Room room, Peer departing = null, string error = null)
    {
        room.Closed = true;
        _rooms.Remove(room.Code);
        var notice = error == null ? new RoomMessage(RoomEvent.Closed) : new RoomMessage(RoomEvent.Error, Detail: error);
        foreach (var peer in new[] { room.Host, room.Guest })
        {
            if (peer == null || peer == departing) continue;
            peer.Rejection = error;
            peer.Post(notice);
            peer.Outbound.Writer.TryComplete();
            peer.Lifetime.CancelAfter(TimeSpan.FromSeconds(4));
        }

        if (room.Operation != null) _ = ReleaseMatch(room.MatchId, room.Operation);
    }

    private async Task ReleaseMatch(string match, Task<AuthorityReply> operation)
    {
        await operation;
        await authority.Invoke(AuthorityOperation.Close, match);
    }

    private static async Task<RoomMessage> Read(WebSocket socket, CancellationToken token)
    {
        var buffer = new byte[RoomProtocol.MaxMessageBytes];
        int size = 0;
        while (size < buffer.Length)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(size), token);
            if (result.MessageType != WebSocketMessageType.Text) return null;
            size += result.Count;
            if (result.EndOfMessage)
                return RoomProtocol.Decode(Utf8.GetString(buffer, 0, size));
        }
        return null;
    }

    private static async Task Send(WebSocket socket, Peer peer, CancellationToken token)
    {
        try
        {
            await foreach (var message in peer.Outbound.Reader.ReadAllAsync(token))
            {
                byte[] payload = Encoding.UTF8.GetBytes(RoomProtocol.Encode(message));
                if (payload.Length > RoomProtocol.MaxMessageBytes) break;
                await socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, true, token);
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException)
        {
            peer.Lifetime.Cancel();
        }
    }

    private sealed class Peer(CancellationTokenSource lifetime)
    {
        public readonly CancellationTokenSource Lifetime = lifetime;
        public readonly Channel<RoomMessage> Outbound = Channel.CreateBounded<RoomMessage>(32);
        public Room Room;
        public bool Ready;
        public string Rejection;

        public void Post(RoomMessage message)
        {
            if (!Outbound.Writer.TryWrite(message)) Lifetime.Cancel();
        }
    }

    private sealed class Room(string code, Peer host)
    {
        public readonly string Code = code;
        public readonly string MatchId = Guid.NewGuid().ToString("N");
        public readonly Peer Host = host;
        public Peer Guest;
        public bool Active;
        public bool Closed;
        public bool Pending;
        public bool Ended;
        public int Team;
        public int NextSequence = 1;
        public string State;
        public Task<AuthorityReply> Operation;

        public void Broadcast(RoomMessage message)
        {
            Host.Post(message);
            Guest.Post(message);
        }
    }
}
