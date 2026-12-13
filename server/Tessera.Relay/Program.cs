using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Tessera.Online;

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://127.0.0.1:8080");
var app = builder.Build();
var lobby = new Lobby();
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(20),
    KeepAliveTimeout = TimeSpan.FromSeconds(20)
});
app.MapGet("/health", () => Results.Ok());
app.MapGet("/ws", lobby.Accept);
app.Run();

internal sealed class Lobby
{
    private const int MaxRooms = 256;
    private readonly Dictionary<string, Room> _rooms = new();
    private readonly object _gate = new();

    public async Task Accept(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        var peer = new Peer(lifetime);
        var send = Send(socket, peer, lifetime.Token);

        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            var first = await Read(socket, handshake.Token);
            if (first == null || !Enter(peer, first)) return;

            while (await Read(socket, lifetime.Token) is { } message)
                if (!Receive(peer, message)) break;
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or JsonException)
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
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", close.Token);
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

            if (message.Type == RoomEvent.Create)
            {
                if (_rooms.Count >= MaxRooms) return Reject(peer, "capacity");
                string code;
                do { code = RandomNumberGenerator.GetString(RoomProtocol.CodeAlphabet, RoomProtocol.CodeLength); }
                while (_rooms.ContainsKey(code));

                peer.Room = new Room(code, peer);
                _rooms.Add(code, peer.Room);
                peer.Post(new RoomMessage(RoomEvent.Created, code));
                return true;
            }

            if (message.Type != RoomEvent.Join || !RoomProtocol.IsCode(message.Code)
                || !_rooms.TryGetValue(message.Code, out var room))
                return Reject(peer, "missing");
            if (room.Guest != null) return Reject(peer, "full");

            peer.Room = room;
            room.Guest = peer;
            var matched = new RoomMessage(RoomEvent.Matched, room.Code);
            room.Host.Post(matched);
            peer.Post(matched);
            return true;
        }
    }

    private bool Receive(Peer peer, RoomMessage message)
    {
        lock (_gate)
        {
            var room = peer.Room;
            if (room == null || room.Closed) return false;
            bool host = peer == room.Host;

            switch (message.Type)
            {
                case RoomEvent.Ready when room.Guest != null && !room.Active:
                    peer.Ready = true;
                    if (room.Host.Ready && room.Guest.Ready)
                    {
                        room.Active = true;
                        var start = new RoomMessage(RoomEvent.Start);
                        room.Host.Post(start);
                        room.Guest.Post(start);
                    }
                    return true;

                case RoomEvent.Request when !host && room.Active && room.GuestTurn
                    && room.Pending == null && message.Action != null:
                    room.Pending = message.Action;
                    room.Host.Post(new RoomMessage(RoomEvent.Request, Action: message.Action));
                    return true;

                case RoomEvent.Applied when host && room.Active && message.Action != null
                    && (!room.GuestTurn || room.Pending == message.Action):
                    room.Pending = null;
                    if (message.Action.Kind == ActionKind.EndTurn) room.GuestTurn = !room.GuestTurn;
                    room.Guest.Post(new RoomMessage(RoomEvent.Applied, Action: message.Action));
                    return true;

                case RoomEvent.Rejected when host && room.Pending != null:
                    room.Pending = null;
                    room.Guest.Post(new RoomMessage(RoomEvent.Rejected, Detail: message.Detail));
                    return true;

                default:
                    return Reject(peer, "protocol");
            }
        }
    }

    private static bool Reject(Peer peer, string detail)
    {
        peer.Post(new RoomMessage(RoomEvent.Error, Detail: detail));
        return false;
    }

    private void Leave(Peer peer)
    {
        lock (_gate)
        {
            var room = peer.Room;
            if (room == null || room.Closed) return;
            room.Closed = true;
            _rooms.Remove(room.Code);
            var other = peer == room.Host ? room.Guest : room.Host;
            if (other == null) return;
            other.Post(new RoomMessage(RoomEvent.Closed));
            other.Outbound.Writer.TryComplete();
            other.Lifetime.CancelAfter(TimeSpan.FromSeconds(4));
        }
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
                return RoomProtocol.Decode(Encoding.UTF8.GetString(buffer, 0, size));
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

        public void Post(RoomMessage message)
        {
            if (!Outbound.Writer.TryWrite(message)) Lifetime.Cancel();
        }
    }

    private sealed class Room(string code, Peer host)
    {
        public readonly string Code = code;
        public readonly Peer Host = host;
        public Peer Guest;
        public bool Active;
        public bool Closed;
        public bool GuestTurn;
        public MatchAction Pending;
    }
}
