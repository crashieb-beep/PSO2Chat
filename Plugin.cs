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
    readonly IGameGui game;
    readonly ITextureProvider textures;
    readonly IPluginLog log;
    readonly SnowBridge snow;
    readonly List<string> aliases=[];
    readonly LivePortraits live;
    readonly string file;
    readonly Throttle throttle=new();
    readonly ConcurrentQueue<(string name,uint world,string line)> pending=new();
    readonly List<Card> feed=[];
    readonly Marquee<Card> marquee=new();
    readonly List<SymbolArt> shelf=[];
    readonly List<SymbolArt> recent=[];
    IEnumerable<SymbolArt> AllImages()=>shelf.Concat(recent);
    readonly HashSet<string> muted=new(StringComparer.Ordinal);
    readonly HashSet<string> favorites=new();
    readonly string[] providerIds=["LightlessSync","PlayerSync","MareSynchronos","Snowcloak"];
    readonly string[] providerStatus=["Waiting","Waiting","Waiting","Waiting"];
    readonly record struct Card(string Speaker, string Path, Message Item, bool Own, ulong ObjectId=0,uint World=0);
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
        public int Slots {get;set;}=8;
        public bool SymbolBubbles {get;set;}=true;
        public bool SymbolDock {get;set;}=true;
        public float SymbolHeight {get;set;}=2.1f;
        public bool Live {get;set;}
        public bool ShareCommands {get;set;}
    }
    bool open,scroll,wasLogged,dirty,protect;
    int tab,mood=0,angle=1;
    bool useCut,combine;
    SymbolArt? selected;
    long nextStatus,saveAt;
    string notice="Local preview is ready.",draft="",import="";


    Prefs prefs=new();
    public Plugin(IDalamudPluginInterface pi,IFramework framework,IObjectTable actors,ICommandManager commands,IChatGui chat,ITextureProvider textures,IPluginLog log,IClientState client,ICondition condition,IDataManager data,IGameGui game) {
        this.pi=pi;this.framework=framework;this.actors=actors;this.commands=commands;
        this.chat=chat;this.game=game;this.textures=textures;this.log=log;
        var folder=pi.GetPluginConfigDirectory();
        file=Path.Combine(folder,"library.json");live=new(textures,client,condition,data,actors,log);
        WebPicture.Initialize(pi.AssemblyLocation.DirectoryName!);
        Load();
        snow=new(pi,FromSnow);
        commands.AddHandler(Cmd,new CommandInfo(OnCommand){HelpMessage="Open PSO2 Chat. Use /pso2chat preview, /pso2chat settings or /pso2chat clear."});
        for(int i=1;i<=9;i++){
            string alias="/ci"+i;
            if(commands.AddHandler(alias,new CommandInfo(CutCommand){HelpMessage=$"PSO2 Chat • {Protocol.Poses[i-1]}. Optional angle 1-5, then text. Local by default."}))aliases.Add(alias);
        }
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
            p.SymbolHeight=Math.Clamp(p.SymbolHeight,.3f,5);p.Slots=Math.Clamp(p.Slots,1,8);prefs=p;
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
        if(args.TrimStart().StartsWith("ci",StringComparison.OrdinalIgnoreCase)){
            var words=args.Trim().Split(' ',2);
            CutCommand("/"+words[0],words.Length>1?words[1]:"");return;
        }
        switch(args.Trim().ToLowerInvariant()){
            case "preview":Preview();break;
            case "settings":Settings();break;
            case "clear":Clear();notice="Session cleared.";break;
            default:open=!open;break;
        }
    }
    void Clear(){BeginSymbols();feed.Clear();pending.Clear();marquee.Clear();muted.Clear();draft="";Pick(null);useCut=false;}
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
        Add(new(label,via,item,false,who.GameObjectId,who.HomeWorld.RowId));
    }
    void Tick(IFramework _){
        long now=Environment.TickCount64;
        if(dirty && now>=saveAt)Save();
        bool logged=actors.LocalPlayer!=null;
        marquee.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        live.Update(prefs.Live && logged && prefs.Overlays && !game.GameUiHidden,marquee,now);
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
    void Pick(SymbolArt? picture){selected=picture;combine=false;if(picture!=null)useCut=false;}
    Message Compose(){
        bool cut=selected==null?useCut:combine;
        return new(Protocol.Clean(draft),cut?mood:-1,selected,Angle:cut?angle:1);
    }
    bool Ready(Message m){
        if(m.Mood>=0 && !prefs.Live){notice="Turn on live cut-ins under Sharing & display first.";open=true;tab=3;return false;}
        if(m.Mood<0 && m.Text==""&&m.Art==null){notice="Add text, a picture or a cut-in.";return false;}
        return true;
    }
    void CutCommand(string cmd,string args){
        if(!Protocol.Command(cmd,args,out var item)){
            notice="Use /ci1 to /ci9, optionally followed by angle 1-5 and text.";open=true;tab=0;return;
        }
        if(!Ready(item))return;
        if(prefs.ShareCommands && prefs.Snow)Send(item);
        else Add(new(Speaker,"Local preview",item,true));
    }
    void Add(Card card){
        if(card.Own && actors.LocalPlayer is {} me)card=card with {ObjectId=me.GameObjectId,World=me.HomeWorld.RowId};
        if(!card.Own && card.Item.Art is {} pic && !shelf.Any(a=>a.Key==pic.Key)){
            recent.RemoveAll(a=>a.Key==pic.Key);
            recent.Insert(0,pic);
            if(recent.Count>24)recent.RemoveAt(24);
            if(prefs.Remember)Changed();
        }
        if(feed.Count>=60)feed.RemoveAt(0);
        feed.Add(card);scroll=true;
        if(prefs.Overlays && (card.Item.Art!=null||prefs.Live && card.Item.Mood>=0))
            marquee.Add(card,Environment.TickCount64,prefs.Slots,(long)(prefs.Duration*1000));
    }
    string Speaker=>actors.LocalPlayer?.Name.TextValue??"Preview";
    void Preview(){
        var m=Compose();
        if(!Ready(m))return;
        Add(new(Speaker,"Local preview",m,true));notice="Previewed locally. Nothing sent.";
    }
    void Send(Message? post=null){
        var item=post??Compose();
        if(item.Art!=null && Encoding.UTF8.GetByteCount(item.Text)>255){notice="Shorten the caption to 255 UTF-8 bytes.";return;}
        if(!Ready(item))return;
        if(!prefs.Snow||!snow.Ready||actors.LocalPlayer==null){notice="Snowcloak sharing is unavailable.";return;}
        if(!snow.Send(Protocol.Pack(item,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))){
            notice="No update sent. Check Snowcloak or wait a few seconds.";return;
        }
        if(post==null)combine=false;
        Add(new(Speaker,"Snowcloak · shared",item,true));notice="Snowcloak accepted this update for eligible pairs.";
    }
    void CopyCue(Message? post=null){
        var m=post??Compose();
        if(!Ready(m))return;
        string cue=Protocol.Cue(m);
        if(Encoding.UTF8.GetByteCount(cue)>430){notice="Shorten the line before copying.";return;}
        ImGui.SetClipboardText(cue);if(post==null)combine=false;
        notice=m.Art!=null?"Copied. Friends need this picture saved or cached first.":"Copied. Paste into a party, tell or say message.";
    }
    public void Dispose(){
        chat.ChatMessageUnhandled-=OnChat;framework.Update-=Tick;
        pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Settings;pi.UiBuilder.OpenMainUi-=Open;
        foreach(var alias in aliases)commands.RemoveHandler(alias);
        live.Dispose();
        commands.RemoveHandler(Cmd);snow.Dispose();Save();Clear();ClosePictures();
    }
}
