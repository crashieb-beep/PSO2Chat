using System.Numerics;
using Dalamud.Bindings.ImGui;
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
    void Draw(){
        PictureTick();Overlay();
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
        if(!prefs.Overlays){marquee.Clear();return;}
        long now=Environment.TickCount64;
        marquee.Tick(now,prefs.Slots,(long)(prefs.Duration*1000));
        var view=ImGui.GetMainViewport();
        if(view.Size.X<1||view.Size.Y<1)return;
        var d=ImGui.GetForegroundDrawList();
        BeginSymbols();
        for(int i=0;i<prefs.Slots;i++){
            if(marquee.Slots[i] is not {} slot)continue;
            var card=slot.Value;
            var item=card.Item;
            var t=(now-slot.Start)/1000f;
            var life=(slot.Until-slot.Start)/1000f;
            if(item.Art!=null)ShowSymbol(card,i,t,life);
            if(item.Mood<0)continue;
            var (xy,k)=Marquee<Card>.Locate(view.Size,i,prefs.Slots,prefs.Scale,prefs.Height);
            if(!prefs.Live || !live.TryTexture(i,slot,out var face,out var aspect))continue;
            CutIn.Draw(d,view.Pos+xy,k,card.Speaker,item,t,life,face,aspect,i%2!=0);
        }
        EndSymbols();
    }
    void CardView(Card c,int i){
        ImGui.PushID(i);
        ImGui.TextColored(c.Own?Cyan:Amber,c.Speaker);Same();ImGui.TextDisabled(c.Path);
        if(!c.Own){
            Same();if(ImGui.SmallButton(muted.Contains(c.Speaker)?"Unmute":"Mute")){
                if(!muted.Add(c.Speaker)){muted.Remove(c.Speaker);}else{
                    marquee.Clear();
                }
            }
        }
        if(c.Item.Mood>=0)ImGui.TextDisabled(Protocol.Poses[c.Item.Mood]+"  /  "+Protocol.Angles[c.Item.Angle-1]);
        if(c.Item.Art is {} a){
            Same();if(ImGui.SmallButton("Save symbol"))Store(a);
            Thumb(a,new(204,102));
        }
        if(c.Item.Missing!="")ImGui.TextDisabled("Missing picture "+c.Item.Missing+" - import its picture code in Library.");
        if(c.Item.Text!=""){ImGui.PushTextWrapPos();ImGui.TextUnformatted(c.Item.Text);ImGui.PopTextWrapPos();}
        ImGui.Separator();ImGui.PopID();
    }
    void ChatPane(){
        float avail=ImGui.GetContentRegionAvail().X;
        if(ImGui.BeginChild("##timeline",new(avail-295,0))){
            Header("SESSION");Same();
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
            ImGui.SetNextItemWidth(-1);ImGui.InputTextWithHint("##line","Write a message",ref draft,Protocol.MaxText+1);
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
            if(ActionButton("Preview"))Preview();
            Same();if(ImGui.Button("Copy chat cue"))CopyCue();
            if(prefs.Snow && snow.Ready){Same();if(ImGui.Button("Share with Snowcloak pairs"))Send();}
            ImGui.TextDisabled("Chat cue preview");
            ImGui.PushTextWrapPos();ImGui.TextUnformatted(Protocol.Cue(Compose()));ImGui.PopTextWrapPos();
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
    void Options(){
        Header("LIVE CUT-INS");
        bool liveOn=prefs.Live;
        if(ImGui.Checkbox("Live character previews (experimental)",ref liveOn)){
            prefs.Live=liveOn;marquee.Clear();Changed();
        }
        ImGui.TextWrapped("Uses game portrait slots. A game update or another preview can interrupt rendering or cause instability. No screenshots or portrait files are shared.");
        if(liveOn)ImGui.TextColored(Amber,live.Status);
        ImGui.Separator();Header("SHARING");
        bool snowOn=prefs.Snow,cues=prefs.Cues;
        if(ImGui.Checkbox("Snowcloak extension",ref snowOn)){prefs.Snow=snowOn;if(!snowOn)prefs.ShareCommands=false;Changed();}
        ImGui.TextWrapped("Use Share to publish. All eligible pairs can receive your latest visual and text, including group pairs. Never send secrets. Recipients need PSO2 Chat and permission to receive extensions.");
        ImGui.TextColored(Amber,snow.Status);
        if(prefs.Snow){
            bool direct=prefs.ShareCommands;
            if(ImGui.Checkbox("Broadcast /ci commands to all eligible Snowcloak pairs",ref direct)){prefs.ShareCommands=direct;Changed();}
        }
        ImGui.TextWrapped("Commands are local by default. Use /ci9 5 for a silent side-view wink. Add a space and a line to speak.");
        if(ImGui.Checkbox("Receive visible chat cues from synced players",ref cues)){prefs.Cues=cues;Changed();}
        ImGui.TextWrapped("Copy a cue and paste it into party, tell or say. Everyone in that channel sees the text. Effects require PSO2 Chat, this option, and a nearby sender handled by a supported sync plugin.");
        for(int i=0;i<providerIds.Length;i++){ImGui.TextDisabled(providerIds[i]+"    /    "+providerStatus[i]);}
        ImGui.Separator();Header("RECENT PICTURES");
        bool cache=prefs.Remember;
        if(ImGui.Checkbox("Keep up to 24 recent pictures on this PC",ref cache)){prefs.Remember=cache;Changed();}
        Same();if(ImGui.Button("Clear recent")){if(selected!=null && recent.Contains(selected))selected=null;recent.Clear();Changed();}
        ImGui.TextDisabled("Saved pictures are separate. Switching this off keeps recent pictures in memory only.");
        ImGui.Separator();Header("DISPLAY");
        bool fx=prefs.Overlays;
        float sc=prefs.Scale,dur=prefs.Duration,h=prefs.Height;
        if(ImGui.Checkbox("Show pop-ups",ref fx)){prefs.Overlays=fx;Changed();}
        SymbolOptions();
        int max=prefs.Slots;
        if(ImGui.SliderInt("Maximum simultaneous posts",ref max,1,8,"%d",ImGuiSliderFlags.AlwaysClamp)){prefs.Slots=Math.Clamp(max,1,8);Changed();}
        if(ImGui.SliderFloat("Scale",ref sc,.65f,1.6f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Scale=sc;Changed();}
        if(ImGui.SliderFloat("Vertical position",ref h,.03f,.85f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Height=h;Changed();}
        if(ImGui.SliderFloat("Seconds",ref dur,2,9,"%.1f",ImGuiSliderFlags.AlwaysClamp)){prefs.Duration=dur;Changed();}
        if(ImGui.Button("Preview current draft"))Preview();
    }
}
