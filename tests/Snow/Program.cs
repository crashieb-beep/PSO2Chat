using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

// Only the IPC surface that SnowBridge consumes is implemented. No game or plugin assembly is loaded.

namespace Dalamud.Plugin.Ipc
{
    public class ICallGateSubscriber<A>
    {
        public bool HasFunction=>SnowChecks.Available;
        public string Label="";
        public A InvokeFunc()=>(A)SnowChecks.Call(Label);
    }
    public class ICallGateSubscriber<A,B>
    {
        public string Label="";
        public void Subscribe(Action<A> handler){
            if(Label!="Snowcloak.V1.Plugin.pso2chat."+SnowChecks.Token+".ExtensionRemoteDataStateChanged")throw new Exception("Unexpected state name");
            SnowChecks.State=(Action<string>)(object)handler;
        }
        public void Unsubscribe(Action<A> handler){SnowChecks.State=null;}
    }
    public class ICallGateSubscriber<A,B,C>
    {
        public bool HasFunction=>SnowChecks.Available;
        public string Label="";
        public C InvokeFunc(A a,B b)=>(C)SnowChecks.Call(Label,a!,b!);
    }
    public class ICallGateSubscriber<A,B,C,D>
    {
        public bool HasFunction=>SnowChecks.Available;
        public string Label="";
        public D InvokeFunc(A a,B b,C c)=>(D)SnowChecks.Call(Label,a!,b!,c!);
        public void Subscribe(Action<A,B,C> handler)
        {
            if(Label!="Snowcloak.V1.Plugin.pso2chat."+SnowChecks.Token+".ExtensionDataApplied")throw new Exception("Invalid event key");
            SnowChecks.Callback=(Action<string,ushort,string>)(object)handler;
        }
        public void Unsubscribe(Action<A,B,C> handler){SnowChecks.Callback=null;}
    }
}
namespace Dalamud.Plugin
{
    public class IDalamudPluginInterface
    {
        public string InternalName=>"PSO2Chat";
        public ICallGateSubscriber<A> GetIpcSubscriber<A>(string label)=>new(){Label=label};
        public ICallGateSubscriber<A,B> GetIpcSubscriber<A,B>(string label)=>new(){Label=label};
        public ICallGateSubscriber<A,B,C> GetIpcSubscriber<A,B,C>(string label)=>new(){Label=label};
        public ICallGateSubscriber<A,B,C,D> GetIpcSubscriber<A,B,C,D>(string label)=>new(){Label=label};
    }
}
public static class SnowChecks
{
    public static bool Available=false, Paused=false, Full=false, Invalid=false;
    static int publications, registered, unregistered;
    static bool connected=true, visible=true, online=true;
    static int major=1;
    public static string Token="";
    public static Action<string,ushort,string>? Callback;
    public static Action<string>? State;
    static bool loading;
    public static object Call(string label,params object[] args)
    {
        if (args.Length>1 && label!="Snowcloak.V1.Ext.Register" && ((string)args[0]!="PSO2Chat" || (string)args[1]!=Token))
            throw new Exception("Incorrect identity or registration token");
        switch(label)
        {
            case "Snowcloak.V1.ApiVersion": return (major,4);
            case "Snowcloak.V1.GetConnectionState": return connected ? 2 : 0;
            case "Snowcloak.V1.Ext.Unregister": unregistered++;return true;
            case "Snowcloak.V1.Ext.Register":
                if((int)args[2]!=49||(string)args[0]!="PSO2Chat")throw new Exception("Invalid permission set");
                Token=(string)args[1];registered++;
                if(!Guid.TryParseExact(Token,"N",out _))throw new Exception("Not a token");
                goto case "Snowcloak.V1.Ext.GetGrant";
            case "Snowcloak.V1.Ext.GetGrant":
                if(Invalid)return "broken";
                return "{\"accepted\":true,\"pluginKey\":\"pso2chat\",\"maxBytesPerPlugin\":4096,\"minPushIntervalMs\":2000,\"grantedPermissions\":"+(Full?"49":"1")+"}";
            case "Snowcloak.V1.ResolvePair":
                if(loading)return "null";
                return "{\"uid\":\"mock\",\"objectIndex\":42,\"isOnline\":"+(online?"true":"false")+",\"isVisible\":"+(visible?"true":"false")+",\"isPaused\":"+(Paused?"true":"false")+"}";
            case "Snowcloak.V1.Ext.SetLocalData":
                publications++;return true;
        }
        throw new Exception("Invalid endpoint");
    }
    public static void Main()
    {
        int delivered=0, checks=0;
        bool waitForActor=false;
        var bridge=new SignalChat.SnowBridge(new IDalamudPluginInterface(), (i,p)=> {
            if(waitForActor)return false;
            if(i==42&&p=="ok")delivered++;else delivered+=100;
            return true;
        });
        void Check(bool ok,string why) {checks++; if(!ok)throw new Exception(why+" : "+bridge.Status);}
        void ForceNextCheck()=>typeof(SignalChat.SnowBridge).GetField("nextCheck",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(bridge,0L);
        bridge.Tick(false);Check(registered==0&&!bridge.Ready,"disabled");
        bridge.Tick(true);Check(registered==0&&!bridge.Ready,"missing");
        Available=true; major=2; ForceNextCheck();bridge.Tick(true);
        Check(registered==0&&!bridge.Ready,"unsupported version");
        major=1;ForceNextCheck();bridge.Tick(true);
        Check(registered==1&&!bridge.Ready&&!bridge.Send("no"),"pending");
        Full=true;ForceNextCheck();bridge.Tick(true);Check(registered==1&&bridge.Ready&&Callback!=null,"approved");
        Check(bridge.Paired(42)&&!bridge.Paired(13)&&!bridge.Paired(0),"pair match");
        visible=false;Check(!bridge.Paired(42),"out of range");visible=true;
        online=false;Check(!bridge.Paired(42),"offline");online=true;
        Callback!("wrong",42,"bad");Callback("mock",0,"bad");Callback("mock",41,"bad");Callback("mock",42,"ok");Check(delivered==0,"worker isolated");
        bridge.Tick(true);Check(delivered==1,"accepted only matching callback");
        Paused=true;Callback("mock",42,"bad");bridge.Tick(true);Check(delivered==1&&!bridge.Paired(42),"pause");Paused=false;
        Check(!bridge.Send(new string('\u00e9',2500))&&publications==0,"no automatic sends or oversized payload");
        Check(bridge.Send("hello")&&!bridge.Send("second")&&publications==1,"rate limit");
        Invalid=true;ForceNextCheck();bridge.Tick(true);Check(!bridge.Ready&&Callback==null,"malformed grant");Invalid=false;
        ForceNextCheck();bridge.Tick(true);Check(bridge.Ready&&Callback!=null,"reconnect");
        connected=false;ForceNextCheck();bridge.Tick(true);
        Check(!bridge.Ready&&Callback==null,"disconnect");
        connected=true;ForceNextCheck();bridge.Tick(true);Check(bridge.Ready&&Callback!=null,"back online");
        Full=false;ForceNextCheck();bridge.Tick(true);Check(!bridge.Ready&&Callback==null,"permission revoked");
        Full=true;ForceNextCheck();bridge.Tick(true);Check(bridge.Ready&&Callback!=null&&registered==1,"permission restored");
        Callback!("mock",42,"bad");bridge.Tick(false);Check(!bridge.Ready&&unregistered==1&&Callback==null,"opt out");
        bridge.Tick(true);bridge.Dispose();bridge.Dispose();Check(!bridge.Ready&&unregistered==2&&Callback==null&&publications==1,"dispose");
        Check(delivered==1 && State==null,"pending callback dropped at opt out");
        bridge=new SignalChat.SnowBridge(new IDalamudPluginInterface(),(i,p)=>{
            if(waitForActor)return false;
            if(i==42&&p=="ok")delivered++;else delivered+=100;
            return true;
        });
        bridge.Tick(true);
        string Valid(int availability=1,string who="mock")=>System.Text.Json.JsonSerializer.Serialize(new {availability,uid=who,objectIndex=42,data="ok"});
        Check(State!=null && Callback!=null,"both receive events");
        State!("bad");State("{}");State(Valid(4));State(Valid(1,"other"));bridge.Tick(true);
        Check(delivered==1,"reject malformed state, out of range and UID mismatch");
        State(Valid());Callback!("mock",42,"ok");bridge.Tick(true);
        Check(delivered==2,"applied and state callbacks coalesce");
        State(Valid());bridge.Tick(true);Check(delivered==3,"state alone");
        loading=true;Callback("mock",42,"ok");bridge.Tick(true);
        Check(delivered==3,"missing pair waits");
        loading=false;System.Threading.Thread.Sleep(150);bridge.Tick(true);
        Check(delivered==4,"recovered pair");
        waitForActor=true;Callback("mock",42,"ok");bridge.Tick(true);
        waitForActor=false;System.Threading.Thread.Sleep(150);bridge.Tick(true);
        Check(delivered==5,"recovered actor");
        loading=true;Callback("mock",42,"bad");bridge.Tick(true);
        loading=false;Paused=true;System.Threading.Thread.Sleep(150);bridge.Tick(true);
        Paused=false;System.Threading.Thread.Sleep(150);bridge.Tick(true);
        Check(delivered==5,"redraw cannot bypass pause");
        bridge.Dispose();Check(Callback==null && State==null,"unhook both events");
        Console.WriteLine($"{checks} synthetic IPC assertions passed");
    }
}
