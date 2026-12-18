using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
namespace SignalChat;

public sealed partial class Plugin : IDalamudPlugin {
    const string Cmd="/pso2chat";
    readonly IDalamudPluginInterface pi;
    readonly IFramework framework;
    readonly IObjectTable actors;
    readonly ICommandManager commands;
    readonly IChatGui chat;
    readonly ITextureProvider textures;
    readonly IPluginLog log;
    readonly SnowBridge snow;
    readonly string file, portrait;
    readonly Throttle throttle=new();
    readonly ConcurrentQueue<(string name,uint world,string line)> pending=new();
    readonly List<Card> feed=[];
    readonly Queue<Card> upcoming=new();
    readonly List<SymbolArt> shelf=[];
    readonly List<SymbolArt> recent=[];
    IEnumerable<SymbolArt> AllImages()=>shelf.Concat(recent);
    readonly HashSet<string> muted=new(StringComparer.Ordinal);
    readonly HashSet<string> favorites=new();
    readonly string[] providerIds=["LightlessSync","PlayerSync","MareSynchronos","Snowcloak"];
    readonly string[] providerStatus=["Waiting","Waiting","Waiting","Waiting"];
    readonly record struct Card(string Speaker, string Path, Message Item, bool Own);
    class Prefs {
        public List<string> Art {get;set;}=[];
        public List<string> Recent {get;set;}=[];
        public bool Remember {get;set;}=true;
        public List<string> Favorites {get;set;}=[];
        public bool Snow {get;set;}
        public bool Cues {get;set;}
        public bool Overlays {get;set;}=true;
        public float Scale {get;set;}=1;
        public float Duration {get;set;}=4.5f;
        public float Height {get;set;}=.19f;
        public bool Portrait {get;set;}
    }
    bool open,scroll,wasLogged,dirty,protect;
    int tab,mood=1;
    SymbolArt? selected;
    long nextStatus,saveAt,shownAt;
    string notice="Local preview is ready.",draft="",import="";
    Card? showing;

    Prefs prefs=new();
    public Plugin(IDalamudPluginInterface pi,IFramework framework,IObjectTable actors,ICommandManager commands,IChatGui chat,ITextureProvider textures,IPluginLog log) {
        this.pi=pi;this.framework=framework;this.actors=actors;this.commands=commands;
        this.chat=chat;this.textures=textures;this.log=log;
        var folder=pi.GetPluginConfigDirectory();
        file=Path.Combine(folder,"library.json");portrait=Path.Combine(folder,"portrait.png");
        WebPicture.Initialize(pi.AssemblyLocation.DirectoryName!);
        Load();
        snow=new(pi,FromSnow);
        commands.AddHandler(Cmd,new CommandInfo(OnCommand){HelpMessage="Open PSO2 Chat. Use /pso2chat preview, /pso2chat settings or /pso2chat clear."});
        pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenConfigUi+=Settings;pi.UiBuilder.OpenMainUi+=Open;
        framework.Update+=Tick;chat.ChatMessageUnhandled+=OnChat;
    }
    void Load(){
        if(!File.Exists(file))return;
        try{
            if(new FileInfo(file).Length>512000)throw new InvalidDataException();
            var p=JsonSerializer.Deserialize<Prefs>(File.ReadAllBytes(file))??throw new InvalidDataException();
            p.Scale=Math.Clamp(p.Scale,.65f,1.6f);p.Height=Math.Clamp(p.Height,.03f,.85f);p.Duration=Math.Clamp(p.Duration,2,9);
            foreach(string saved in p.Art.Take(96)){
                var pair=saved.Split('|',2);
                if(pair.Length!=2||ArtCode.Decode(pair[0]) is not {} art)throw new InvalidDataException();
                art.Name=SafeName(pair[1]);shelf.Add(art);
            }
            foreach(var key in p.Favorites.Take(96))if(key.Length==16 && shelf.Any(a=>a.Key==key))favorites.Add(key);
            if(p.Remember)foreach(var code in p.Recent.Take(24)){
                if(ArtCode.Decode(code) is {} a && !AllImages().Any(x=>x.Key==a.Key))recent.Add(a);
            }
            prefs=p;
        }catch(Exception e){
            protect=true;notice="Library unreadable. Saving paused to protect your file.";log.Warning(e,notice);
        }
    }
    static string SafeName(string? s){
        string n=Protocol.Clean(s).Replace("##","").Replace('|',' ');
        return n.Length is >0 and <=40?n:"Custom symbol";
    }
    void Changed(){dirty=true;saveAt=Environment.TickCount64+500;}
    void Save(){
        if(!dirty||protect)return;
        try{
            prefs.Recent=prefs.Remember?recent.Select(ArtCode.Encode).ToList():[];
            prefs.Art=shelf.Select(a=>ArtCode.Encode(a)+"|"+SafeName(a.Name)).ToList();
            prefs.Favorites=favorites.ToList();
            var tmp=file+".new";File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(prefs));
            File.Move(tmp,file,true);dirty=false;
        }catch(Exception e){notice="Could not save the library. Retrying later.";saveAt=Environment.TickCount64+15000;log.Warning(e,notice);}
    }
    void Open()=>open=true;
    void Settings(){open=true;tab=3;}
    void OnCommand(string _,string args){
        switch(args.Trim().ToLowerInvariant()){
            case "preview":Preview();break;
            case "settings":Settings();break;
            case "clear":Clear();notice="Session cleared.";break;
            default:open=!open;break;
        }
    }
    void Clear(){feed.Clear();pending.Clear();upcoming.Clear();showing=null;muted.Clear();draft="";selected=null;}
    // Read the original sender payload. An alias or display name alone cannot establish a match.
    void OnChat(IChatMessage m){
        bool mine=m.SourceKind==XivChatRelationKind.LocalPlayer || m.LogKind==XivChatType.TellOutgoing;
        if((!mine && !prefs.Cues) || m.IsHandled || pending.Count>=32 || m.LogKind is not
          (XivChatType.Party or XivChatType.CrossParty or XivChatType.TellIncoming or XivChatType.TellOutgoing or XivChatType.Say))return;
        if(m.OriginalMessage.ByteLength>768 || m.OriginalSender.ByteLength>512)return;
        try{
            var text=m.OriginalMessage.ExtractText();
            if(!text.StartsWith("[PSO2 ",StringComparison.Ordinal))return;
            if(mine){pending.Enqueue(("",0,text));return;}
            var from=SeString.Parse(m.OriginalSender.Data.Span).Payloads.OfType<PlayerPayload>().SingleOrDefault();
            if(from==null||from.World.RowId==0)return;
            pending.Enqueue((from.PlayerName,from.World.RowId,text));
        }catch(InvalidOperationException){}catch(Exception ex){log.Verbose(ex,"Ignored an unreadable chat cue.");}
    }
    List<nint>? Addresses(string id){
        try{
            var ipc=pi.GetIpcSubscriber<List<nint>>(id+".GetHandledAddresses");
            return ipc.HasFunction?ipc.InvokeFunc():null;
        }catch{return null;}
    }
    string? Receiver(IPlayerCharacter who){
        if(who.Address==0 || who.ObjectIndex==0)return null;
        if(prefs.Snow && snow.Ready && snow.Paired(who.ObjectIndex))return "Snowcloak";
        foreach(string id in providerIds)if(Addresses(id)?.Contains(who.Address)==true)
            return id=="MareSynchronos"?"Mare-compatible":id;
        return null;
    }
    void FromSnow(ushort index,string packet){
        if(!prefs.Snow || index==0 || index>=actors.Length || actors[index] is not IPlayerCharacter player || player.ObjectIndex!=index)return;
        if(muted.Contains(player.Name.TextValue))return;
        var item=Protocol.Unpack(packet,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out var id);
        if(item!=null)Receive(player,"Snowcloak",item,id);
    }
    void Receive(IPlayerCharacter who,string via,Message item,string nonce){
        var label=Protocol.Clean(who.Name.TextValue);
        if(label==""||muted.Contains(label)||!throttle.Allow(label+"@"+who.HomeWorld.RowId,nonce,Environment.TickCount64))return;
        Add(new(label,via,item,false));
    }
    void Tick(IFramework _){
        long now=Environment.TickCount64;
        if(dirty && now>=saveAt)Save();
        bool logged=actors.LocalPlayer!=null;
        snow.Tick(logged && prefs.Snow);
        if(!logged && wasLogged){Clear();if(!prefs.Remember)recent.Clear();}wasLogged=logged;
        if(!logged)return;
        if(open && tab==3 && now>=nextStatus){
            nextStatus=now+3500;
            for(int i=0;i<providerIds.Length;i++){
                var list=Addresses(providerIds[i]);
                providerStatus[i]=list==null?"Unavailable":$"Detected   /   {list.Count} handled objects";
            }
        }
        for(int i=0;i<6 && pending.TryDequeue(out var cue);i++){
            if(cue.world==0){
                if(Protocol.ReadCue(cue.line,AllImages()) is {} mine)Add(new(Speaker,"Your chat cue",mine,true));
                continue;
            }
            if(!prefs.Cues)continue;
            var player=actors.PlayerObjects.OfType<IPlayerCharacter>().FirstOrDefault(p=>
                p.ObjectIndex!=0 && p.HomeWorld.RowId==cue.world && p.Name.TextValue==cue.name);
            if(player!=null && Receiver(player) is {} via && Protocol.ReadCue(cue.line,AllImages()) is {} item)
                Receive(player,via+" · chat",item,Guid.NewGuid().ToString("N"));
        }
    }
    Message Compose()=>new(Protocol.Clean(draft),mood,selected);
    void Add(Card card){
        if(!card.Own && card.Item.Art is {} pic && !shelf.Any(a=>a.Key==pic.Key)){
            recent.RemoveAll(a=>a.Key==pic.Key);
            recent.Insert(0,pic);
            if(recent.Count>24)recent.RemoveAt(24);
            if(prefs.Remember)Changed();
        }
        if(feed.Count>=60)feed.RemoveAt(0);
        feed.Add(card);scroll=true;
        if(prefs.Overlays && (card.Item.Art!=null||card.Item.Mood>=0)){
            if(card.Own){showing=card;shownAt=Environment.TickCount64;}
            else if(upcoming.Count<3)upcoming.Enqueue(card);
        }
    }
    string Speaker=>actors.LocalPlayer?.Name.TextValue??"Preview";
    void Preview(){
        var m=Compose();
        if(m.Art==null&&m.Text==""){notice="Add text or a symbol first.";return;}
        Add(new(Speaker,"Local preview",m,true));notice="Previewed locally. Nothing sent.";
    }
    void Send(Message? post=null){
        var item=post??Compose();
        if(item.Art!=null && Encoding.UTF8.GetByteCount(item.Text)>255){notice="Shorten the caption to 255 UTF-8 bytes.";return;}
        if(item.Text==""&&item.Art==null){notice="Add text or a symbol first.";return;}
        if(!prefs.Snow||!snow.Ready||actors.LocalPlayer==null){notice="Snowcloak sharing is unavailable.";return;}
        if(!snow.Send(Protocol.Pack(item,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))){
            notice="No update sent. Check Snowcloak or wait a few seconds.";return;
        }
        Add(new(Speaker,"Snowcloak · shared",item,true));notice="Snowcloak accepted this update for eligible pairs.";
    }
    void CopyCue(Message? post=null){
        var m=post??Compose();
        if(m.Text==""&&m.Art==null){notice="Add text or a symbol first.";return;}
        string cue=Protocol.Cue(m);
        if(Encoding.UTF8.GetByteCount(cue)>430){notice="Shorten the line before copying.";return;}
        ImGui.SetClipboardText(cue);
        notice=m.Art!=null?"Copied. Friends need this picture saved or cached first.":"Copied. Paste into a party, tell or say message.";
    }
    public void Dispose(){
        chat.ChatMessageUnhandled-=OnChat;framework.Update-=Tick;
        pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Settings;pi.UiBuilder.OpenMainUi-=Open;
        commands.RemoveHandler(Cmd);snow.Dispose();Save();Clear();ClosePictures();
    }
}

