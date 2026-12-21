using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace SignalChat;

public sealed partial class Plugin
{
    // All coordinates are ImGui desktop coordinates. Never hold an actor or addon across frames.
    readonly record struct PinnedSymbol(Card Card,long Start,long Duration);
    PinnedSymbol? ownSymbol;
    readonly record struct ArtPost(Card Card, ImTextureID Texture, float Alpha, long Start);
    static readonly string[] ChatPanels = ["ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3", "ChatLog"];
    readonly List<ArtRect> occupied = new(22);
    readonly List<ArtPost> artPosts = new(8);
    readonly List<ArtPost> dockPosts = new(8);
    ArtRect artView;

    void SymbolOptions()
    {
        bool bubbles = prefs.SymbolBubbles, dock = prefs.SymbolDock;
        if (ImGui.Checkbox("Symbol Art above the speaker", ref bubbles)) { prefs.SymbolBubbles = bubbles; Changed(); }
        if (bubbles)
        {
            float gap = prefs.SymbolGap;
            if (ImGui.SliderFloat("Gap above head", ref gap, 0f, 40f, "%.0f px", ImGuiSliderFlags.AlwaysClamp))
            { prefs.SymbolGap = gap; Changed(); }
        }
        if (ImGui.Checkbox("Show Symbol Art alongside the game chat log", ref dock)) { prefs.SymbolDock = dock; Changed(); }
        if (inlineHandler != null)
        {
            bool inline = prefs.InlineArt;
            if (ImGui.Checkbox("Show Symbol Art inside FFXIV chat (experimental)", ref inline))
            {
                prefs.InlineArt = inline;
                if (!inline) ClearInlineArt();
                Changed();
            }
            if (inline) ImGui.TextWrapped("New pictures reserve four lines beneath a local [Symbol Art] link. Click it for a larger view. Leave the side preview on as a fallback.");
        }
        else ImGui.TextDisabled("Inline images unavailable for this build. The side preview is available.");
        ImGui.TextWrapped("Pictures remain in PSO2 Chat history after the pop-ups fade.");
    }

    void BeginSymbols()
    {
        artPosts.Clear();
        dockPosts.Clear();
        occupied.Clear();
    }
    void ShowSymbol(Card card, long start, float t, float life)
    {
        if ((!prefs.SymbolBubbles && !prefs.SymbolDock) || t < 0 || t >= life || card.Item.Art is not {} art ||
            (!card.Own && muted.Contains(card.Speaker))) return;
        var handle = Texture(art);
        if (handle.Handle == 0) return;
        float opacity = Math.Clamp(Math.Min(t / .12f, (life-t) / .25f), 0, 1);
        var post = new ArtPost(card, handle, opacity, start);
        // Newest first even when a vacated slot has been reused.
        int i = 0;
        while (i < artPosts.Count && artPosts[i].Start > post.Start) i++;
        artPosts.Insert(i, post);
    }

    void EndSymbols()
    {
        if (game.GameUiHidden) return;
        DrawInlineArt();
        if (artPosts.Count == 0 && speech.Lines.Count == 0) return;
        var view = ImGui.GetMainViewport();
        artView = new(view.Pos + new Vector2(6), view.Pos + view.Size - new Vector2(6));
        if (artView.Size.X < 220 || artView.Size.Y < 160) return;
        float scale = Math.Clamp(view.Size.Y / 1080f * prefs.Scale, .72f, 1.4f);
        // Visible tabs may have been split off by the player. Keep all of their text unobstructed.
        ArtRect? main = null;
        foreach (var name in ChatPanels)
        {
            var a = game.GetAddonByName(name, 1);
            if (a.IsNull || !a.IsReady || !a.IsVisible) continue;
            Vector2 pos = view.Pos + a.Position, size = a.ScaledSize;
            if (!(size.X > 30 && size.Y > 10 && size.X <= 2*view.Size.X && size.Y <= 2*view.Size.Y)) continue;
            var rect = new ArtRect(pos, pos+size);
            if (!artView.Touches(rect,0)) continue;
            occupied.Add(rect);
            main ??= rect;
        }
        // Reserve local bubbles before trying to fit the chat strip or any other posts.
        DrawOwnOverhead(ImGui.GetForegroundDrawList(),scale);
        var draw = ImGui.GetBackgroundDrawList();
        if (prefs.SymbolDock && main is {} panel)
        {
            foreach (var post in artPosts)
                if (!inlineVisible.Contains(post.Card)) dockPosts.Add(post);
            if (dockPosts.Count != 0) DockSymbols(draw, panel, scale);
        }
        // Speech reserves its crown pointer first so a simultaneous picture
        // cannot push it to a detached side slot.
        if (speech.Lines.Count != 0) DrawSpeech(draw, scale);
        if (prefs.SymbolBubbles) DrawActorSymbols(draw, scale);
    }

    void DrawActorSymbols(ImDrawListPtr draw, float scale)
    {
        foreach (var post in artPosts)
        {
            var card = post.Card;
            if(card.Own)continue;
            var who = card.ObjectId == 0 ? null : actors.SearchById(card.ObjectId) as IPlayerCharacter;
            if (who == null || !who.IsValid() || (card.ObjectId != 0 && who.GameObjectId != card.ObjectId) ||
                (card.World != 0 && who.HomeWorld.RowId != card.World) ||
                (!who.IsTargetable || who.Name.TextValue != card.Speaker)) continue;
            if (ProjectCrown(who, false, out _, out _) is not {} screen) continue;
            ActorSymbol(draw, post, SymbolLayout.Tip(screen, prefs.SymbolGap, scale), scale);
        }
    }

    static Vector2 TileSize(SymbolArt art)
    {
        float aspect=(float)art.Width/art.Height;
        return new(Math.Clamp(105*aspect+16,128,202),Math.Min(105,186/aspect)+33);
    }

    // One projected point for local speech, world speech and Symbol Art.
    // Only the local player can use a height estimate during a redraw.
    Vector2? ProjectCrown(IPlayerCharacter who,bool local,out Vector3 crown,out float height)
    {
        if(!PlayerCrown(who,out crown,out height)){
            if(!local || !who.IsValid() || who.Address==0)return null;
            crown=who.Position+Vector3.UnitY*(height+.04f);
        }
        if(!float.IsFinite(crown.LengthSquared()) ||
           !game.WorldToScreen(crown,out var p,out var inView) || !inView ||
           !float.IsFinite(p.X) || !float.IsFinite(p.Y))return null;
        return p;
    }

    void DrawOwnOverhead(ImDrawListPtr draw,float scale)
    {
        if(actors.LocalPlayer is not {} me)return;
        long now=Environment.TickCount64;
        SpeechLine? line=null;
        foreach(var entry in speech.Lines)
            if(entry.Post.From.Local && now<entry.Until && (entry.Post.Channel&EnabledSpeech)!=0 &&
               entry.Post.From.Matches(me.Name.TextValue,me.HomeWorld.RowId)){
                line=entry;
                break;
            }
        ArtPost? picture=null;
        if(prefs.SymbolBubbles)
            foreach(var post in artPosts)
                if(post.Card.Own && post.Card.World==me.HomeWorld.RowId && post.Card.Speaker==me.Name.TextValue){
                    picture=post;
                    break;
                }
        if(line==null && picture==null)return;
        var metrics=line==null ? default : SpeechDisplay.Measure(line,artView,scale);
        Vector2 artSize=picture is {} tile ? TileSize(tile.Card.Item.Art!) : Vector2.Zero;
        var column=OwnColumn.Place(artView,ProjectCrown(me,true,out _,out _),metrics.Size,artSize,scale,
            line!=null ? SpeechPlacement.HeadGap : prefs.SymbolGap);
        if(column.Text is {} box && line!=null){
            var place=new SpeechPlacement(box,column.Tip,false);
            occupied.Add(place.Bounds);
            SpeechDisplay.Paint(draw,line,now,metrics,place,column.Scale);
            NotifyLine(line);
        }
        if(column.Art is {} rect && picture is {} image){
            float k=column.Scale;
            if(column.Text==null && column.Tip is {} tip){
                float center=Math.Clamp(tip.X,rect.Start.X+16*k,rect.End.X-16*k);
                draw.AddTriangleFilled(new(center-9*k,rect.End.Y-k),new(center+9*k,rect.End.Y-k),
                    tip,ArtInk(0xffffdf89,image.Alpha));
                occupied.Add(new(Vector2.Min(rect.Start,tip),Vector2.Max(rect.End,tip)));
            }else occupied.Add(rect);
            ArtTile(draw,image,rect,k);
            MarkSpeakerArt(image);
        }
    }

    bool Space(ArtRect rect)
    {
        if (rect.Start.X < artView.Start.X || rect.Start.Y < artView.Start.Y ||
            rect.End.X > artView.End.X || rect.End.Y > artView.End.Y) return false;
        foreach (var other in occupied)
            if (other.Touches(rect)) return false;
        return true;
    }

    void DockSymbols(ImDrawListPtr draw, ArtRect panel, float scale)
    {
        // A click-through strip follows resizing and moving the log. It adds no native messages.
        int count = dockPosts.Count;
        for (int cols = Math.Min(count, 4); cols > 0; cols--)
        {
            int rows = (count + cols - 1) / cols;
            float k = Math.Clamp(panel.Size.X / (122*cols), .68f*scale, (count<=2 ? 1.45f : 1f)*scale);
            var step = new Vector2(122, 91)*k;
            var size = new Vector2(cols,rows)*step;
            if (size.X > artView.Size.X || size.Y > artView.Size.Y) continue;
            float x = Math.Clamp(panel.Start.X, artView.Start.X, artView.End.X-size.X);
            float y = Math.Clamp(panel.Start.Y, artView.Start.Y, artView.End.Y-size.Y);
            ReadOnlySpan<Vector2> choices = [new(x,panel.Start.Y-size.Y-7), new(panel.End.X+7,y),
                new(panel.Start.X-size.X-7,y), new(x,panel.End.Y+7)];
            foreach (var origin in choices)
            {
                var strip = new ArtRect(origin,origin+size);
                if (!Space(strip)) continue;
                occupied.Add(strip);
                for (int i=0;i<count;i++)
                {
                    var p = origin + new Vector2(i%cols, i/cols)*step;
                    ArtTile(draw,dockPosts[i],new(p,p+step-new Vector2(5*k)),k);
                }
                return;
            }
        }
    }

    void ActorSymbol(ImDrawListPtr draw, ArtPost post, Vector2 tip, float scale)
    {
        var size = TileSize(post.Card.Item.Art!)*scale;
        float gap = 16*scale;
        if (size.X > artView.Size.X || size.Y > artView.Size.Y) return;
        float x = Math.Clamp(tip.X-size.X/2,artView.Start.X,artView.End.X-size.X);
        float y = Math.Clamp(tip.Y-size.Y*.6f,artView.Start.Y,artView.End.Y-size.Y);
        ReadOnlySpan<Vector2> choices = [new(x,tip.Y-size.Y-gap),new(tip.X+gap,y),new(tip.X-gap-size.X,y),
            new(tip.X+gap,tip.Y-size.Y-gap),new(tip.X-size.X-gap,tip.Y-size.Y-gap)];
        foreach (var p in choices)
        {
            var rect = new ArtRect(p,p+size);
            if (!Space(rect)) continue;
            var edge = Vector2.Clamp(tip,rect.Start+new Vector2(12*scale),rect.End-new Vector2(12*scale));
            var direction = Vector2.Normalize(tip-edge);
            var normal = new Vector2(direction.Y,-direction.X)*13*scale;
            var ink = ArtInk(post.Card.Own ? 0xffffdf89 : 0xff96dfff,post.Alpha);
            if (Space(new(Vector2.Min(tip,edge),Vector2.Max(tip,edge))))
                draw.AddTriangleFilled(edge-normal,edge+normal,tip,ink);
            occupied.Add(rect);
            ArtTile(draw,post,rect,scale);
            MarkSpeakerArt(post);
            return;
        }
    }
    void MarkSpeakerArt(ArtPost post)
    {
        var card=post.Card;
        if (!prefs.ReplaceNative || !prefs.SymbolBubbles || bubbleEvents==null || post.Alpha<1f/255 ||
            string.IsNullOrEmpty(card.ChannelCueId) || (!card.Own && muted.Contains(card.Speaker))) return;
        if (nativeMatches.PaintCue(card.ChannelCueId,card.Speaker,card.World,card.Own,speechFrame,EnabledSpeech&card.Scope))
            lastOverlay=Environment.TickCount64;
    }
    static uint ArtInk(uint color, float alpha) => (color & 0xffffffu) | ((uint)((color >> 24)*alpha)<<24);
    static void ArtTile(ImDrawListPtr d, ArtPost post, ArtRect r, float k)
    {
        uint Color(uint value) => ArtInk(value,post.Alpha);
        uint accent = Color(post.Card.Own ? 0xffffdf89 : 0xff96dfff);
        d.AddRectFilled(r.Start+new Vector2(1,3),r.End+new Vector2(1,3),Color(0x6c080603),9*k);
        d.AddRectFilled(r.Start,r.End,Color(0xf226180c),9*k);
        d.AddRect(r.Start,r.End,accent,9*k,ImDrawFlags.None,Math.Max(1,1.6f*k));
        var art = post.Card.Item.Art!;
        var box = r.Size-new Vector2(12,27)*k;
        var size = new Vector2(art.Width,art.Height)*Math.Min(box.X/art.Width,box.Y/art.Height);
        var p = r.Start+new Vector2(6,6)*k+(box-size)/2;
        d.AddImage(post.Texture,p,p+size,Vector2.Zero,Vector2.One,Color(0xffffffff));
        var text = post.Card.Speaker;
        float length = Math.Max(1,ImGui.CalcTextSize(text).X);
        float fontSize = Math.Min(14*k, (r.Size.X-10*k)*ImGui.GetFontSize()/length);
        d.AddText(ImGui.GetFont(),fontSize,new Vector2((r.Start.X+r.End.X-length*fontSize/ImGui.GetFontSize())/2,
            r.End.Y-11*k-fontSize/2),accent,text,0);
    }
}
