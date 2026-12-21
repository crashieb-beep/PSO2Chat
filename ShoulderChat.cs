using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace SignalChat;

public sealed partial class Plugin {
    readonly ConcurrentQueue<Utterance> queuedSpeech=new();
    readonly SpeechFeed speech=new();
    sealed record SelfIdentity(string Name,uint World);
    sealed record LocalLine(Utterance Message);
    volatile SelfIdentity? localSpeaker;
    LocalLine? nextLocal;
    long nextSpeakerCheck;
    SpeechChannel EnabledSpeech=>prefs.Overlays && prefs.SpeechBubbles ? prefs.Speech : SpeechChannel.None;

    static (SpeechChannel Category,string Label) SpeechKind(XivChatType type)=>type switch {
        XivChatType.Say=>(SpeechChannel.Nearby,"SAY"),
        XivChatType.Yell=>(SpeechChannel.Nearby,"YELL"),
        XivChatType.Shout=>(SpeechChannel.Nearby,"SHOUT"),
        XivChatType.Party or XivChatType.CrossParty=>(SpeechChannel.Group,"PARTY"),
        XivChatType.Alliance=>(SpeechChannel.Group,"ALLIANCE"),
        XivChatType.PvPTeam=>(SpeechChannel.Group,"TEAM"),
        XivChatType.NoviceNetwork=>(SpeechChannel.Network,"NOVICE"),
        XivChatType.FreeCompany=>(SpeechChannel.Company,"FC"),
        XivChatType.TellIncoming or XivChatType.TellOutgoing=>(SpeechChannel.Tell,"TELL"),
        >=XivChatType.Ls1 and <=XivChatType.Ls8=>(SpeechChannel.Linkshell,$"LS{(int)type-(int)XivChatType.Ls1+1}"),
        XivChatType.CrossLinkShell1=>(SpeechChannel.Linkshell,"CWLS1"),
        >=XivChatType.CrossLinkShell2 and <=XivChatType.CrossLinkShell8=>(SpeechChannel.Linkshell,$"CWLS{(int)type-(int)XivChatType.CrossLinkShell2+2}"),
        _=>(SpeechChannel.None,"")
    };

    // Native messages have a separate, short-lived path. Never put them in the
    // symbol library, session feed, clipboard, logs or any sync transport.
    // A filtered line may still have a native bubble. It may veto an
    // ambiguous replacement but never creates a pop-up or plays audio.
    void ObserveHandled(IChatMessage m){
        if(!prefs.ReplaceNative || bubbleEvents==null || EnabledSpeech==SpeechChannel.None ||
           SpeechKind(m.LogKind).Category==SpeechChannel.None)return;
        try{
            if(m.OriginalMessage.ByteLength<=2048)
                nativeMatches.Observe(SpeechFeed.Clean(m.OriginalMessage.ExtractText(),2048),Environment.TickCount64);
        }catch(Exception){ /* No chat content in diagnostics. */ }
    }

    void OnChat(IChatMessage m){
        if(m.IsHandled)return;
        var (channel,label)=SpeechKind(m.LogKind);
        if(channel==SpeechChannel.None)return;
        bool show=(EnabledSpeech&channel)!=0;
        bool supportsCues=m.LogKind is XivChatType.Party or XivChatType.CrossParty or
            XivChatType.TellIncoming or XivChatType.TellOutgoing or XivChatType.Say;
        bool replacing=prefs.ReplaceNative && bubbleEvents!=null && EnabledSpeech!=SpeechChannel.None;
        if(!show && !supportsCues && !replacing && !prefs.Snow && !relay.Ready && posting==null)return;
        try{
            if(m.OriginalMessage.ByteLength>2048 || m.OriginalSender.ByteLength>512)return;
            var original=m.OriginalMessage.ExtractText();
            var now=Environment.TickCount64;
            long nativeId=replacing?nativeMatches.Observe(SpeechFeed.Clean(original,2048),now):0;
            bool cue=original.StartsWith("[PSO2 ",StringComparison.Ordinal);
            string cueId="";
            bool scoped=cue && ChannelArt.CueId(original,out cueId);
            if(cue && !scoped && (!supportsCues || pending.Count>=32 || m.OriginalMessage.ByteLength>768))return;
            if(!cue && !show)return;
            var me=localSpeaker;
            var from=PlayerSender(m);
            var originalName=from?.PlayerName??SpeechFeed.Clean(m.OriginalSender.ExtractText());
            bool mine=OwnSpeech(m,originalName,from,me);
            if(scoped){
                if(nativeId!=0)nativeMatches.NoteCue(nativeId,cueId,mine?me?.Name??"":originalName,mine?me?.World??0:from?.World.RowId??0,mine,channel);
                if(chatArt.Count<64 && (mine || (from!=null && from.World.RowId!=0)))
                    chatArt.Enqueue((originalName,from?.World.RowId??0,mine,label,original,now,popupAudio.Capture()));
                return;
            }
            if(cue && !mine && !prefs.Cues)return;
            var audioSession=popupAudio.Capture();
            if(cue){
                if(mine)pending.Enqueue(("",0,original,audioSession));
                else if(from!=null && from.World.RowId!=0)pending.Enqueue((from.PlayerName,from.World.RowId,original,audioSession));
                return;
            }
            string text=SpeechFeed.Clean(m.Message.TextValue,2048);
            if(text.Length==0)return;
            if(nativeId!=0)nativeMatches.NoteDisplay(nativeId,text,mine);
            // A plain display name can label a side box, never link a game object.
            if(mine){
                if(me!=null)Interlocked.Exchange(ref nextLocal,new LocalLine(
                    new(new(me.Name,me.World,true),text,channel,label,now,nativeId,audioSession)));
                return;
            }
            if(queuedSpeech.Count>=32)return;
            string name=from?.PlayerName ?? SpeechFeed.Clean(m.Sender.TextValue);
            if(name.Length>64)name=Protocol.Clean(name[..64]);
            if(name.Length==0)name="Unknown speaker";
            var speaker=new SpeechSource(name,from?.World.RowId??0,false);
            queuedSpeech.Enqueue(new(speaker,text,channel,label,now,nativeId,audioSession));
        }catch(Exception){ /* Never record chat payloads in diagnostics. */ }
    }

    void ClearSpeech(){
        Interlocked.Exchange(ref nextLocal,null);
        queuedSpeech.Clear();
        speech.Lines.Clear();
        nativeMatches.Clear();
        nextSpeakerCheck=0;
    }
    void TickSpeech(long now,bool logged){
        var self=actors.LocalPlayer;
        if(!logged || self==null)localSpeaker=null;
        else if(localSpeaker is not {} prior || prior.World!=self.HomeWorld.RowId || prior.Name!=self.Name.TextValue)
            localSpeaker=new(self.Name.TextValue,self.HomeWorld.RowId);
        var channels=EnabledSpeech;
        if(!logged || channels==SpeechChannel.None || game.GameUiHidden){
            if(nextLocal!=null || !queuedSpeech.IsEmpty || speech.Lines.Count!=0)ClearSpeech();
            return;
        }
        speech.Trim(now,prefs.Slots,channels);
        if(Interlocked.Exchange(ref nextLocal,null) is {} latest && self!=null){
            var mine=latest.Message;
            if((channels&mine.Channel)!=0 && mine.From.Matches(self.Name.TextValue,self.HomeWorld.RowId))
                speech.Add(mine,prefs.Slots,prefs.Duration,self.GameObjectId);
        }
        for(int i=0;i<16 && queuedSpeech.TryDequeue(out var msg);i++){
            if((channels&msg.Channel)==0 || now-msg.Time>2000 || self==null)continue;
            var source=msg.From;
            if(muted.Contains(source.Name))continue;
            speech.Add(msg,prefs.Slots,prefs.Duration);
        }
        if(now<nextSpeakerCheck || speech.Lines.Count==0)return;
        nextSpeakerCheck=now+150;
        // Reacquire an out-of-range or respawned player throughout the lifetime
        // of the line. A name without a home world is never enough to attach.
        Span<ulong> found=stackalloc ulong[8];found.Clear();
        bool missing=false;
        foreach(var line in speech.Lines){
            var from=line.Post.From;
            if(from.Local || from.World==0)continue;
            if(line.ObjectId!=0 && actors.SearchById(line.ObjectId) is IPlayerCharacter bound &&
                bound.IsValid() && line.IsCurrent(bound.Name.TextValue,bound.HomeWorld.RowId,bound.GameObjectId))continue;
            line.ObjectId=0;
            missing=true;
        }
        if(!missing)return;
        foreach(var p in actors.PlayerObjects.OfType<IPlayerCharacter>()){
            if(p.ObjectIndex is 0 or >=400 || !p.IsValid() || !p.IsTargetable)continue;
            uint world=p.HomeWorld.RowId;
            if(world==0)continue;
            string? name=null;
            for(int i=0;i<speech.Lines.Count;i++){
                var line=speech.Lines[i];var source=line.Post.From;
                if(line.ObjectId!=0 || source.Local || source.World!=world)continue;
                if(source.Matches(name??=p.Name.TextValue,world))
                    found[i]=found[i]==0?p.GameObjectId:ulong.MaxValue;
            }
        }
        for(int i=0;i<speech.Lines.Count;i++)
            if(found[i]!=0 && found[i]!=ulong.MaxValue)speech.Lines[i].ObjectId=found[i];
    }

    Vector2? SpeakerCrown(SpeechLine line,float scale,out float radius){
        radius=14*scale;
        if(line.ObjectId==0 || actors.SearchById(line.ObjectId) is not IPlayerCharacter who ||
           who.Address==0 || !who.IsValid() || who.ObjectIndex>=400 || !who.IsTargetable ||
           !line.IsCurrent(who.Name.TextValue,who.HomeWorld.RowId,who.GameObjectId))return null;
        var crown=ProjectCrown(who,false,out var top,out float height);
        if(crown is {} point && game.WorldToScreen(top-Vector3.UnitY*height*.24f,out var below)){
            float span=Vector2.Distance(point,below)*.48f;
            if(float.IsFinite(span))radius=Math.Clamp(span,10*scale,120*scale);
        }
        return crown;
    }

    void DrawSpeech(ImDrawListPtr d,float scale){
        long now=Environment.TickCount64;
        // Reserve established slots first. Never send mouse or keyboard input to a balloon.
        foreach(var line in speech.Lines){
            if(line.Post.From.Local || now>=line.Until || (line.Post.Channel&EnabledSpeech)==0 ||
               muted.Contains(line.Post.From.Name))continue;
            var crown=SpeakerCrown(line,scale,out var radius);
            if(SpeechDisplay.Draw(d,line,now,artView,occupied,crown,radius,scale))NotifyLine(line);
        }
    }

    void NotifyLine(SpeechLine line){
        line.DrawFrame=speechFrame;
        lastOverlay=Environment.TickCount64;
        if(line.Notified)return;
        line.Notified=true;
        PopupSound((int)BalloonText.Parse(line.Post.Text).Style,received:line.Post.AudioSession);
    }
    void SpeechPreview(string text){
        if(actors.LocalPlayer is not {} me){notice="Log in to preview a speech bubble.";return;}
        if((EnabledSpeech&SpeechChannel.Plugin)==0){
            notice="Enable pop-ups, speech bubbles and PSO2 Chat text in Sharing & display.";return;
        }
        var source=new SpeechSource(me.Name.TextValue,me.HomeWorld.RowId,true);
        string message=SpeechFeed.Clean(text,2048);
        if(message=="")message="Ready when you are!";
        speech.Add(new(source,message,SpeechChannel.Plugin,"PREVIEW",Environment.TickCount64,AudioSession:popupAudio.Capture()),
                   prefs.Slots,Math.Max(6,prefs.Duration),me.GameObjectId);
        notice="Private preview above your head. Nothing sent.";
    }

    void ChatClipOption(string label,ChatClips flag,BubbleStyle style){
        int sound=(int)style;
        bool enabled=PopupAudio.Enabled(sound,prefs.EnabledClips);
        if(ImGui.Checkbox(label,ref enabled)){
            if(enabled)prefs.EnabledClips|=flag;
            else{prefs.EnabledClips&=~flag;popupAudio.Stop(sound);}
            Changed();
        }
        Same();
        ImGui.BeginDisabled(!enabled || prefs.PopupVolume==0);
        if(ImGui.SmallButton("Play##"+label))PopupSound(sound,true);
        ImGui.EndDisabled();
    }

    void SpeechOptions(){
        bool sounds=prefs.PopupSounds;
        if(ImGui.Checkbox("Chat pop-up sounds",ref sounds)){
            prefs.PopupSounds=sounds;
            if(!sounds)popupAudio.Stop();
            Changed();
        }
        if(sounds){
            ImGui.TextDisabled("Sounds play only while FFXIV is in focus. Switching away stops playback.");
            int volume=prefs.PopupVolume;
            ImGui.SetNextItemWidth(240);
            if(ImGui.SliderInt("Pop-up volume",ref volume,0,100,"%d%%",ImGuiSliderFlags.AlwaysClamp)){
                prefs.PopupVolume=Math.Clamp(volume,0,100);
                if(prefs.PopupVolume==0)popupAudio.Stop();
                Changed();
            }
            ImGui.Indent();
            ChatClipOption("Normal chat",ChatClips.Normal,BubbleStyle.Normal);
            ChatClipOption("Emphasis (/toge)",ChatClips.Toge,BubbleStyle.Burst);
            ChatClipOption("Thought (/moya)",ChatClips.Moya,BubbleStyle.Thought);
            ImGui.TextDisabled("Play previews the sound on this PC only.");
            ImGui.Unindent();
        }
        bool enabled=prefs.SpeechBubbles;
        if(ImGui.Checkbox("Speech bubbles for players",ref enabled)){
            prefs.SpeechBubbles=enabled;
            if(!enabled)ClearSpeech();
            Changed();
        }
        if(enabled && bubbleEvents!=null){
            bool replace=prefs.ReplaceNative;
            if(ImGui.Checkbox("Replace matching FFXIV bubbles for you and other players",ref replace)){
                prefs.ReplaceNative=replace;nativeMatches.Clear();Changed();
            }
        }else if(enabled)ImGui.TextDisabled("Native bubble replacement unavailable on this game tools build.");
        if(!enabled || !ImGui.CollapsingHeader("Speech channels"))return;
        ImGui.TextWrapped("Speech follows each player overhead. Your messages get priority. Private messages can appear in screenshots or streams. Distant speakers appear at the sides until they come into view.");
        if(ImGui.Button("All channels")){
            prefs.Speech=SpeechChannel.All;
            Changed();
        }
        Same();ImGui.TextDisabled("Includes private Tells and linkshells on this screen.");
        void Channel(string label,SpeechChannel c){
            bool b=(prefs.Speech&c)!=0;
            if(ImGui.Checkbox(label,ref b)){
                prefs.Speech=b?prefs.Speech|c:prefs.Speech&~c;
                speech.Trim(Environment.TickCount64,prefs.Slots,EnabledSpeech);
                Changed();
            }
        }
        Channel("Say, Yell and Shout",SpeechChannel.Nearby);
        Channel("Party, Alliance and PvP team",SpeechChannel.Group);
        Channel("Free Company",SpeechChannel.Company);
        Channel("Novice Network",SpeechChannel.Network);
        Channel("Linkshells and cross-world linkshells",SpeechChannel.Linkshell);
        Channel("Incoming and outgoing Tells",SpeechChannel.Tell);
        Channel("PSO2 Chat text",SpeechChannel.Plugin);
        ImGui.TextWrapped("/toge and /moya with text post in your current FFXIV channel. Everyone in that channel can read the tagged line. The preview buttons below stay private.");
        if(ActionButton("Normal bubble"))SpeechPreview("");
        Same();if(ImGui.Button("Emphasis"))SpeechPreview("/toge Here we go!");
        Same();if(ImGui.Button("Thought"))SpeechPreview("/moya Thinking it over…");
    }
}
