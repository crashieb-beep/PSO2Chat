using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal sealed class Relay
{
    private const int MaxFrame = 12288;

    private sealed record Post(string Packet, Identity[] To);

    private sealed class Account(Identity identity)
    {
        internal readonly Identity Who = identity;
        internal Channel<byte[]>? Online;
        internal long NextPost;
    }

    private readonly Dictionary<Identity,Account> directory = new();
    private readonly Dictionary<string,Account> accounts = new(StringComparer.OrdinalIgnoreCase);
    private long reset;
    private int attempts;

    private Relay(IEnumerable<Member> members)
    {
        foreach (var m in members)
        {
            var account = new Account(new Identity(m.Name, m.World));
            directory.Add(account.Who, account);
            accounts.Add(m.TokenHash, account);
        }
    }

    internal static WebApplication Create(IEnumerable<Member> members, IPAddress ip, int port, X509Certificate2? cert)
    {
        if (!IPAddress.IsLoopback(ip) && cert == null) throw new ArgumentException();
        var relay = new Relay(members);
        var builder = WebApplication.CreateSlimBuilder();
        // Never load additional listening endpoints or request logging from host configuration.
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxConcurrentConnections = 256;
            k.Limits.MaxConcurrentUpgradedConnections = 128;
            k.Limits.MaxRequestHeadersTotalSize = 8192;
            k.Limits.MaxRequestBodySize = 0;
            k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(15);
            k.Listen(ip, port, endpoint =>
            {
                endpoint.Protocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http1;
                if (cert != null) endpoint.UseHttps(cert);
            });
        });
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25),
            KeepAliveTimeout = TimeSpan.FromSeconds(15)
        });
        app.Run(context => relay.Connect(context, app.Lifetime.ApplicationStopping));
        return app;
    }

    private bool AllowHandshake()
    {
        lock (accounts)
        {
            long now = Environment.TickCount64;
            if (now >= reset) { reset = now + 10000; attempts = 0; }
            return ++attempts <= 160;
        }
    }

    private async Task Connect(HttpContext ctx, CancellationToken shutdown)
    {
        var req = ctx.Request;
        if (!AllowHandshake()) { ctx.Response.StatusCode = 429; return; }
        if (req.Method != "GET" || req.Path.Value != "/pso2chat" || req.QueryString.HasValue ||
            req.Headers.ContainsKey("Origin") || !ctx.WebSockets.IsWebSocketRequest)
        { ctx.Response.StatusCode = 404; return; }
        if (!req.IsHttps && (ctx.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
            (req.Headers.TryGetValue("X-Forwarded-Proto", out var proto) && proto.ToString() != "https")))
        { ctx.Response.StatusCode = 403; return; }
        string auth = req.Headers.Authorization.ToString();
        if (auth.Length != 71 || !auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !auth[7..].All(char.IsAsciiHexDigit) || !accounts.TryGetValue(Members.Hash(auth[7..]), out var user))
        { ctx.Response.StatusCode = 401; return; }
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(8)
        {
            SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest
        });
        if (Interlocked.CompareExchange(ref user.Online, queue, null) != null)
        { ctx.Response.StatusCode = 409; return; }
        try
        {
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var end = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, shutdown);
            await Send(socket, JsonSerializer.SerializeToUtf8Bytes(new { Type = "ready", user.Who.Name, user.Who.World }), end.Token);
            var input = Receive(socket, user, end.Token);
            var output = Forward(socket, queue.Reader, end.Token);
            try
            {
                if (await Task.WhenAny(input, output) == input && input.IsCompletedSuccessfully)
                {
                    queue.Writer.TryComplete();
                    end.CancelAfter(1500);
                    await output;
                    await socket.CloseOutputAsync(input.Result, "", end.Token);
                }
            }
            finally
            {
                end.Cancel();
                await Task.WhenAll(input, output);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or InvalidOperationException)
        {
            // Peer disconnected, timed out, or the host is stopping.
        }
        finally
        {
            queue.Writer.TryComplete();
            Interlocked.Exchange(ref user.Online, null);
        }
    }

    private static async Task Send(WebSocket socket, byte[] data, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(5000);
        await socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, deadline.Token);
    }

    private static async Task Forward(WebSocket socket, ChannelReader<byte[]> queue, CancellationToken token)
    {
        await foreach (var message in queue.ReadAllAsync(token))
            await Send(socket, message, token);
    }

    private async Task<WebSocketCloseStatus> Receive(WebSocket socket, Account user, CancellationToken token)
    {
        byte[] buffer = new byte[MaxFrame];
        while (true)
        {
            int size = 0, chunks = 0;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            while (true)
            {
                if (++chunks > 64 || size >= buffer.Length) return WebSocketCloseStatus.MessageTooBig;
                var r = await socket.ReceiveAsync(buffer.AsMemory(size), deadline.Token);
                if (r.MessageType == WebSocketMessageType.Close) return WebSocketCloseStatus.NormalClosure;
                if (r.MessageType != WebSocketMessageType.Text) return WebSocketCloseStatus.InvalidMessageType;
                size += r.Count;
                if (r.EndOfMessage) break;
                if (chunks == 1) deadline.CancelAfter(5000);
            }

            long now = Environment.TickCount64;
            if (now < user.NextPost) return WebSocketCloseStatus.PolicyViolation;
            user.NextPost = now + 2250;
            Post? post;
            try { post = JsonSerializer.Deserialize<Post>(buffer.AsSpan(0, size), Members.Json); }
            catch (JsonException) { return WebSocketCloseStatus.InvalidPayloadData; }
            if (post?.Packet is not { Length: > 4 and <= 4040 } packet ||
                !(packet.StartsWith("PC2|", StringComparison.Ordinal) || packet.StartsWith("PC3|", StringComparison.Ordinal)) ||
                packet.Any(c => c is < ' ' or > '~') || post.To is not { Length: > 0 and <= 32 } ||
                post.To.Any(t => t == null || !t.Valid()))
                return WebSocketCloseStatus.PolicyViolation;

            var message = JsonSerializer.SerializeToUtf8Bytes(new { Type = "post", user.Who.Name, user.Who.World, Packet = packet });
            // JSON escaping can expand a bounded ASCII packet on its way out.
            if (message.Length > MaxFrame) return WebSocketCloseStatus.MessageTooBig;
            foreach (var who in post.To.Distinct())
            {
                if (directory.TryGetValue(who, out var target) && target != user)
                    Volatile.Read(ref target.Online)?.Writer.TryWrite(message);
            }
        }
    }
}
