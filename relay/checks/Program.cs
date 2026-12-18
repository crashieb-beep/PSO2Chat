using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

int checks = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    checks++;
}
void Reject(Action f)
{
    try { f(); }
    catch (Exception ex) when (ex is ArgumentException or InvalidDataException) { checks++; return; }
    throw new Exception("Expected rejection");
}

var defaultEndpoint = Endpoint.Parse([]);
Check(defaultEndpoint == (IPAddress.Loopback, 5187, null), "loopback defaults");
Reject(() => Endpoint.Parse(["--listen", "http://0.0.0.0:5187"]));
Reject(() => Endpoint.Parse(["--listen", "http://[::]:5187"]));
Reject(() => Endpoint.Parse(["--listen", "https://192.0.2.1:5187"]));
Check(Endpoint.Parse(["--listen", "https://192.0.2.1:5187", "--certificate", "test.pfx"]).Item3 == "test.pfx", "TLS parsing");
Reject(() => Relay.Create([], IPAddress.Any, 0, null));

string[] names = ["Test Sender", "Test Recipient", "Test Recipient", "Test Other", "Bad Sender", "Bounded Output"];
string[] keys = new string[names.Length];
var membersPath = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N") + ".json");
Identity Id(int i) => new(names[i], (ushort)(i + 1));
List<Member> members;
try
{
    for (int i=0; i<keys.Length; i++)
        keys[i] = Members.Issue(membersPath, Id(i));
    Reject(() => Members.Issue(membersPath, Id(0)));
    Reject(() => Members.Issue(membersPath, new Identity("Invalid", 22)));
    members = Members.Read(membersPath);
    string json = File.ReadAllText(membersPath);
    Check(members.Count == keys.Length && keys.All(k => k.Length == 64 && !json.Contains(k)), "hash-only configuration");
}
finally { File.Delete(membersPath); }

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var ct = timeout.Token;
await using var app = Relay.Create(members, IPAddress.Loopback, 0, null);
await app.StartAsync(ct);
try
{
    var url = new UriBuilder(app.Urls.Single()) { Scheme = "ws", Path = "/pso2chat" }.Uri;
    Check(url.IsLoopback, "private endpoint");
    async Task<ClientWebSocket> Connect(string? key, int status = 101, string path = "/pso2chat")
    {
        var client = new ClientWebSocket();
        client.Options.Proxy = null;
        client.Options.CollectHttpResponseDetails = true;
        if (key != null) client.Options.SetRequestHeader("Authorization", "Bearer " + key);
        try { await client.ConnectAsync(new Uri(url, path), ct); }
        catch (WebSocketException) when (status != 101) { }
        Check((int)client.HttpStatusCode == status, $"expected handshake {status}, got {client.HttpStatusCode}");
        return client;
    }
    async Task<JsonElement> Read(ClientWebSocket socket)
    {
        byte[] buffer = new byte[8192];
        var result = await socket.ReceiveAsync(buffer.AsMemory(), ct);
        Check(result.EndOfMessage && result.MessageType == WebSocketMessageType.Text, "text response");
        return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, result.Count));
    }
    async Task<ClientWebSocket> Login(int i)
    {
        var client = await Connect(keys[i].ToLowerInvariant());
        var hello = await Read(client);
        Check(hello.GetProperty("Type").GetString() == "ready" &&
              hello.GetProperty("Name").GetString() == names[i] &&
              hello.GetProperty("World").GetInt32() == i+1, "server-assigned identity");
        return client;
    }
    async Task Closed(ClientWebSocket socket, WebSocketCloseStatus status)
    {
        var result = await socket.ReceiveAsync(new byte[64].AsMemory(), ct);
        Check(result.MessageType == WebSocketMessageType.Close && socket.CloseStatus == status, "expected close " + status);
    }
    Task Send(ClientWebSocket socket, string s, WebSocketMessageType type = WebSocketMessageType.Text, bool end = true)
        => socket.SendAsync(Encoding.UTF8.GetBytes(s).AsMemory(),type,end,ct).AsTask();
    string Message(string packet, params Identity[] recipients)
        => JsonSerializer.Serialize(new { Packet = packet, To = recipients });

    using (await Connect(null, 401)) { }
    using (await Connect(new string('0',64), 401)) { }
    using (await Connect(keys[1], 404, "/pso2chat?token=invalid")) { }
    using (await Connect(keys[1], 404, "/")) { }
    using var sender = await Login(0);
    using (await Connect(keys[0], 409)) { }
    using var recipient = await Login(1);
    using var secondWorld = await Login(2);
    using var other = await Login(3);
    using var invalid = await Login(4);
    string packet = "PC3|test";
    var frame = Message(packet, Id(0), Id(1), Id(1), Id(3), new("Test Missing", 4));
    await Send(sender, frame[..3], end:false);
    await Send(sender, frame[3..]);
    foreach (var peer in new[] { recipient, other })
    {
        var msg = await Read(peer);
        Check(msg.EnumerateObject().Count() == 4 && msg.GetProperty("Type").GetString() == "post" &&
              msg.GetProperty("Name").GetString() == names[0] && msg.GetProperty("World").GetInt32() == 1 &&
              msg.GetProperty("Packet").GetString() == packet, "post identity and privacy");
    }
    // Sentinel messages detect duplicate posts, self-echo and leaks to a namesake on another world.
    await Send(other, Message("PC2|sentinel", Id(0), Id(1), Id(2)));
    foreach (var peer in new[] { sender, recipient, secondWorld })
        Check((await Read(peer)).GetProperty("Packet").GetString() == "PC2|sentinel", "target exclusion and deduplication");
    await Send(sender, frame);
    await Closed(sender, WebSocketCloseStatus.PolicyViolation);
    await Send(invalid, JsonSerializer.Serialize(new { Name="Spoof Identity", Packet=packet, To=new[] { Id(1) } }));
    await Closed(invalid, WebSocketCloseStatus.InvalidPayloadData);
    await Send(secondWorld, Message(packet, Enumerable.Repeat(Id(1),33).ToArray()));
    await Closed(secondWorld, WebSocketCloseStatus.PolicyViolation);
    await Send(recipient, Message("PC3|é",Id(0)));
    await Closed(recipient, WebSocketCloseStatus.PolicyViolation);
    await Send(other, new string('x',12289));
    await Closed(other, WebSocketCloseStatus.MessageTooBig);
    using var again = await Login(0);
    await Send(again, frame);
    await Closed(again, WebSocketCloseStatus.PolicyViolation);
    using var expansion = await Login(5);
    await Send(expansion, "{\"Packet\":\"PC2|" + new string('+',4000) + "\",\"To\":[{\"Name\":\"Test Sender\",\"World\":1}]}");
    await Closed(expansion, WebSocketCloseStatus.MessageTooBig);
    using var binary = await Login(1);
    await Send(binary, frame, WebSocketMessageType.Binary);
    await Closed(binary, WebSocketCloseStatus.InvalidMessageType);
}
finally { await app.StopAsync(); }

// Exercise the optional direct TLS endpoint with a temporary in-memory test certificate.
using var rsa = RSA.Create(2048);
var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var san = new SubjectAlternativeNameBuilder();
san.AddIpAddress(IPAddress.Loopback);
request.CertificateExtensions.Add(san.Build());
using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
using var cert = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null, Endpoint.KeyStorage);
await using var tls = Relay.Create(members, IPAddress.Loopback, 0, cert);
await tls.StartAsync(ct);
try
{
    var url = new UriBuilder(tls.Urls.Single()) { Scheme = "wss", Path = "/pso2chat" }.Uri;
    using var client = new ClientWebSocket();
    client.Options.Proxy = null;
    client.Options.SetRequestHeader("Authorization", "Bearer " + keys[0]);
    client.Options.RemoteCertificateValidationCallback = (_, peer, _, _) => cert.Equals(peer);
    await client.ConnectAsync(url, ct);
    var buffer = new byte[1024];
    var r = await client.ReceiveAsync(buffer.AsMemory(), ct);
    Check(JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0,r.Count)).GetProperty("Type").GetString()=="ready", "TLS ready");
    await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "", ct);
}
finally { await tls.StopAsync(); }
Console.WriteLine($"{checks} local relay checks passed.");
