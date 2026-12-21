using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace SignalChat;

internal sealed record RelayPlayer(string Name,uint World);

// Only the caller can decide which game actors are eligible. A relay identity
// by itself is never evidence of a pair. No game objects cross this boundary.
internal sealed class RelayClient : IDisposable {
    const int MaxFrame=12288;
    const long MaxAge=5000;
    sealed class Session(RelayPlayer me) {
        public readonly RelayPlayer Me=me;
        public readonly CancellationTokenSource Stop=new();
        public readonly Channel<byte[]> Output=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(2){
            SingleReader=true,FullMode=BoundedChannelFullMode.Wait
        });
        public readonly Queue<(RelayPlayer From,string Packet,long At)> Input=new();
        public bool Ready;
        public long NextSend;
    }

    readonly object gate=new();
    Session? session;
    bool disposed;
    string status="Relay disconnected.";
    public bool CanSend {get{lock(gate)return session is {Ready:true} s && Environment.TickCount64>=s.NextSend;}}
    public bool Ready {get{lock(gate)return session?.Ready==true;}}
    public string Status {get{lock(gate)return status;}}

    public static bool ValidEndpoint(string url){
        const string path="/pso2chat";
        if(string.IsNullOrEmpty(url) || url.Length>512 ||
           url.Any(c=>char.IsControl(c) || char.IsWhiteSpace(c) || c is '@' or '#' or '?' or '%' or '\\') ||
           !Uri.TryCreate(url,UriKind.Absolute,out var uri) || !uri.IsWellFormedOriginalString() ||
           uri.Scheme is not ("wss" or "ws") || uri.UserInfo.Length!=0 || uri.Host.Length==0 || uri.Port is <1 or >65535 ||
           uri.AbsolutePath!=path || !url.EndsWith(path,StringComparison.Ordinal) ||
           url.IndexOf('/',uri.Scheme.Length+3)!=url.Length-path.Length)return false;
        if(uri.Scheme=="wss")return true;
        return uri.Scheme=="ws" && (uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(uri.IdnHost,out var ip) && IPAddress.IsLoopback(ip));
    }
    public static bool ValidToken(string token)=>token is {Length:64} && token.All(char.IsAsciiHexDigit);
    static bool ValidPlayer(RelayPlayer p)=>p is {World:>0 and <65535,Name.Length:>=3 and <=40} &&
        p.Name.Split(' ') is [{Length:>0},{Length:>0}] &&
        p.Name.All(c=>char.IsLetter(c) || c is ' ' or '\'' or '-');
    static bool ValidPacket(string p)=>p is {Length:>4 and <=4040} &&
        (p.StartsWith("PC2|",StringComparison.Ordinal) || p.StartsWith("PC3|",StringComparison.Ordinal)) &&
        p.All(c=>c is >= ' ' and <= '~');

    public bool Connect(string url,string token,RelayPlayer me){
        lock(gate){
            if(disposed)return false;
            StopLocked();
            if(!ValidEndpoint(url) || !ValidToken(token) || !ValidPlayer(me)){
                status="Check the relay address, access token and current character.";
                return false;
            }
            var next=session=new Session(me);
            status="Connecting to relay…";
            _=Task.Run(()=>Run(next,new Uri(url),token));
            return true;
        }
    }
    void StopLocked(){
        var old=session;
        session=null;
        status="Relay disconnected.";
        old?.Stop.Cancel();
    }
    public void Disconnect(){lock(gate)StopLocked();}
    public void Dispose(){lock(gate){disposed=true;StopLocked();}}

    // Success means accepted into this session's bounded queue, not delivered.
    public bool Send(string packet,RelayPlayer[] to){
        lock(gate){
            if(session is not {Ready:true} s || to is not {Length:>=1 and <=32} || !ValidPacket(packet))return false;
            long now=Environment.TickCount64;
            if(now<s.NextSend)return false;
            var recipients=to.ToArray();
            if(recipients.Any(p=>!ValidPlayer(p) || p==s.Me) || recipients.Distinct().Count()!=recipients.Length)return false;
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new {Packet=packet,To=recipients});
            if(bytes.Length>MaxFrame || !s.Output.Writer.TryWrite(bytes))return false;
            s.NextSend=now+2500;
            return true;
        }
    }
    public bool TryRead(out RelayPlayer from,out string packet){
        lock(gate){
            if(session is {Ready:true} s){
                while(s.Input.TryDequeue(out var item)){
                    if(Environment.TickCount64-item.At>MaxAge)continue;
                    from=item.From;packet=item.Packet;
                    return true;
                }
            }
        }
        from=null!;packet="";
        return false;
    }

    async Task Run(Session s,Uri endpoint,string token){
        string reason="Relay disconnected.";
        try{
            var ct=s.Stop.Token;
            ct.ThrowIfCancellationRequested();
            using var http=new HttpMessageInvoker(new SocketsHttpHandler{
                AllowAutoRedirect=false,UseCookies=false,UseProxy=false,MaxResponseHeadersLength=16
            });
            using var ws=new ClientWebSocket();
            ws.Options.SetRequestHeader("Authorization","Bearer "+token);
            ws.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);
            ws.Options.KeepAliveTimeout=TimeSpan.FromSeconds(10);
            var buffer=new byte[MaxFrame];
            using(var hello=CancellationTokenSource.CreateLinkedTokenSource(ct)){
                hello.CancelAfter(TimeSpan.FromSeconds(10));
                await ws.ConnectAsync(endpoint,http,hello.Token);
                var (identity,_)=await Read(ws,buffer,true,hello.Token);
                if(identity!=s.Me){
                    reason="Relay identity does not match the current character.";
                    return;
                }
            }
            lock(gate){
                if(session!=s)return;
                s.Ready=true;
                status="Relay connected.";
            }
            var incoming=Receive(s,ws,buffer,ct);
            var outgoing=Write(s,ws,ct);
            await Task.WhenAny(incoming,outgoing);
            lock(gate)s.Ready=false;
            s.Stop.Cancel();
            await Task.WhenAll(incoming,outgoing);
        }catch(OperationCanceledException) when(!s.Stop.IsCancellationRequested){
            reason="Relay timed out.";
        }catch(Exception){
            // Do not record remote close reasons, exception details or request data.
            reason="Relay closed or unavailable. Check the connection and access token.";
        }finally{
            lock(gate){
                if(session==s){session=null;status=reason;}
            }
            s.Output.Writer.TryComplete();
            s.Stop.Dispose();
        }
    }
    static async Task Write(Session s,ClientWebSocket ws,CancellationToken ct){
        await foreach(var bytes in s.Output.Reader.ReadAllAsync(ct)){
            ct.ThrowIfCancellationRequested();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(MaxAge));
            await ws.SendAsync(bytes.AsMemory(),WebSocketMessageType.Text,true,timeout.Token);
        }
    }
    async Task Receive(Session s,ClientWebSocket ws,byte[] buffer,CancellationToken ct){
        var times=new Queue<long>();
        while(true){
            ct.ThrowIfCancellationRequested();
            var (from,packet)=await Read(ws,buffer,false,ct);
            if(from==s.Me)continue;
            long now=Environment.TickCount64;
            while(times.TryPeek(out var t) && now-t>=10000)times.Dequeue();
            if(times.Count>=16)continue;
            times.Enqueue(now);
            lock(gate){
                if(session!=s)return;
                if(s.Input.Count<16)s.Input.Enqueue((from,packet,now));
            }
        }
    }
    static async Task<(RelayPlayer,string)> Read(ClientWebSocket ws,byte[] buffer,bool hello,CancellationToken ct){
        int used=0;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        for(int part=0;part<32;part++){
            var chunk=await ws.ReceiveAsync(buffer.AsMemory(used),timeout.Token);
            if(chunk.MessageType!=WebSocketMessageType.Text)throw new InvalidDataException();
            used+=chunk.Count;
            if(!chunk.EndOfMessage){
                if(used>=buffer.Length)throw new InvalidDataException();
                if(part==0)timeout.CancelAfter(TimeSpan.FromMilliseconds(MaxAge));
                continue;
            }
            using var doc=JsonDocument.Parse(buffer.AsMemory(0,used),new JsonDocumentOptions{
                MaxDepth=2,AllowDuplicateProperties=false
            });
            var obj=doc.RootElement;
            if(obj.GetPropertyCount()!=(hello?3:4) ||
               obj.GetProperty("Type").GetString()!=(hello?"ready":"post"))throw new InvalidDataException();
            var from=new RelayPlayer(obj.GetProperty("Name").GetString()??"",obj.GetProperty("World").GetUInt32());
            string packet=hello?"":obj.GetProperty("Packet").GetString()??"";
            if(!ValidPlayer(from) || !hello && !ValidPacket(packet))throw new InvalidDataException();
            return (from,packet);
        }
        throw new InvalidDataException();
    }
}
