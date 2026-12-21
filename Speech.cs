using System.Numerics;
using System.Text;
namespace SignalChat;

[Flags]
internal enum SpeechChannel {
    None=0, Nearby=1, Group=2, Company=4, Linkshell=8, Tell=16, Plugin=32, Network=64,
    All=Nearby|Group|Company|Linkshell|Tell|Plugin|Network, Default=All
}

internal readonly record struct SpeechSource(string Name,uint World,bool Local) {
    public bool Matches(string name,uint world)=>World!=0 && World==world && Name==name;
}

internal readonly record struct Utterance(SpeechSource From,string Text,SpeechChannel Channel,string Label,long Time,long NativeId=0,long AudioSession=0);

internal sealed class SpeechLine(Utterance post,long until,long detachedUntil) {
    public readonly Utterance Post=post;
    public readonly long Until=until;
    public readonly long DetachedUntil=detachedUntil;
    // An ID is only a hint. Never store an actor, nameplate or draw object here.
    public bool Notified { get; set; }
    public long DrawFrame { get; set; }
    public ulong ObjectId;
    public bool CanAnchor(long now)=>now>=DetachedUntil && now<Until;
    public bool IsCurrent(string name,uint world,ulong id)=>
        id!=0 && id!=0xe0000000 && ObjectId==id && Post.From.Matches(name,world);
}

internal sealed class SpeechFeed {
    public readonly List<SpeechLine> Lines=new(8);
    // Standard chat channels do not reliably populate SourceKind. Use the
    // original game payload before any cosmetic name replacements.
    public static bool IsOwn(bool outgoingTell,bool incomingTell,string me,uint myWorld,
                             string originalName,uint world,bool hasPayload,bool localEcho=false){
        if(incomingTell)return false;
        if(outgoingTell)return true;
        if(me.Length==0)return false;
        // Some local echoes omit the sender or the home world. An explicit
        // local source can fill in missing data, never contradict a known name
        // or world. Incoming tells and unidentified remote lines stay remote.
        if(localEcho && myWorld!=0 && (world==0 || world==myWorld) &&
           (originalName.Length==0 || originalName==me))return true;
        if(!string.Equals(me,originalName,StringComparison.Ordinal))return false;
        return !hasPayload || (myWorld!=0 && world==myWorld);
    }

    public static string Clean(string text,int limit=512){
        var sb=new StringBuilder(Math.Min(text.Length,limit));
        foreach(var rune in text.EnumerateRunes()){
            if(sb.Length+rune.Utf16SequenceLength>limit)break;
            if(Rune.IsWhiteSpace(rune)){
                if(sb.Length>0 && sb[^1]!=' ')sb.Append(' ');
            }else if(Rune.GetUnicodeCategory(rune) is not
                (System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.PrivateUse))sb.Append(rune);
        }
        return sb.ToString().TrimEnd();
    }

    public void Trim(long now,int slots,SpeechChannel channels){
        for(int i=Lines.Count-1;i>=0;i--){
            var line=Lines[i];
            if(line.Until<=now || (channels&line.Post.Channel)==0)Lines.RemoveAt(i);
        }
        while(Lines.Count>Math.Max(0,slots)){
            int first=Lines.FindIndex(line=>!line.Post.From.Local);
            Lines.RemoveAt(first<0?0:first);
        }
    }

    public void Add(Utterance post,int slots,float seconds,ulong id=0,int demoDelay=0){
        if(post.Text.Length==0 || post.From.Name.Length==0 || slots<1)return;
        var until=post.Time+(long)(1000*Math.Clamp(Math.Max(seconds,2.5f+post.Text.Length/21f),2f,14f));
        int index=Lines.FindIndex(x=>post.From.Local?x.Post.From.Local:x.Post.From==post.From);
        if(index>=0){
            if(id==0)id=Lines[index].ObjectId;
            Lines.RemoveAt(index);
        }
        while(Lines.Count>=slots){
            int first=Lines.FindIndex(line=>!line.Post.From.Local);
            if(first<0)return;
            Lines.RemoveAt(first);
        }
        Lines.Add(new SpeechLine(post,until,post.Time+demoDelay){ObjectId=id});
    }
}

internal readonly record struct ArtRect(Vector2 Start, Vector2 End)
{
    public Vector2 Size => End - Start;
    public bool Touches(ArtRect b, float pad = 5) =>
        Start.X < b.End.X + pad && End.X > b.Start.X - pad &&
        Start.Y < b.End.Y + pad && End.Y > b.Start.Y - pad;
    public bool Contains(ArtRect b)=>b.Start.X>=Start.X && b.Start.Y>=Start.Y && b.End.X<=End.X && b.End.Y<=End.Y;
}

// A floating box has no tip. A side box has a short triangular pointer that
// is checked together with the text against cut-ins, pictures and the game log.
internal readonly record struct SpeechPlacement(ArtRect Box,Vector2? Tip,bool Left,bool Overhead=false){
    public const float HeadGap=5;

    // Side placements move the box without changing which point it tracks.
    public static bool TryPlace(ArtRect view,List<ArtRect> reserved,Vector2 size,float scale,
        Vector2? crown,float radius,out SpeechPlacement result){
        if(crown is {} p && (!float.IsFinite(p.LengthSquared()) || p.X<view.Start.X || p.X>view.End.X ||
                             p.Y<view.Start.Y || p.Y>view.End.Y))crown=null;
        return Above(view,reserved,size,scale,crown,out result) ||
               SideOrFloating(view,reserved,size,scale,crown,radius,out result);
    }

    public static bool Above(ArtRect view,List<ArtRect> reserved,Vector2 size,float scale,Vector2? crown,
                             out SpeechPlacement result){
        result=default;
        if(crown is not {} p || !float.IsFinite(p.LengthSquared()) ||
           !(scale>0 && size.X>0 && size.Y>0 && size.X<view.Size.X && size.Y<view.Size.Y))return false;
        var tip=SymbolLayout.Tip(p,HeadGap,scale);
        float x=Math.Clamp(tip.X-size.X/2,view.Start.X,view.End.X-size.X);
        var start=new Vector2(x,tip.Y-17*scale-size.Y);
        var candidate=new SpeechPlacement(new(start,start+size),tip,false,true);
        if(!view.Contains(candidate.Bounds))return false;
        foreach(var rect in reserved)if(rect.Touches(candidate.Bounds))return false;
        result=candidate;
        return true;
    }
    public ArtRect Bounds=>Tip is {} p ? new(Vector2.Min(Box.Start,p),Vector2.Max(Box.End,p)):Box;

    public static bool SideOrFloating(ArtRect view,List<ArtRect> reserved,Vector2 size,float scale,
        Vector2? crown,float radius,out SpeechPlacement result){
        result=default;
        if(!(size.X>0 && size.Y>0 && scale>0 && size.X<=view.Size.X && size.Y<=view.Size.Y))return false;
        if(crown is {} point){
            var tip=SymbolLayout.Tip(point,HeadGap,scale);
            for(int pass=0;pass<4;pass++){
                bool left=(pass&1)!=0;
                float sign=left?-1:1;
                float x=tip.X+sign*(radius+11*scale)-(left?size.X:0);
                float y=tip.Y-size.Y-(pass<2?23:9)*scale;
                var origin=new Vector2(x,y);
                var test=new SpeechPlacement(new(origin,origin+size),tip,left);
                var bounds=test.Bounds;
                if(!view.Contains(bounds))continue;
                bool clear=true;
                foreach(var other in reserved)if(other.Touches(bounds)){clear=false;break;}
                if(clear){result=test;return true;}
            }
        }
        // Prefer the less crowded side. Skip occupied rows instead of overlaying
        // a portrait, chat tab, or a second floating message.
        float margin=Math.Min(24*scale,Math.Max(0,(view.Size.X-size.X)/2));
        float start=view.Start.Y+Math.Min(view.Size.Y*.14f,Math.Max(0,view.Size.Y-size.Y));
        float best=float.PositiveInfinity;
        for(int pass=0;pass<2;pass++){
            bool left=pass==1;
            float x=left?view.Start.X+margin:view.End.X-size.X-margin;
            float y=start;
            for(int row=0;row<=reserved.Count && y<best && y+size.Y<=view.End.Y;row++){
                var box=new ArtRect(new(x,y),new(x+size.X,y+size.Y));
                float next=y;
                foreach(var other in reserved)
                    if(box.Touches(other,7))next=Math.Max(next,other.End.Y+Math.Max(9,12*scale));
                if(next==y){result=new(box,null,left);best=y;break;}
                y=next;
            }
        }
        return float.IsFinite(best);
    }
}

internal static class SymbolLayout {
    public static Vector2 Tip(Vector2 projectedCrown,float gap,float scale)=>
        projectedCrown-new Vector2(0,Math.Clamp(gap,0,40)*scale);
}

// Only the local speaker gets this lane. Reserve it before laying out
// other speakers and dock tiles. Existing obstacles cannot evict the owner.
internal readonly record struct OwnColumn(ArtRect? Text,ArtRect? Art,Vector2? Tip,float Scale){
    public static OwnColumn Place(ArtRect view,Vector2? crown,Vector2 text,Vector2 art,float scale,float gap){
        bool hasText=text.X>0 && text.Y>0, hasArt=art.X>0 && art.Y>0;
        if(!hasText && !hasArt)return default;
        float separation=hasText && hasArt ? 7 : 0;
        float total=text.Y+separation+art.Y;
        float maxWidth=Math.Max(text.X,art.X);
        var visible=crown is {} pos && pos.X>=view.Start.X && pos.X<=view.End.X &&
            pos.Y>=view.Start.Y && pos.Y<=view.End.Y;
        float x=visible?crown!.Value.X:(view.Start.X+view.End.X)*.5f;
        float tipY=visible?SymbolLayout.Tip(crown!.Value,gap,scale).Y:view.Start.Y;
        float k=Math.Min(scale,Math.Min((view.Size.X-2)/maxWidth,(view.Size.Y-2)/total));
        if(!(k>0))return default;
        // When zoomed in, shrink a little before pinning the column to
        // the upper edge. Never point at a face that cannot be projected.
        float room=tipY-view.Start.Y;
        float fit=room/(total+15);
        if(fit<k)k=Math.Min(k,Math.Max(.76f*scale,fit));
        bool tail=visible && room>=total*k+6*k;
        float baseY=tail?Math.Max(view.Start.Y+total*k,tipY-15*k):view.Start.Y+total*k;
        if(!visible)baseY+=Math.Min(18*k,view.End.Y-baseY);
        float Center(float width)=>Math.Clamp(x-width/2,view.Start.X,view.End.X-width);
        ArtRect? speech=null,picture=null;
        if(hasText){
            var a=new Vector2(Center(text.X*k),baseY-text.Y*k);
            speech=new(a,a+text*k);
            baseY=a.Y-separation*k;
        }
        if(hasArt){
            var a=new Vector2(Center(art.X*k),Math.Max(view.Start.Y,baseY-art.Y*k));
            picture=new(a,a+art*k);
        }
        return new(speech,picture,tail?new Vector2(x,tipY):null,k);
    }
}
