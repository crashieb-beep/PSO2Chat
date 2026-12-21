using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using Dalamud.Interface.Textures.TextureWraps;

namespace SignalChat;

public sealed partial class Plugin {
    static readonly Vector4 Cyan=new(.38f,.89f,1,1),Amber=new(1,.79f,.39f,1);
    static readonly string[] Pages=["Chat","Library","Import","Sharing & display"];
    static void Same()=>ImGui.SameLine();
    static void Header(string label)=>ImGui.TextColored(Cyan,label);
    static bool ActionButton(string title){
        ImGui.PushStyleColor(ImGuiCol.Button,new Vector4(.05f,.39f,.52f,1));
        bool b=ImGui.Button(title);ImGui.PopStyleColor();return b;
    }
    // This supported ChatLog layout places the hide button at 1 -> 11 -> 13.
    // The container shifts its children when the Novice Network icon appears.
    static readonly bool ChatButtonSupported=typeof(AddonChatLog).Assembly.GetName().Version==new Version(7,58,1,9564);
    unsafe void DrawChatButton(){
        if(!prefs.ShowChatButton || !ChatButtonSupported || game.GameUiHidden || actors.LocalPlayer==null)return;
        var addon=game.GetAddonByName("ChatLog",1);
        if(addon.IsNull || !addon.IsReady || !addon.IsVisible)return;
        var logWindow=(AddonChatLog*)addon.Address;
        var root=logWindow->RootNode;
        if(root==null || logWindow->Alpha==0 || !root->IsVisible())return;
        var close=logWindow->GetNodeById(13);
        if(close==null || close->NodeId!=13 || !close->IsVisible() || close->IsDrawDisabled)return;
        var controls=close->ParentNode;
        if(controls==null || controls->NodeId!=11 || controls->ParentNode!=root || !controls->IsVisible())return;
        Vector2 position=new(close->ScreenX,close->ScreenY);
        Vector2 size=new(close->Width*close->Transform.M11,close->Height*close->Transform.M22);
        byte opacity=Math.Min(logWindow->Alpha,Math.Min(controls->Color.A,close->Color.A));
        if(opacity<16)return;
        var star=textures.GetFromManifestResource(typeof(Plugin).Assembly,"SignalChat.ChatButton.png");
        // The shared texture handle is only valid for this draw frame.
        var icon=star.TryGetWrap(out var wrap,out _)?wrap.Handle:default;
        if(ChatButton.Draw(position,size,open,opacity,icon))open=!open;
    }
    void Draw(){
        PictureTick();DrawChatButton();Overlay();
        if(!open || tab!=3)relayKey="";
        if(!open)return;
        ImGui.SetNextWindowSize(new(905,670),ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new(790,600),new(1900,1600));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,new Vector2(17,14));
        bool shown=ImGui.Begin("PSO2 Chat###PSO2Chat",ref open,ImGuiWindowFlags.NoScrollbar);
        ImGui.PopStyleVar();
        try{
            if(!shown)return;
            for(int i=0;i<Pages.Length;i++){
                if(i>0)Same();
                if(i==tab?ActionButton(Pages[i]):ImGui.Button(Pages[i])){tab=i;confirm=null;}
            }
            Same();ImGui.TextDisabled(prefs.Snow && snow.Ready?"  Snowcloak online":"  Local preview");
            ImGui.Separator();
            bool visible=ImGui.BeginChild("##content",new(0,-ImGui.GetFrameHeightWithSpacing()-5));
            try{
                if(visible)switch(tab){
                    case 0:ChatPane();break;
                    case 1:Library();break;
                    case 2:Upload();break;
                    case 3:Options();break;
                }
            }finally{ImGui.EndChild();}
            ImGui.Separator();ImGui.TextColored(Amber,protect?"Saving paused. Check library.json.":notice);
        } finally{ImGui.End();}
    }
    void Overlay(){
        speechFrame++;
        if(!prefs.Overlays){marquee.Clear();symbols.Clear();ownSymbol=null;return;}
        if(game.GameUiHidden)return;
        long now=Environment.TickCount64;
        marquee.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        symbols.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        var view=ImGui.GetMainViewport();
        if(view.Size.X<1||view.Size.Y<1)return;
        var d=ImGui.GetForegroundDrawList();
        BeginSymbols();
        if(ownSymbol is {} own){
            if(now-own.Start>=own.Duration)ownSymbol=null;
            else ShowSymbol(own.Card,own.Start,(now-own.Start)/1000f,own.Duration/1000f);
        }
        for(int i=0;i<prefs.Slots;i++){
            if(symbols.Slots[i] is {} art)
                ShowSymbol(art.Value,art.Start,(now-art.Start)/1000f,art.Duration/1000f);
            if(marquee.Slots[i] is not {} slot)continue;
            var card=slot.Value;
            var item=card.Item;
            var t=(now-slot.Start)/1000f;
            var life=slot.Duration/1000f;
            if(!card.Own && item.Art!=null && t<life)ShowSymbol(card,slot.Start,t,life);
            if(item.Mood<0)continue;
            if(!prefs.Live || !live.TryTexture(i,slot,out var face,out var aspect,out var small,out var sample))continue;
            if(!slot.TryStartPortrait(now))continue;
            t=(now-slot.PortraitStart)/1000f;
            var frame=CutInLayout.Locate(view.Size,i,prefs.Slots,prefs.Scale,prefs.Height).Enter(t,view.Pos);
            var bounds=CutIn.Draw(d,frame,card.Speaker,item,t,life,face,aspect,small,sample);
            if(bounds.End.X>bounds.Start.X){
                occupied.Add(new(bounds.Start,bounds.End));
                if(!card.Own && !slot.CountedFrame){slot.CountedFrame=true;drawnCutIns++;}
                if(card.Own && ReferenceEquals(localCheck,item))checkDrawn=true;
            }
        }
        EndSymbols();
    }
    void CardView(Card c,int i){
        ImGui.PushID(i);
        ImGui.TextColored(c.Own?Cyan:Amber,c.Speaker);Same();ImGui.TextDisabled(c.Path);
        if(!c.Own){
            Same();if(ImGui.SmallButton(muted.Contains(c.Speaker)?"Unmute":"Mute")){
                if(!muted.Add(c.Speaker)){muted.Remove(c.Speaker);}else{
                    speech.Lines.RemoveAll(x=>!x.Post.From.Local && x.Post.From.Name==c.Speaker);
                    marquee.RemoveWhere(post=>!post.Own && post.Speaker==c.Speaker);
                    symbols.RemoveWhere(post=>!post.Own && post.Speaker==c.Speaker);
                }
            }
        }
        if(c.Item.Mood>=0)ImGui.TextDisabled(Protocol.Poses[c.Item.Mood]+"  /  "+Protocol.Angles[c.Item.Angle-1]);
        if(!c.Own && c.Item.Mood>=0 && !muted.Contains(c.Speaker)){
            Same();if(ImGui.SmallButton("Replay locally"))Replay(c);
        }
        if(c.Item.Art is {} a){
            Same();if(ImGui.SmallButton("Save symbol"))Store(a);
            Thumb(a,new(204,102));
        }
        if(c.Item.Missing!="")ImGui.TextDisabled("Missing picture "+c.Item.Missing+" - import its picture code in Library.");
        if(c.Item.Text!=""){ImGui.PushTextWrapPos();ImGui.TextUnformatted(BalloonText.Parse(c.Item.Text).Text);ImGui.PopTextWrapPos();}
        ImGui.Separator();ImGui.PopID();
    }
    void ChatPane(){
        float avail=ImGui.GetContentRegionAvail().X;
        if(ImGui.BeginChild("##timeline",new(avail-295,0))){
            Header("SESSION");Same();
            if(ImGui.SmallButton("Test cut-in"))RunPortraitCheck();Same();
            if(ImGui.SmallButton("Clear")){Clear();notice="History and session mutes cleared.";}
            float room=ImGui.GetContentRegionAvail().Y;
            if(ImGui.BeginChild("##feed",new(0,Math.Max(142,room-8*ImGui.GetFrameHeightWithSpacing()-35)),true)){
                if(feed.Count==0){
                    ImGui.Spacing();ImGui.TextWrapped("Try a cut-in or choose a symbol. Preview stays on this screen.");
                    ImGui.TextDisabled("Messages disappear when you log out.");
                }
                for(int i=0;i<feed.Count;i++)CardView(feed[i],i);
                if(scroll){ImGui.SetScrollHereY(1);scroll=false;}
            }ImGui.EndChild();
            ImGui.SetNextItemWidth(-1);ImGui.InputTextWithHint("##line","Write a message • /toge for emphasis or /moya for thoughts",ref draft,4*Protocol.MaxText+1);
            if(draft.Length>Protocol.MaxText)ImGui.TextColored(Amber,$"{draft.Length} / {Protocol.MaxText} characters. Shorten the message to continue.");
            if(selected==null)ImGui.Checkbox("Cut-in",ref useCut);
            else ImGui.Checkbox("Combine with cut-in for this post",ref combine);
            Same();if(ImGui.Button(selected==null?"Choose Symbol Art":"Remove symbol")){if(selected!=null)Pick(null);else tab=1;}
            if(selected==null?useCut:combine){
                ImGui.SetNextItemWidth(188);
                if(ImGui.BeginCombo("##mood",$"/ci{mood+1}  {Protocol.Poses[mood]}")){
                    for(int i=0;i<9;i++)if(ImGui.Selectable($"/ci{i+1}  {Protocol.Poses[i]}",mood==i))mood=i;
                    ImGui.EndCombo();
                }
                Same();ImGui.SetNextItemWidth(174);
                if(ImGui.BeginCombo("##angle",$"{angle}  {Protocol.Angles[angle-1]}")){
                    for(int i=1;i<=5;i++)if(ImGui.Selectable($"{i}  {Protocol.Angles[i-1]}",angle==i))angle=i;
                    ImGui.EndCombo();
                }
                if(!prefs.Live && ImGui.Button("Set up live cut-ins"))tab=3;
                if(prefs.Live)ImGui.TextDisabled(live.Status);
            }
            if(selected!=null)ImGui.TextWrapped("/sa1 posts the first picture to pairs in your current channel. Everyone in that chat sees the cue. Preview stays private.");
            if(ActionButton("Preview"))Preview();
            Same();if(ImGui.Button("Copy chat cue"))CopyCue();
            if(prefs.Snow && snow.Ready){Same();if(ImGui.Button("Share with Snowcloak pairs"))Send();}
            if(relay.Ready && ImGui.Button("Share via relay"))SendRelay();
            if(draft.Length<=Protocol.MaxText){
                ImGui.TextDisabled("Chat cue preview");
                ImGui.PushTextWrapPos();ImGui.TextUnformatted(Protocol.Cue(Compose()));ImGui.PopTextWrapPos();
            }
            if(prefs.Snow && snow.Ready)ImGui.TextColored(Amber,"Snowcloak sharing reaches all eligible pairs.");
        }ImGui.EndChild();
        Same();
        if(ImGui.BeginChild("##quick",Vector2.Zero,true)){
            Header("QUICK PICK");
            if(ActionButton("Import picture"))Browse();
            if(selected is {} chosen){ImGui.TextColored(Amber,"Attached");Thumb(chosen,new(220,110));}
            foreach(var a in Quick().Take(16)){
                ImGui.PushID(a.Key);
                ImGui.Separator();ImGui.TextColored(a.Key==selected?.Key?Amber:Cyan,a.Name);
                Thumb(a,new(226,113));
                if(ImGui.IsItemClicked())Pick(selected?.Key==a.Key?null:a);
                QuickPost(a);
                ImGui.PopID();ImGui.Spacing();
            }
            if(!AllImages().Any())ImGui.TextWrapped("Import a favorite or save pictures you receive. Picking a thumbnail starts with the picture alone.");
        }ImGui.EndChild();
    }
    void LightingOptions(){
        if(!ImGui.CollapsingHeader("Portrait lighting"))return;
        ImGui.TextWrapped("Changes apply to all cut-ins on this PC. Lower the fill for deeper shadows or lower the main light for softer highlights.");
        var current=prefs.Lighting;
        int fill=current.Fill,main=current.Main,h=current.Horizontal,v=current.Vertical;
        const int horizontal=PortraitLighting.MaxHorizontal,vertical=PortraitLighting.MaxVertical;
        ImGui.SliderInt("Fill light",ref fill,0,PortraitLighting.MaxBrightness,"%d",ImGuiSliderFlags.AlwaysClamp);
        ImGui.SliderInt("Main light",ref main,0,PortraitLighting.MaxBrightness,"%d",ImGuiSliderFlags.AlwaysClamp);
        ImGui.SliderInt("Horizontal angle",ref h,-horizontal,horizontal,"%d°",ImGuiSliderFlags.AlwaysClamp);
        ImGui.SliderInt("Vertical angle",ref v,-vertical,vertical,"%d°",ImGuiSliderFlags.AlwaysClamp);
        var next=new PortraitLighting{Fill=fill,Main=main,Horizontal=h,Vertical=v}.Clamped();
        if(ActionButton("Preview lighting")){
            if(!prefs.Overlays)notice="Turn on Show pop-ups below to preview lighting.";
            else if(actors.LocalPlayer==null)notice="Log in to preview portrait lighting.";
            else{
                // No draft, picture or broadcast path, even with /ci sharing enabled.
                Add(new(Speaker,"Local preview",new Message("",mood,null,Angle:angle),true));
                notice="Local lighting preview. Nothing sent.";
            }
        }
        Same();if(ImGui.Button("Soft default"))next=new();
        Same();if(ImGui.Button("Original lighting"))next=PortraitLighting.Original;
        if(next!=current){prefs.Lighting=next;Changed();}
    }
    void Options(){
        Header("LIVE CUT-INS");Same();ImGui.TextDisabled(BuildName);
        bool liveOn=prefs.Live;
        if(ImGui.Checkbox("Live character previews (experimental)",ref liveOn)){
            prefs.Live=liveOn;marquee.Clear();Changed();
        }
        ImGui.TextWrapped("Uses game portrait slots. A game update or another preview can interrupt rendering or cause instability. Live cut-ins use the speaker’s visible gear and colors. Penumbra may load different files for the portrait. Animation stays live. No screenshots or portrait files are shared.");
        if(!LivePortraits.Supported)ImGui.TextWrapped("This game tools build cannot render live portraits. Installed "+LivePortraits.ToolVersion+".");
        else if(ActionButton(prefs.Live && prefs.Overlays?"Test cut-in locally":"Enable and test locally")){
            if(!prefs.Live || !prefs.Overlays){prefs.Live=prefs.Overlays=true;Changed();}
            RunPortraitCheck();
        }
        if(checkStatus.Length>0)ImGui.TextWrapped(checkStatus);
        if(prefs.Live){ImGui.TextColored(Amber,live.Status);ImGui.TextWrapped(IncomingReport);LightingOptions();}
        ImGui.Separator();Header("SHARING");
        bool snowOn=prefs.Snow,cues=prefs.Cues;
        if(ImGui.Checkbox("Snowcloak extension",ref snowOn)){prefs.Snow=snowOn;if(!snowOn)prefs.ShareCommands=false;Changed();}
        ImGui.TextWrapped("Share with Snowcloak pairs reaches all eligible pairs, including groups. With /sa1 only pairs receiving the chat cue can open the picture. Update both clients. Use /pso2chat preview sa1 for a private test.");
        ImGui.TextColored(Amber,snow.Status);
        if(prefs.Snow){
            bool direct=prefs.ShareCommands;
            if(ImGui.Checkbox("Broadcast /ci commands to all eligible Snowcloak pairs",ref direct)){prefs.ShareCommands=direct;Changed();}
        }
        ImGui.TextWrapped("Type /ci9 5 in FFXIV chat for a silent side-view wink. Add a space and a line to speak. Use /pso2chat preview ci9 5 for a private test even when broadcasting is on.");
        if(ImGui.Checkbox("Receive manually copied chat cues from synced players",ref cues)){prefs.Cues=cues;Changed();}
        ImGui.TextWrapped("Copy a cue and paste it into party, tell or say. Everyone in that channel sees the text. Effects require PSO2 Chat, this option, and a nearby sender handled by a supported sync plugin.");
        for(int i=0;i<providerIds.Length;i++){ImGui.TextDisabled(providerIds[i]+"    /    "+providerStatus[i]);}
        RelayOptions();
        ImGui.Separator();Header("RECENT PICTURES");
        bool cache=prefs.Remember;
        if(ImGui.Checkbox("Keep up to 24 recent pictures on this PC",ref cache)){prefs.Remember=cache;Changed();}
        Same();if(ImGui.Button("Clear recent")){if(selected!=null && recent.Contains(selected))selected=null;recent.Clear();Changed();}
        ImGui.TextDisabled("Saved pictures are separate. Switching this off keeps recent pictures in memory only.");
        ImGui.Separator();Header("DISPLAY");
        bool launcher=prefs.ShowChatButton;
        if(ImGui.Checkbox("Show PSO2 Chat button beside the chat log X",ref launcher)){prefs.ShowChatButton=launcher;Changed();}
        if(launcher && !ChatButtonSupported)ImGui.TextDisabled("Chat button unavailable on this game build. Use /pso2chat.");
        bool fx=prefs.Overlays;
        float sc=prefs.Scale,dur=prefs.Duration,h=prefs.Height;
        if(ImGui.Checkbox("Show pop-ups",ref fx)){prefs.Overlays=fx;Changed();}
        SpeechOptions();
        SymbolOptions();
        int max=prefs.Slots;
        if(ImGui.SliderInt("Maximum cut-ins per screen",ref max,1,8,"%d",ImGuiSliderFlags.AlwaysClamp)){prefs.Slots=Math.Clamp(max,1,8);Changed();}
        if(ImGui.SliderFloat("Scale",ref sc,.65f,1.6f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Scale=sc;Changed();}
        if(ImGui.SliderFloat("Vertical position",ref h,.03f,.85f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Height=h;Changed();}
        if(ImGui.SliderFloat("Seconds",ref dur,2,9,"%.1f",ImGuiSliderFlags.AlwaysClamp)){prefs.Duration=dur;Changed();}
        if(ImGui.Button("Preview current draft"))Preview();
    }
}
