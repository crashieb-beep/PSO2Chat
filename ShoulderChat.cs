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
    long nextSpeakerCheck;
    SpeechChannel EnabledSpeech=>prefs.Overlays && prefs.SpeechBubbles ? prefs.Speech : SpeechChannel.None;

    static (SpeechChannel Category,string Label) SpeechKind(XivChatType type)=>type switch {
        XivChatType.Say=>(SpeechChannel.Nearby,"SAY"),
        XivChatType.Yell=>(SpeechChannel.Nearby,"YELL"),
        XivChatType.Shout=>(SpeechChannel.Nearby,"SHOUT"),
        XivChatType.Party or XivChatType.CrossParty=>(SpeechChannel.Group,"PARTY"),
        XivChatType.Alliance=>(SpeechChannel.Group,"ALLIANCE"),
        XivChatType.PvPTeam=>(SpeechChannel.Group,"TEAM"),
        XivChatType.FreeCompany=>(SpeechChannel.Company,"FC"),
        XivChatType.TellIncoming or XivChatType.TellOutgoing=>(SpeechChannel.Tell,"TELL"),
        >=XivChatType.Ls1 and <=XivChatType.Ls8=>(SpeechChannel.Linkshell,$"LS{(int)type-(int)XivChatType.Ls1+1}"),
        XivChatType.CrossLinkShell1=>(SpeechChannel.Linkshell,"CWLS1"),
        >=XivChatType.CrossLinkShell2 and <=XivChatType.CrossLinkShell8=>(SpeechChannel.Linkshell,$"CWLS{(int)type-(int)XivChatType.CrossLinkShell2+2}"),
        _=>(SpeechChannel.None,"")
    };

    // Native messages have a separate, short-lived path. Never put them in the
    // symbol library, session feed, clipboard, logs or any sync transport.
    void OnChat(IChatMessage m){
        if(m.IsHandled)return;
        var (channel,label)=SpeechKind(m.LogKind);
        if(channel==SpeechChannel.None)return;
        bool mine=m.LogKind==XivChatType.TellOutgoing ||
            (m.LogKind!=XivChatType.TellIncoming && m.SourceKind==XivChatRelationKind.LocalPlayer);
        bool allowCue=(mine || prefs.Cues) && m.LogKind is
            (XivChatType.Party or XivChatType.CrossParty or XivChatType.TellIncoming or XivChatType.TellOutgoing or XivChatType.Say);
        bool show=(EnabledSpeech&channel)!=0 && queuedSpeech.Count<32;
        if(!allowCue && !show)return;
        try{
            if(m.OriginalMessage.ByteLength>2048 || m.OriginalSender.ByteLength>512)return;
            var original=m.OriginalMessage.ExtractText();
            bool cue=original.StartsWith("[PSO2 ",StringComparison.Ordinal);
            if(cue && (!allowCue || pending.Count>=32 || m.OriginalMessage.ByteLength>768))return;
            if(!cue && !show)return;
            var from=mine?null:SeString.Parse(m.OriginalSender.Data.Span).Payloads.OfType<PlayerPayload>().SingleOrDefault();
            if(cue){
                if(mine)pending.Enqueue(("",0,original));
                else if(from!=null && from.World.RowId!=0)pending.Enqueue((from.PlayerName,from.World.RowId,original));
                return;
            }
            string text=SpeechFeed.Clean(m.Message.TextValue);
            if(text.Length==0)return;
            // A plain display name can label a side box, never link a game object.
            string name=mine?"":from?.PlayerName ?? SpeechFeed.Clean(m.Sender.TextValue);
            if(name.Length>64)name=Protocol.Clean(name[..64]);
            if(!mine && name.Length==0)name="Unknown speaker";
            var speaker=new SpeechSource(name,from?.World.RowId??0,mine);
            queuedSpeech.Enqueue(new(speaker,text,channel,label,Environment.TickCount64));
        }catch(Exception){ /* Never record chat payloads in diagnostics. */ }
    }

    void ClearSpeech(){
        queuedSpeech.Clear();
        speech.Lines.Clear();
        nextSpeakerCheck=0;
    }
    void TickSpeech(long now,bool logged){
        var channels=EnabledSpeech;
        if(!logged || channels==SpeechChannel.None || game.GameUiHidden){
            if(!queuedSpeech.IsEmpty || speech.Lines.Count!=0)ClearSpeech();
            return;
        }
        speech.Trim(now,prefs.Slots,channels);
        for(int i=0;i<16 && queuedSpeech.TryDequeue(out var msg);i++){
            if((channels&msg.Channel)==0 || now-msg.Time>2000 || actors.LocalPlayer is not {} me)continue;
            var source=msg.From;
            if(source.Local || source.Matches(me.Name.TextValue,me.HomeWorld.RowId))
                source=new(me.Name.TextValue,me.HomeWorld.RowId,true);
            if(!source.Local && muted.Contains(source.Name))continue;
            speech.Add(msg with {From=source},prefs.Slots,prefs.Duration,source.Local?me.GameObjectId:0);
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
            if(p.ObjectIndex>=400 || !p.IsValid() || !p.IsTargetable)continue;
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

    Vector2? Mouth(SpeechLine line,float scale,out float radius){
        radius=14*scale;
        var speaker=line.Post.From;
        var who=speaker.Local?actors.LocalPlayer:line.ObjectId==0?null:actors.SearchById(line.ObjectId) as IPlayerCharacter;
        if(who==null || who.Address==0 || !who.IsValid() || who.ObjectIndex>=400 ||
           (!speaker.Local && !who.IsTargetable) ||
           !line.IsCurrent(who.Name.TextValue,who.HomeWorld.RowId,who.GameObjectId))return null;
        if(!PlayerAnchors(who,out var anchor,out _,out float height))return null;
        if(!game.WorldToScreen(anchor,out var point) || !float.IsFinite(point.X) || !float.IsFinite(point.Y))return null;
        if(game.WorldToScreen(anchor-Vector3.UnitY*height*.24f,out var below)){
            float span=Vector2.Distance(point,below)*.48f;
            if(float.IsFinite(span))radius=Math.Clamp(span,10*scale,120*scale);
        }
        return point;
    }

    void DrawSpeech(ImDrawListPtr d,float scale){
        long now=Environment.TickCount64;
        // Reserve established slots first. Never send mouse or keyboard input to a balloon.
        foreach(var line in speech.Lines){
            if(now>=line.Until || (line.Post.Channel&EnabledSpeech)==0 ||
               (!line.Post.From.Local && muted.Contains(line.Post.From.Name)))continue;
            var point=Mouth(line,scale,out var radius);
            SpeechDisplay.Draw(d,line,now,artView,occupied,point,radius,scale);
        }
    }

    void SpeechPreview(string text){
        if(actors.LocalPlayer is not {} me){notice="Log in to preview a speech bubble.";return;}
        if((EnabledSpeech&SpeechChannel.Plugin)==0){
            notice="Enable pop-ups, speech bubbles and PSO2 Chat text in Sharing & display.";return;
        }
        var source=new SpeechSource(me.Name.TextValue,me.HomeWorld.RowId,true);
        string message=SpeechFeed.Clean(text);
        if(message=="")message="Ready when you are!";
        speech.Add(new(source,message,SpeechChannel.Plugin,"PREVIEW",Environment.TickCount64),
                   prefs.Slots,Math.Max(6,prefs.Duration),me.GameObjectId,1500);
        notice="Local preview. The side box attaches after 1.5 seconds.";
    }

    void SpeechOptions(){
        bool enabled=prefs.SpeechBubbles;
        if(ImGui.Checkbox("Speech bubbles beside players",ref enabled)){
            prefs.SpeechBubbles=enabled;
            if(!enabled)ClearSpeech();
            Changed();
        }
        if(!enabled || !ImGui.CollapsingHeader("Speech channels"))return;
        ImGui.TextWrapped("Only on this PC. Private messages can appear in screenshots or streams. Distant speakers appear at the sides until they come into view.");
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
        Channel("Linkshells and cross-world linkshells",SpeechChannel.Linkshell);
        Channel("Incoming and outgoing Tells",SpeechChannel.Tell);
        Channel("PSO2 Chat text",SpeechChannel.Plugin);
        if(ActionButton("Preview speech bubble"))SpeechPreview("");
    }
}
