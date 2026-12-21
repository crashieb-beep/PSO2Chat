using System.Collections.Concurrent;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
namespace SignalChat;

public sealed partial class Plugin {
    readonly ChannelInbox channelInbox=new();
    readonly ConcurrentQueue<(string Name,uint World,bool Own,string Label,string Cue,long At,long Audio)> chatArt=new();
    sealed record ChannelPost(Message Item,string Cue,long At,string Name,uint World,bool Snow,RelayPlayer[] Relay);
    ChannelPost? posting;

    static SpeechChannel ArtScope(string label)=>label switch {
        "PARTY" or "ALLIANCE" or "TEAM"=>SpeechChannel.Group,"FC"=>SpeechChannel.Company,
        "TELL"=>SpeechChannel.Tell,"NOVICE"=>SpeechChannel.Network,
        "SAY" or "SHOUT" or "YELL"=>SpeechChannel.Nearby,_=>SpeechChannel.Linkshell
    };

    void ClearChannelArt(){
        posting=null;channelInbox.Clear();chatArt.Clear();
    }

    // Only a direct command posts a fresh, caption-free marker. Wait for an actual
    // echo before publishing any sealed data. Never retry into a different channel.
    unsafe void PostChannelArt(Message item){
        try{
            if(!ChatButtonSupported || framework.IsFrameworkUnloading || !framework.IsInFrameworkUpdateThread ||
               actors.LocalPlayer is not {} self || self.HomeWorld.RowId==0){
                CommandNote("Log in and open game chat first. Nothing sent.");return;
            }
            var ui=UIModule.Instance();
            var shell=ui==null?null:ui->GetRaptureShellModule();
            if(shell==null || shell->MacroCurrentLine>=0){
                CommandNote("Use Symbol Art directly in chat when no macro is running. Nothing sent.");return;
            }
            if(posting!=null){CommandNote("Waiting for the previous Symbol Art chat line.");return;}
            int size=ChannelArt.PacketSize(item);
            if(size==0){CommandNote("Use a saved picture and a caption up to 255 UTF-8 bytes.");return;}
            bool viaSnow=prefs.Snow && snow.Ready;
            if(viaSnow && (snow.CooldownMs>0 || size>snow.PayloadLimit)){
                CommandNote(snow.CooldownMs>0?"Wait a few seconds before posting again. Nothing sent.":
                    "This picture exceeds your Snowcloak limit. Shorten the caption. Nothing sent.");return;
            }
            RelayPlayer[] audience=relay.CanSend && relayIdentity==new RelayPlayer(self.Name.TextValue,self.HomeWorld.RowId) &&
                relayRecipients.Count>0?VisibleRelayPlayers().Keys.Where(relayRecipients.Contains).ToArray():[];
            if(!viaSnow && audience.Length==0){
                CommandNote("No available pairs transport. Enable Snowcloak or connect a relay and select nearby pairs. Use /pso2chat preview sa1 for a private test.");return;
            }
            string cue=ChannelArt.NewCue();
            var message=new Utf8String(cue);
            try{
                posting=new(item,cue,Environment.TickCount64,self.Name.TextValue,self.HomeWorld.RowId,viaSnow,audience);
                ui->ProcessChatBoxEntry(&message,0,false);
            }finally{message.Dtor();}
        }catch(Exception){
            posting=null;CommandNote("Couldn't confirm the chat cue. No picture was sent.");
        }
    }

    void PublishChannel(ChannelPost post,string channel,long audio){
        try{
            string packet=ChannelArt.Seal(post.Item,post.Cue,post.Name,post.World,channel,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            bool sent=post.Snow && prefs.Snow && snow.Ready && snow.Send(packet);
            bool relayed=false;
            if(post.Relay.Length!=0 && relay.Ready && relayIdentity==new RelayPlayer(post.Name,post.World)){
                var visible=VisibleRelayPlayers();
                var audience=post.Relay.Where(p=>relayRecipients.Contains(p) && visible.ContainsKey(p)).ToArray();
                relayed=audience.Length>0 && relay.Send(packet,audience);
            }
            if(!sent && !relayed){CommandNote("The cue appeared but the sync was unavailable. Picture not sent.");return;}
            ChannelArt.CueId(post.Cue,out var marker);
            Add(new(Speaker,channel+" · paired",post.Item,true,ChannelCueId:marker,Scope:ArtScope(channel)),audio);
            notice="Symbol Art submitted for pairs in "+channel+". Delivery is unconfirmed.";
            if((post.Snow && !sent) || (post.Relay.Length!=0 && !relayed))
                CommandNote("Only "+(sent?"Snowcloak":"your relay")+" accepted the picture.");
        }catch(Exception){CommandNote("Couldn't confirm the picture. No automatic retry.");}
    }

    void TickChannelArt(long now){
        if(actors.LocalPlayer is not {} me){ClearChannelArt();return;}
        if(posting is {} p && (now-p.At>6000 || p.World!=me.HomeWorld.RowId || p.Name!=me.Name.TextValue)){
            posting=null;CommandNote("No matching FFXIV chat echo. Picture not sent.");
        }
        for(int i=0;i<16 && chatArt.TryDequeue(out var line);i++){
            if(now-line.At>Protocol.Life*1000)continue;
            if(line.Own){
                if(posting is {} post && post.Cue==line.Cue && line.At>=post.At){
                    posting=null;PublishChannel(post,line.Label,line.Audio);
                }
            }else if(!muted.Contains(line.Name))
                channelInbox.Observe(line.Name,line.World,line.Label,line.Cue,line.At,line.Audio);
        }
        foreach(var (k,e) in channelInbox.Drain(now,prefs.Snow && snow.Ready,relay.Ready)){
            if(muted.Contains(k.Name) || actors.SearchById(e.Actor) is not IPlayerCharacter who ||
               !who.IsValid() || who.ObjectIndex is 0 or >=400 || who.HomeWorld.RowId!=k.World ||
               who.Name.TextValue!=k.Name || who.GameObjectId!=e.Actor)continue;
            bool paired=e.Snow && snow.Paired(who.ObjectIndex);
            if(!paired && !(e.Relay && VisibleRelayPlayers().TryGetValue(new(k.Name,k.World),out var current)
                && current.GameObjectId==e.Actor))continue;
            var post=ChannelArt.Open(e.Packet,e.Cue,k.Name,k.World,e.Channel,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if(post!=null)Receive(who,paired?"Snowcloak":"Self-hosted relay",post,k.Id,e.Audio,ArtScope(e.Channel));
        }
    }
}
