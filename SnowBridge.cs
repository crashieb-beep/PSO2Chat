#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SignalChat;

/// <summary>
/// Optional Snowcloak V1 extension. No Snowcloak assembly, server access or account data.
/// Call Tick, Send, Paired and Dispose on the framework thread. Only Send publishes.
/// Extension data is shared state, not addressed chat. The caller owns expiry and deduplication.
/// </summary>
public sealed class SnowBridge : IDisposable
{
    const string Prefix="Snowcloak.V1.";
    const int Permissions=1|16|32; // ReadPairData, TransmitExtensionData, ReceiveExtensionData
    const int MaxBytes=4096;
    readonly IDalamudPluginInterface pi;
    readonly Func<ushort,string,bool> receive;
    readonly string name;
    readonly string token=Guid.NewGuid().ToString("N");
    readonly ICallGateSubscriber<(int,int)> version;
    readonly ICallGateSubscriber<int> connection;
    readonly ICallGateSubscriber<string,string,int,string> register;
    readonly ICallGateSubscriber<string,string,string> grant;
    readonly ICallGateSubscriber<string,string,bool> unregister;
    readonly ICallGateSubscriber<string,string,ushort,string> resolve;
    readonly ICallGateSubscriber<string,string,string,bool> publish;
    ICallGateSubscriber<string,ushort,string,object>? updates;
    ICallGateSubscriber<string,object>? state;
    record struct Pending(string Uid,ushort Index,string Data,long Received,long Due);
    readonly Queue<Pending> incoming=new();
    public int Checked {get;private set;}
    public int Missed {get;private set;}
    public int PayloadLimit=>limit;
    public int CooldownMs=>(int)Math.Clamp(nextSend-Environment.TickCount64,0,int.MaxValue);
    bool subscribed,registered,enabled,disposed;
    volatile bool accepting;
    long nextCheck, nextSend;
    int limit=MaxBytes, interval=2500;
    public bool Ready { get; private set; }
    public string Status { get; private set; }="Snowcloak sharing is off.";

    public SnowBridge(IDalamudPluginInterface pi,Func<ushort,string,bool> receive)
    {
        this.pi=pi;
        this.receive=receive;
        name=pi.InternalName;
        version=pi.GetIpcSubscriber<(int,int)>(Prefix+"ApiVersion");
        connection=pi.GetIpcSubscriber<int>(Prefix+"GetConnectionState");
        register=pi.GetIpcSubscriber<string,string,int,string>(Prefix+"Ext.Register");
        grant=pi.GetIpcSubscriber<string,string,string>(Prefix+"Ext.GetGrant");
        unregister=pi.GetIpcSubscriber<string,string,bool>(Prefix+"Ext.Unregister");
        resolve=pi.GetIpcSubscriber<string,string,ushort,string>(Prefix+"ResolvePair");
        publish=pi.GetIpcSubscriber<string,string,string,bool>(Prefix+"Ext.SetLocalData");
    }

    public void Tick(bool enabled)
    {
        if(disposed)return;
        if(!enabled)
        {
            if(this.enabled)Stop();
            return;
        }
        this.enabled=true;
        long now=Environment.TickCount64;
        if(now>=nextCheck)
        {
            nextCheck=now+2000;
            try { Check(now); }
            catch { Wait("Snowcloak is unavailable. Retrying.",now+6000); }
        }
        if(!Ready)return;
        int count;
        lock(incoming)count=Math.Min(12,incoming.Count);
        for(int i=0;i<count && Ready;i++)
        {
            Pending item;
            lock(incoming) if(!incoming.TryDequeue(out item))break;
            if(now-item.Received>2300){Missed++;continue;}
            if(now<item.Due){Retry(item);continue;}
            var match=Match(item.Index,item.Uid);
            if(match==PairState.Reject){Missed++;continue;}
            if(match==PairState.Loading){Retry(item with {Due=now+125});continue;}
            try {
                if(receive(item.Index,item.Data))Checked++;
                else Retry(item with {Due=now+125});
            }
            catch { Missed++;Status="Skipped an unreadable cut-in."; }
        }
    }

    void Retry(Pending item){
        lock(incoming)if(accepting && incoming.Count<48)incoming.Enqueue(item);
    }

    void Check(long now)
    {
        if(!version.HasFunction || !grant.HasFunction || !register.HasFunction || !unregister.HasFunction ||
           !resolve.HasFunction || !publish.HasFunction || !connection.HasFunction)
        {
            Wait("Waiting for Snowcloak V1.",now+5000);
            return;
        }
        var (major,_)=version.InvokeFunc();
        if(major!=1){Wait("Unsupported Snowcloak API.",now+15000);return;}
        bool wasRegistered=registered;
        // Check an existing grant instead of repeatedly prompting while permissions are pending.
        string json=wasRegistered ? grant.InvokeFunc(name,token) : register.InvokeFunc(name,token,Permissions);
        using var doc=JsonDocument.Parse(json);
        var g=doc.RootElement;
        if(!True(g,"accepted"))
        {
            registered=false;
            Wait(wasRegistered ? "Snowcloak reloaded. Reconnecting." : "Snowcloak registration unavailable.",
                now+(wasRegistered?1500:15000));
            return;
        }
        registered=true;
        if(!g.TryGetProperty("grantedPermissions",out var flags) || !flags.TryGetInt32(out int allowed) ||
            (allowed & Permissions)!=Permissions)
        {
            Wait("Allow pair data and extension send/receive in Snowcloak integrations.",now+2500);
            return;
        }
        if(connection.InvokeFunc()!=2){Wait("Waiting for Snowcloak to connect.",now+3000);return;}
        var key=g.GetProperty("pluginKey").GetString();
        if(string.IsNullOrWhiteSpace(key) || !string.Equals(key,name,StringComparison.OrdinalIgnoreCase))
        {
            Wait("Snowcloak returned an unexpected plugin identity.",now+10000);
            return;
        }
        if(g.TryGetProperty("maxBytesPerPlugin",out var bytes) && bytes.TryGetInt32(out int max))
            limit=Math.Clamp(max,0,MaxBytes);
        if(g.TryGetProperty("minPushIntervalMs",out var ms) && ms.TryGetInt32(out int min))
            // Respect the provider's send limit even when its notifications bunch up.
            interval=Math.Max(2000,min);
        if(!subscribed)
        {
            updates=pi.GetIpcSubscriber<string,ushort,string,object>(Prefix+"Plugin."+key+"."+token+".ExtensionDataApplied");
            updates.Subscribe(Enqueue);
            subscribed=true;
            // Recent V1 providers can signal a fresh state during redraw without
            // repeating the older applied callback. Either event is sufficient.
            try {
                state=pi.GetIpcSubscriber<string,object>(Prefix+"Plugin."+key+"."+token+".ExtensionRemoteDataStateChanged");
                state.Subscribe(OnState);
            } catch {state=null;}
        }
        accepting=true;
        Ready=true;
        Status="Snowcloak ready. Shares with eligible pairs.";
    }

    static bool True(JsonElement obj,string property)
        => obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(property,out var e) && e.ValueKind==JsonValueKind.True;

    // A callback can run on a worker. It must not touch game objects or invoke caller code.
    void OnState(string json){
        if(!accepting || string.IsNullOrEmpty(json) || json.Length>32768)return;
        try {
            using var doc=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=6});
            var e=doc.RootElement;
            if(e.ValueKind!=JsonValueKind.Object ||
                !e.TryGetProperty("availability",out var a) || a.ValueKind!=JsonValueKind.Number ||
                !a.TryGetInt32(out int availability) || availability!=1 ||
                !e.TryGetProperty("objectIndex",out var i) || i.ValueKind!=JsonValueKind.Number ||
                !i.TryGetUInt16(out var index) ||
                !e.TryGetProperty("uid",out var u) || u.ValueKind!=JsonValueKind.String ||
                !e.TryGetProperty("data",out var d) || d.ValueKind!=JsonValueKind.String)return;
            Enqueue(u.GetString()!,index,d.GetString()!);
        } catch(JsonException){ /* A malformed state is not a post. */ }
    }

    void Enqueue(string uid,ushort index,string payload)
    {
        if(!accepting || index is 0 or ushort.MaxValue || string.IsNullOrWhiteSpace(uid) || uid.Length>128 ||
           string.IsNullOrEmpty(payload) || payload.Length>MaxBytes || Encoding.UTF8.GetByteCount(payload)>MaxBytes)return;
        lock(incoming)
        {
            if(!accepting || incoming.Count>=48)return;
            foreach(var queued in incoming)
                if(queued.Index==index && queued.Uid==uid && queued.Data==payload)return;
            long now=Environment.TickCount64;
            incoming.Enqueue(new(uid,index,payload,now,now));
        }
    }

    enum PairState { Reject, Loading, Confirmed }
    public bool Paired(ushort index) => Match(index,null)==PairState.Confirmed;
    PairState Match(ushort index,string? eventUid)
    {
        if(!Ready || disposed || index is 0 or ushort.MaxValue)return PairState.Reject;
        try
        {
            string json=resolve.InvokeFunc(name,token,index);
            if(string.IsNullOrWhiteSpace(json) || json=="null")return PairState.Loading;
            using var doc=JsonDocument.Parse(json);
            var pair=doc.RootElement;
            if(!True(pair,"isVisible") || !True(pair,"isOnline") ||
               !pair.TryGetProperty("isPaused",out var paused) || paused.ValueKind!=JsonValueKind.False ||
               !pair.TryGetProperty("objectIndex",out var id) || !id.TryGetUInt16(out var current) || current!=index)return PairState.Reject;
            string? uid=pair.GetProperty("uid").GetString();
            return !string.IsNullOrEmpty(uid) && (eventUid==null || string.Equals(eventUid,uid,StringComparison.Ordinal))
                ?PairState.Confirmed:PairState.Reject;
        }
        catch {return PairState.Reject;}
    }

    public bool Send(string payload)
    {
        if(!Ready || disposed || string.IsNullOrEmpty(payload))return false;
        long now=Environment.TickCount64;
        if(now<nextSend){Status="Wait a moment before the next post.";return false;}
        if(payload.Length>limit || Encoding.UTF8.GetByteCount(payload)>limit)
        {Status="Post exceeds Snowcloak's data limit.";return false;}
        try
        {
            if(connection.InvokeFunc()!=2 || !publish.InvokeFunc(name,token,payload))
            {
                Wait("Snowcloak did not accept the post.",now+2000);
                return false;
            }
            nextSend=now+interval;
            Status="Snowcloak accepted the post.";
            return true;
        }
        catch {Wait("Snowcloak is unavailable. Retrying.",now+5000);return false;}
    }

    void Wait(string status,long retry)
    {
        Ready=accepting=false;
        Status=status;
        nextCheck=retry;
        if(subscribed)
        {
            try{updates?.Unsubscribe(Enqueue);}catch{ /* provider may already be gone */ }
            try{state?.Unsubscribe(OnState);}catch{ /* provider may already be gone */ }
            state=null;
            subscribed=false;
            updates=null;
        }
        lock(incoming)incoming.Clear();
    }

    void Stop()
    {
        enabled=false;
        Wait("Snowcloak sharing is off.",0);
        if(registered)
        {
            try { if(unregister.HasFunction)unregister.InvokeFunc(name,token); } catch { }
            registered=false;
        }
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Stop();
    }
}
