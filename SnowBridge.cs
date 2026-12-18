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
    readonly Action<ushort,string> receive;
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
    readonly Queue<(string Uid,ushort Index,string Data,long Received)> incoming=new();
    bool subscribed,registered,enabled,disposed;
    volatile bool accepting;
    long nextCheck, nextSend;
    int limit=MaxBytes, interval=2500;
    public bool Ready { get; private set; }
    public string Status { get; private set; }="Snowcloak sharing is off.";

    public SnowBridge(IDalamudPluginInterface pi,Action<ushort,string> receive)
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
        for(int i=0;i<12;i++)
        {
            (string Uid,ushort Index,string Data,long Received) item;
            lock(incoming) if(!incoming.TryDequeue(out item))break;
            if(now-item.Received>5000 || !Matches(item.Index,item.Uid))continue;
            try { receive(item.Index,item.Data); }
            catch { Status="Skipped an unreadable cut-in."; }
            if(!Ready)break;
        }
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
            // Match the per-speaker receive throttle. Faster posts can vanish on peers.
            interval=Math.Max(2500,min);
        if(!subscribed)
        {
            updates=pi.GetIpcSubscriber<string,ushort,string,object>(Prefix+"Plugin."+key+"."+token+".ExtensionDataApplied");
            updates.Subscribe(Enqueue);
            subscribed=true;
        }
        accepting=true;
        Ready=true;
        Status="Snowcloak ready. Shares with eligible pairs.";
    }

    static bool True(JsonElement obj,string property)
        => obj.ValueKind==JsonValueKind.Object && obj.TryGetProperty(property,out var e) && e.ValueKind==JsonValueKind.True;

    // A callback can run on a worker. It must not touch game objects or invoke caller code.
    void Enqueue(string uid,ushort index,string payload)
    {
        if(!accepting || index is 0 or ushort.MaxValue || string.IsNullOrWhiteSpace(uid) || uid.Length>128 ||
           string.IsNullOrEmpty(payload) || payload.Length>MaxBytes || Encoding.UTF8.GetByteCount(payload)>MaxBytes)return;
        lock(incoming)
        {
            if(!accepting || incoming.Count>=48)return;
            incoming.Enqueue((uid,index,payload,Environment.TickCount64));
        }
    }

    public bool Paired(ushort index) => Matches(index,null);
    bool Matches(ushort index,string? eventUid)
    {
        if(!Ready || disposed || index is 0 or ushort.MaxValue)return false;
        try
        {
            string json=resolve.InvokeFunc(name,token,index);
            if(string.IsNullOrWhiteSpace(json))return false;
            using var doc=JsonDocument.Parse(json);
            var pair=doc.RootElement;
            if(!True(pair,"isVisible") || !True(pair,"isOnline") ||
               !pair.TryGetProperty("isPaused",out var paused) || paused.ValueKind!=JsonValueKind.False ||
               !pair.TryGetProperty("objectIndex",out var id) || !id.TryGetUInt16(out var current) || current!=index)return false;
            string? uid=pair.GetProperty("uid").GetString();
            return !string.IsNullOrEmpty(uid) && (eventUid==null || string.Equals(eventUid,uid,StringComparison.Ordinal));
        }
        catch {return false;}
    }

    public bool Send(string payload)
    {
        if(!Ready || disposed || string.IsNullOrEmpty(payload))return false;
        long now=Environment.TickCount64;
        if(now<nextSend){Status="Wait a moment before the next cut-in.";return false;}
        if(payload.Length>limit || Encoding.UTF8.GetByteCount(payload)>limit)
        {Status="Cut-in exceeds Snowcloak's data limit.";return false;}
        try
        {
            if(connection.InvokeFunc()!=2 || !publish.InvokeFunc(name,token,payload))
            {
                Wait("Snowcloak did not accept the cut-in.",now+2000);
                return false;
            }
            nextSend=now+interval;
            Status="Snowcloak accepted the cut-in.";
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
