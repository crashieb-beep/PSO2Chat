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
    readonly PopupAudio popupAudio=new();
    readonly List<string> aliases=[];
    readonly LivePortraits live;
    readonly string file;
    readonly Throttle throttle=new();
    readonly ConcurrentQueue<(string name,uint world,string line,long audioSession)> pending=new();
    readonly List<Card> feed=[];
    readonly Marquee<Card> marquee=new(), symbols=new();
    readonly List<SymbolArt> shelf=[];
    readonly List<SymbolArt> recent=[];
    IEnumerable<SymbolArt> AllImages()=>shelf.Concat(recent);
    readonly HashSet<string> muted=new(StringComparer.Ordinal);
    readonly HashSet<string> favorites=new();
    readonly string[] providerIds=["LightlessSync","PlayerSync","MareSynchronos","Snowcloak"];
    readonly string[] providerStatus=["Waiting","Waiting","Waiting","Waiting"];
    readonly record struct Card(string Speaker, string Path, Message Item, bool Own, ulong ObjectId=0,uint World=0,ushort ActorIndex=0,string ChannelCueId="",SpeechChannel Scope=SpeechChannel.None);
    class Prefs {
        public List<string> Art {get;set;}=[];
        public List<string> Recent {get;set;}=[];
        public bool Remember {get;set;}=true;
        public List<string> Favorites {get;set;}=[];
        public bool Snow {get;set;}
        public bool Cues {get;set;}
        public bool ShowChatButton {get;set;}=true;
        public bool Overlays {get;set;}=true;
        public float Scale {get;set;}=1;
        public float Duration {get;set;}=4.5f;
        public float Height {get;set;}=.19f;
        public int Slots {get;set;}=8;
        public int PopupVolume {get;set;}=35;
        public bool PopupSounds {get;set;}=true;
        public ChatClips EnabledClips {get;set;}=ChatClips.All;
        public bool ReplaceNative {get;set;}=true;
        public bool SpeechBubbles {get;set;}=true;
        public SpeechChannel Speech {get;set;}=SpeechChannel.Default;
        public bool SymbolBubbles {get;set;}=true;
        public bool InlineArt {get;set;}
        public bool SymbolDock {get;set;}=true;
        public float SymbolGap {get;set;}=5f;
        public PortraitLighting Lighting {get;set;}=new();
        public bool Live {get;set;}
        public bool ShareCommands {get;set;}
    }
    bool open,scroll,wasLogged,dirty,protect;
    int tab,mood=0,angle=Protocol.DefaultAngle;
    bool useCut,combine;
    SymbolArt? selected;
    long nextStatus,saveAt;
    string notice="Local preview is ready.",draft="",import="";


    Prefs prefs=new();
    public Plugin(IDalamudPluginInterface pi,IFramework framework,IObjectTable actors,ICommandManager commands,IChatGui chat,ITextureProvider textures,IPluginLog log,IClientState client,ICondition condition,IDataManager data,IGameGui game,IAddonLifecycle events) {
        this.pi=pi;this.framework=framework;this.actors=actors;this.commands=commands;
        this.chat=chat;this.game=game;this.textures=textures;this.log=log;
        var folder=pi.GetPluginConfigDirectory();
        file=Path.Combine(folder,"library.json");live=new(this,textures,client,condition,data,actors,log);
        WebPicture.Initialize(pi.AssemblyLocation.DirectoryName!);
        Load();
        InitInlineArt();
        snow=new(pi,FromSnow);
        if(commands.AddHandler(Cmd,new CommandInfo(OnCommand){HelpMessage="Open PSO2 Chat. Use /pso2chat help for commands or /pso2chat preview ci2 1 to test locally."}))aliases.Add(Cmd);
        else log.Warning("Another plugin owns /pso2chat. Use the plugin settings button to open PSO2 Chat.");
        foreach(string alias in new[]{"/toge","/moya"}){
            var info=new CommandInfo(StyleCommand){AllowedInMacros=false,HelpMessage=alias=="/moya"?
                "PSO2 Chat • send a thought in your current FFXIV chat channel.":"PSO2 Chat • send emphasis in your current FFXIV chat channel."};
            if(!commands.Commands.ContainsKey(alias) && commands.AddHandler(alias,info))aliases.Add(alias);
        }
        for(int i=1;i<=9;i++){
            string alias="/ci"+i;
            if(commands.AddHandler(alias,new CommandInfo(CutCommand){HelpMessage=$"PSO2 Chat • {Protocol.Poses[i-1]}. Optional angle 1-5, then text. Local by default."}))aliases.Add(alias);
            else log.Warning("Cannot register {Alias}. Try /pso2chat {Command} instead.",alias,alias[1..]);
        }
        // Dalamud dispatches whole command names. Claim only available saved slots
        // and keep the help list compact. Dispose removes successful aliases only.
        if(!commands.Commands.ContainsKey("/sa") && commands.AddHandler("/sa",new CommandInfo(SymbolCommand){
            AllowedInMacros=false,HelpMessage="Post the selected picture or /sa 1 to pairs who receive your current chat cue."
        }))aliases.Add("/sa");
        for(int slot=1;slot<=ChatInput.SavedLimit;slot++){
            string alias=$"/sa{slot}";
            var info=new CommandInfo(SymbolCommand){
                AllowedInMacros=false,ShowInHelp=slot==1,
                HelpMessage=$"PSO2 Chat • /sa1 through /sa{ChatInput.SavedLimit} post to paired players who receive the current chat cue. Private test with /pso2chat preview sa1."
            };
            if(!commands.Commands.ContainsKey(alias) && commands.AddHandler(alias,info))aliases.Add(alias);
            else log.Warning("Shortcut {Alias} unavailable. Use /pso2chat sa {Number} instead.",alias,slot);
        }
        pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenConfigUi+=Settings;pi.UiBuilder.OpenMainUi+=Open;
        framework.Update+=Tick;chat.ChatMessageUnhandled+=OnChat;chat.ChatMessageHandled+=ObserveHandled;
        StartBubbles(events);
    }
    void Load(){
        if(!File.Exists(file))return;
        try{
            if(new FileInfo(file).Length>512000)throw new InvalidDataException();
            var p=JsonSerializer.Deserialize<Prefs>(File.ReadAllBytes(file))??throw new InvalidDataException();
            p.Speech&=SpeechChannel.All;
            p.PopupVolume=Math.Clamp(p.PopupVolume,0,100);
            p.Lighting=p.Lighting.Clamped();
            p.Scale=Math.Clamp(p.Scale,.65f,1.6f);p.Height=Math.Clamp(p.Height,.03f,.85f);p.Duration=Math.Clamp(p.Duration,2,9);
            foreach(string saved in p.Art.Take(ChatInput.SavedLimit)){
                var pair=saved.Split('|',2);
                if(pair.Length!=2||ArtCode.Decode(pair[0]) is not {} art)throw new InvalidDataException();
                art.Name=SafeName(pair[1]);shelf.Add(art);
            }
            foreach(var key in p.Favorites.Take(ChatInput.SavedLimit))if(key.Length==16 && shelf.Any(a=>a.Key==key))favorites.Add(key);
            if(p.Remember)foreach(var code in p.Recent.Take(24)){
                if(ArtCode.Decode(code) is {} a && !AllImages().Any(x=>x.Key==a.Key))recent.Add(a);
            }
            p.SymbolGap=Math.Clamp(p.SymbolGap,0,40);p.Slots=Math.Clamp(p.Slots,1,8);prefs=p;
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
        if(HandleChatCommand(args))return;
        if(args.TrimStart().StartsWith("ci",StringComparison.OrdinalIgnoreCase)){
            var words=args.Trim().Split(' ',2);
            CutCommand("/"+words[0],words.Length>1?words[1]:"");return;
        }
        switch(args.Trim().ToLowerInvariant()){
            case "preview":if(selected==null && !useCut && string.IsNullOrWhiteSpace(draft))RunPortraitCheck();else{Preview();CommandNote(notice);}break;
            case "settings":Settings();break;
            case "clear":Clear();notice="Session cleared.";break;
            default:open=!open;break;
        }
    }
    void Clear(){ClearChannelArt();receivedCutIns=drawnCutIns=0;localCheck=null;checkStatus="";waitingForRelay=null;relayKey="";ownSymbol=null;BeginSymbols();ClearInlineArt();ClearSpeech();feed.Clear();pending.Clear();marquee.Clear();symbols.Clear();muted.Clear();draft="";Pick(null);useCut=false;}
    List<nint>? Addresses(string id){
        try{
            var ipc=pi.GetIpcSubscriber<List<nint>>(id+".GetHandledAddresses");
            return ipc.HasFunction?ipc.InvokeFunc():null;
        }catch{return null;}
    }
    string? Receiver(IPlayerCharacter who){
        if(who.Address==0 || who.ObjectIndex==0)return null;
        if(prefs.Snow && snow.Ready && snow.Paired(who.ObjectIndex))return "Snowcloak";
        foreach(string id in providerIds)if(id!="Snowcloak" && Addresses(id)?.Contains(who.Address)==true)
            return id=="MareSynchronos"?"Mare-compatible":id;
        return null;
    }
    // False means the verified slot has not yet finished loading. The bridge
    // only retries briefly and verifies the same pair again before calling us.
    bool FromSnow(ushort index,string packet){
        if(!prefs.Snow || index==0 || index>=400 || index>=actors.Length)return true;
        if(actors[index] is not IPlayerCharacter player || !player.IsValid() || player.ObjectIndex!=index ||
            player.GameObjectId is 0 or 0xE0000000 || player.HomeWorld.RowId==0 ||
            string.IsNullOrWhiteSpace(player.Name.TextValue))return false;
        if(muted.Contains(player.Name.TextValue))return true;
        if(channelInbox.Accept(player.Name.TextValue,player.HomeWorld.RowId,player.GameObjectId,packet,true,Environment.TickCount64))return true;
        var item=Protocol.Unpack(packet,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out var id);
        if(item!=null)Receive(player,"Snowcloak",item,id);
        return true;
    }
    void Receive(IPlayerCharacter who,string via,Message item,string nonce,long? audioSession=null,SpeechChannel scope=SpeechChannel.None){
        bool scoped=scope!=SpeechChannel.None;
        var label=Protocol.Clean(who.Name.TextValue);
        if(label==""||muted.Contains(label)||!throttle.Allow(label+"@"+who.HomeWorld.RowId,nonce.ToUpperInvariant(),Environment.TickCount64,scoped || via=="Snowcloak" && item.Mood>=0 && item.Art==null))return;
        Add(new(label,via,item,false,who.GameObjectId,who.HomeWorld.RowId,who.ObjectIndex,scoped?nonce:"",scope),audioSession);
    }
    IPlayerCharacter? PortraitPlayer(Card card){
        var key=new SpeakerKey(card.ObjectId,card.World,card.Speaker);
        if(!key.IsValid)return null;
        bool Same(IPlayerCharacter? who)=>who!=null && who.Address!=0 && who.IsValid() &&
            PortraitMatch.Identity(key,card.Own,who.ObjectIndex,who.GameObjectId,who.HomeWorld.RowId,who.Name.TextValue);
        var current=card.Own?actors.LocalPlayer:
            card.ActorIndex is >0 and <400 && card.ActorIndex<actors.Length?actors[card.ActorIndex] as IPlayerCharacter:null;
        if(Same(current))return current;
        if(card.Own)return null;
        var other=actors.SearchById(card.ObjectId) as IPlayerCharacter;
        return Same(other)?other:null;
    }
    int receivedCutIns,drawnCutIns;
    string IncomingReport=>$"Incoming cut-ins • {receivedCutIns} received, {drawnCutIns} drawn (including private replays). "+
        (!prefs.Live || !prefs.Overlays?"Enable live previews and pop-ups.":live.RemoteStatus);

    void Replay(Card card){
        if(card.Own || card.Item.Mood<0 || muted.Contains(card.Speaker)){notice="No eligible cut-in.";return;}
        if(!prefs.Live || !prefs.Overlays){notice="Enable live previews and pop-ups.";return;}
        var who=PortraitPlayer(card);
        if(who==null || (card.Path=="Snowcloak"? !prefs.Snow || !snow.Paired(who.ObjectIndex) : Receiver(who)==null)){
            notice="The original speaker must be nearby and synced.";return;
        }
        // Reuse the portrait queue only. Never republish, cache an image, print
        // another feed line or replay the original speech or sound.
        var post=card with {Item=card.Item with {Art=null},ActorIndex=who.ObjectIndex};
        marquee.Add(post,Environment.TickCount64,prefs.Slots,(long)(prefs.Duration*1000),true,false,
            new SpeakerKey(card.ObjectId,card.World,card.Speaker));
        notice="Replaying the portrait on this PC. Nothing sent.";
    }
    void Tick(IFramework _){
        // Only the framework thread reads Dalamud's window handle.
        popupAudio.UpdateWindow(pi.UiBuilder.WindowHandlePtr);
        long now=Environment.TickCount64;
        if(dirty && now>=saveAt)Save();
        bool logged=actors.LocalPlayer!=null;
        TickSpeech(now,logged);
        marquee.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        symbols.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        live.Update(prefs.Live && logged && prefs.Overlays && !game.GameUiHidden,marquee,now,prefs.Lighting);
        ObserveCheck(now,logged);
        snow.Tick(logged && prefs.Snow);
        TickRelay(now);
        if(logged)TickChannelArt(now);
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
                if(Protocol.ReadCue(cue.line,AllImages()) is {} mine)Add(new(Speaker,"Your chat cue",mine,true),cue.audioSession);
                continue;
            }
            if(!prefs.Cues)continue;
            var player=actors.PlayerObjects.OfType<IPlayerCharacter>().FirstOrDefault(p=>
                p.ObjectIndex is >0 and <400 && p.IsValid() && p.IsTargetable && p.HomeWorld.RowId==cue.world && p.Name.TextValue==cue.name);
            if(player!=null && Receiver(player) is {} via && Protocol.ReadCue(cue.line,AllImages()) is {} item)
                Receive(player,via+" · chat",item,Guid.NewGuid().ToString("N"),cue.audioSession);
        }
    }
    void Pick(SymbolArt? picture){selected=picture;combine=false;if(picture!=null)useCut=false;}
    Message Compose(){
        bool cut=selected==null?useCut:combine;
        return new(draft.Length>Protocol.MaxText?draft:Protocol.Clean(draft),cut?mood:-1,selected,Angle:cut?angle:Protocol.DefaultAngle);
    }
    bool Ready(Message m){
        if(m.Text.Length>Protocol.MaxText){notice="Keep the message within 150 characters. Nothing sent.";return false;}
        if(m.Mood>=0 && !prefs.Live){notice="Turn on live cut-ins under Sharing & display first.";open=true;tab=3;return false;}
        if(m.Mood<0 && m.Text==""&&m.Art==null){notice="Add text, a picture or a cut-in.";return false;}
        return true;
    }
    void PopupSound(int sound,bool preview=false,long? received=null){
        if(prefs.PopupSounds && (prefs.Overlays || preview) && prefs.PopupVolume>0 &&
           !game.GameUiHidden && PopupAudio.Enabled(sound,prefs.EnabledClips))
            popupAudio.Play(sound,prefs.PopupVolume,preview,received);
    }
    void CutCommand(string cmd,string args){
        if(!Protocol.Command(cmd,args,out var item)){
            notice="Use /ci1 to /ci9, an optional angle 1-5 and up to 150 characters.";CommandNote(notice);return;
        }
        if(!Ready(item)){CommandNote(notice);return;}
        if(!prefs.Overlays){CommandNote("Enable pop-ups in /pso2chat settings before using /ci. Nothing sent.");return;}
        if(actors.LocalPlayer==null){CommandNote("Log in to use cut-ins. Nothing sent.");return;}
        if(prefs.ShareCommands && prefs.Snow){
            if(!Send(item)){
                CommandNote(notice+" Showing locally.");
                Add(new(Speaker,"Local preview",item,true));
            }
        }
        else {
            Add(new(Speaker,"Local preview",item,true));
            CommandNote($"Local cut-in only. With Snowcloak enabled, /pso2chat share ci{item.Mood+1} {item.Angle} shares with eligible pairs.");
        }
    }
    void Add(Card card,long? received=null){
        long audioSession=received??popupAudio.Capture();
        if(card.Own && actors.LocalPlayer is {} me)card=card with {ObjectId=me.GameObjectId,World=me.HomeWorld.RowId};
        if(!card.Own && card.Item.Art is {} pic && !shelf.Any(a=>a.Key==pic.Key)){
            recent.RemoveAll(a=>a.Key==pic.Key);
            recent.Insert(0,pic);
            if(recent.Count>24)recent.RemoveAt(24);
            if(prefs.Remember)Changed();
        }
        if(feed.Count>=60)feed.RemoveAt(0);
        feed.Add(card);scroll=true;
        PostInlineArt(card);
        var speaker=new SpeakerKey(card.ObjectId,card.World,card.Speaker);
        bool portrait=prefs.Live && card.Item.Mood>=0 && speaker.IsValid;
        if(!card.Own && card.Item.Mood>=0)receivedCutIns++;
        // Keep speech available for both sides, even with a cut-in.
        if((EnabledSpeech&SpeechChannel.Plugin)!=0 && card.Item.Text.Length!=0 &&
           (card.Scope==SpeechChannel.None || (EnabledSpeech&card.Scope)!=0)){
            var from=new SpeechSource(card.Speaker,card.World,card.Own);
            speech.Add(new(from,card.Item.Text,SpeechChannel.Plugin,"PSO2",Environment.TickCount64,AudioSession:audioSession),
                       prefs.Slots,prefs.Duration,card.ObjectId);
        }else if(card.Item.Art!=null && (prefs.SymbolBubbles || prefs.SymbolDock || prefs.InlineArt)){
            PopupSound(3,received:audioSession);
        }else if(portrait){
            PopupSound(4,received:audioSession);
        }
        // The local picture can appear immediately even with a full portrait queue.
        if(prefs.Overlays && card.Own && card.Item.Art!=null)
            ownSymbol=new(card,Environment.TickCount64,(long)(prefs.Duration*1000));
        if(prefs.Overlays && ((!card.Own && card.Item.Art!=null) || portrait))
            (portrait?marquee:symbols).Add(card,Environment.TickCount64,prefs.Slots,(long)(prefs.Duration*1000),
                waitForPortrait:portrait,hasSymbol:card.Item.Art!=null,speaker:speaker);
    }
    string Speaker=>actors.LocalPlayer?.Name.TextValue??"Preview";
    void Preview(){
        var m=Compose();
        if(!Ready(m))return;
        if(!prefs.Overlays && (m.Mood>=0 || m.Art!=null)){
            notice="Enable pop-ups under Sharing & display to see a preview.";return;
        }
        if(m.Mood>=0){RunPortraitCheck(m);return;}
        Add(new(Speaker,"Local preview",m,true));
        notice="Previewed locally. Nothing sent.";
    }
    bool Send(Message? post=null){
        var item=post??Compose();
        if(item.Art!=null && Encoding.UTF8.GetByteCount(item.Text)>255){notice="Shorten the caption to 255 UTF-8 bytes.";return false;}
        if(!Ready(item))return false;
        if(!prefs.Snow||!snow.Ready||actors.LocalPlayer==null){notice="Snowcloak sharing is unavailable.";return false;}
        if(snow.CooldownMs is >0 and var wait){
            notice=$"Wait {Math.Ceiling(wait/1000d):0} s before sharing again. Nothing sent.";return false;
        }
        if(!snow.Send(Protocol.Pack(item,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))){
            notice="No update sent. Check Snowcloak or wait a few seconds.";return false;
        }
        if(post==null)combine=false;
        Add(new(Speaker,"Snowcloak · shared",item,true));notice="Snowcloak accepted this update for eligible pairs.";
        return true;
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
        StopBubbles();
        chat.ChatMessageHandled-=ObserveHandled;chat.ChatMessageUnhandled-=OnChat;framework.Update-=Tick;
        pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenConfigUi-=Settings;pi.UiBuilder.OpenMainUi-=Open;
        foreach(var alias in aliases)commands.RemoveHandler(alias);
        popupAudio.Dispose();relay.Dispose();live.Dispose();
        DisposeInlineArt();snow.Dispose();Save();Clear();ClosePictures();
    }
}
