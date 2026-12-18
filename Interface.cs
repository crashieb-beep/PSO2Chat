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
    IDalamudTextureWrap? Portrait(){
        if(!prefs.Portrait || !File.Exists(portrait))return null;
        try {return textures.GetFromFile(portrait).GetWrapOrDefault(null);}catch{return null;}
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
            Same();ImGui.TextDisabled(prefs.Snow && snow.Ready?"  Snowcloak online":"  Local studio");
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
        if(!prefs.Overlays){showing=null;upcoming.Clear();return;}
        long now=Environment.TickCount64;
        if(now-shownAt>prefs.Duration*1000)showing=null;
        if(showing==null && upcoming.TryDequeue(out var n)){showing=n;shownAt=now;}
        if(showing is not {} card)return;
        float time=(now-shownAt)/1000f;
        var view=ImGui.GetMainViewport();
        float k=Math.Min(prefs.Scale,Math.Min(view.Size.X/620f,view.Size.Y/480f));
        if(k<=0)return;
        var item=card.Item;bool cut=item.Mood>=0;
        Vector2 sz=new(590*k,((cut?180:0)+(item.Art==null?0:190))*k);
        var where=view.Pos+new Vector2((view.Size.X-sz.X)*.5f,Math.Min(view.Size.Y-sz.Y,view.Size.Y*prefs.Height));
        ImGui.SetNextWindowPos(where);ImGui.SetNextWindowSize(sz);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Vector2.Zero);
        bool visible=ImGui.Begin("###PSO2ChatCue",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoSavedSettings|
            ImGuiWindowFlags.NoInputs|ImGuiWindowFlags.NoNav|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoMove);
        ImGui.PopStyleVar();
        try{
            if(!visible)return;
            var p=ImGui.GetWindowPos()+new Vector2(5,4)*k;
            if(cut)CutIn.Draw(p,new Vector2(580,172)*k,card.Speaker,item.Text,item.Mood,time,prefs.Duration,card.Own?Portrait():null);
            if(item.Art is {} art){
                float alpha=Math.Clamp(Math.Min(time/.18f,(prefs.Duration-time)/.28f),0,1);
                var pos=p+new Vector2(110,(cut?180:0)+12*(1-alpha))*k;
                Paint(art,pos,new Vector2(360,180)*k,alpha);
            }
        }finally{ImGui.End();}
    }
    void CardView(Card c,int i){
        ImGui.PushID(i);
        ImGui.TextColored(c.Own?Cyan:Amber,c.Speaker);Same();ImGui.TextDisabled(c.Path);
        if(!c.Own){
            Same();if(ImGui.SmallButton(muted.Contains(c.Speaker)?"Unmute":"Mute")){
                if(!muted.Add(c.Speaker)){muted.Remove(c.Speaker);}else{
                    upcoming.Clear();if(showing?.Speaker==c.Speaker)showing=null;
                }
            }
        }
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
            if(ImGui.BeginChild("##feed",new(0,Math.Max(142,room-6*ImGui.GetFrameHeightWithSpacing()-35)),true)){
                if(feed.Count==0){
                    ImGui.Spacing();ImGui.TextWrapped("Try a cut-in or choose a symbol. Preview stays on this screen.");
                    ImGui.TextDisabled("Messages disappear when you log out.");
                }
                for(int i=0;i<feed.Count;i++)CardView(feed[i],i);
                if(scroll){ImGui.SetScrollHereY(1);scroll=false;}
            }ImGui.EndChild();
            ImGui.SetNextItemWidth(-1);ImGui.InputTextWithHint("##line","Write a message",ref draft,Protocol.MaxText+1);
            ImGui.SetNextItemWidth(145);
            if(ImGui.BeginCombo("##mood",mood>=0?CutIn.Moods[mood]:"Text only")){
                for(int i=-1;i<CutIn.Moods.Length;i++)if(ImGui.Selectable(i<0?"No cut-in":CutIn.Moods[i],mood==i))mood=i;
                ImGui.EndCombo();
            }
            Same();if(ImGui.Button(selected==null?"Choose a symbol":"Remove symbol")){if(selected!=null)selected=null;else tab=1;}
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
                if(ImGui.IsItemClicked())selected=selected?.Key==a.Key?null:a;
                QuickPost(a);
                ImGui.PopID();ImGui.Spacing();
            }
            if(!AllImages().Any())ImGui.TextWrapped("Import a favorite or save pictures you receive. Click a thumbnail to attach it.");
        }ImGui.EndChild();
    }
    void Options(){
        Header("SHARING");
        bool snowOn=prefs.Snow,cues=prefs.Cues;
        if(ImGui.Checkbox("Snowcloak extension",ref snowOn)){prefs.Snow=snowOn;Changed();}
        ImGui.TextWrapped("Only Share publishes. All eligible pairs can receive your latest visual and text, including group pairs. Never send secrets. Recipients need PSO2 Chat and permission to receive extensions.");
        ImGui.TextColored(Amber,snow.Status);
        if(ImGui.Checkbox("Receive visible chat cues from synced players",ref cues)){prefs.Cues=cues;Changed();}
        ImGui.TextWrapped("Copy a cue and paste it into party, tell or say. Everyone in that channel sees the text. Effects require PSO2 Chat, this option, and a nearby sender handled by a supported sync plugin.");
        for(int i=0;i<providerIds.Length;i++){ImGui.TextDisabled(providerIds[i]+"    /    "+providerStatus[i]);}
        ImGui.Separator();Header("RECENT PICTURES");
        bool cache=prefs.Remember;
        if(ImGui.Checkbox("Keep up to 24 recent pictures on this PC",ref cache)){prefs.Remember=cache;Changed();}
        Same();if(ImGui.Button("Clear recent")){if(selected!=null && recent.Contains(selected))selected=null;recent.Clear();Changed();}
        ImGui.TextDisabled("Saved pictures are separate. Switching this off keeps recent pictures in memory only.");
        ImGui.Separator();Header("DISPLAY");
        bool fx=prefs.Overlays,own=prefs.Portrait;
        float sc=prefs.Scale,dur=prefs.Duration,h=prefs.Height;
        if(ImGui.Checkbox("Show pop-ups",ref fx)){prefs.Overlays=fx;Changed();}
        Same();if(ImGui.Checkbox("Use local portrait.png for my cut-ins",ref own)){prefs.Portrait=own;Changed();}
        if(ImGui.Button("Copy portrait path")){ImGui.SetClipboardText(portrait);notice="Copied local PNG path. Images stay on your PC.";}
        Same();ImGui.TextDisabled("The illustrated face shows on other clients.");
        if(ImGui.SliderFloat("Scale",ref sc,.65f,1.6f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Scale=sc;Changed();}
        if(ImGui.SliderFloat("Vertical position",ref h,.03f,.85f,"%.2f",ImGuiSliderFlags.AlwaysClamp)){prefs.Height=h;Changed();}
        if(ImGui.SliderFloat("Seconds",ref dur,2,9,"%.1f",ImGuiSliderFlags.AlwaysClamp)){prefs.Duration=dur;Changed();}
        if(ImGui.Button("Preview current draft"))Preview();
    }
}

