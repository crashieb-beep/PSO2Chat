using System.Numerics;
using System.Text;
namespace SignalChat;

[Flags]
internal enum SpeechChannel {
    None=0, Nearby=1, Group=2, Company=4, Linkshell=8, Tell=16, Plugin=32,
    Default=Nearby|Plugin, All=Nearby|Group|Company|Linkshell|Tell|Plugin
}

internal readonly record struct SpeechSource(string Name,uint World,bool Local) {
    public bool Matches(string name,uint world)=>World!=0 && World==world && Name==name;
}

internal readonly record struct Utterance(SpeechSource From,string Text,SpeechChannel Channel,string Label,long Time);

internal sealed class SpeechLine(Utterance post,long until,long detachedUntil) {
    public readonly Utterance Post=post;
    public readonly long Until=until;
    public readonly long DetachedUntil=detachedUntil;
    // An ID is only a hint. Never store an actor, nameplate or draw object here.
    public ulong ObjectId;
    public bool CanAnchor(long now)=>now>=DetachedUntil && now<Until;
    public bool IsCurrent(string name,uint world,ulong id)=>
        id!=0 && id!=0xe0000000 && ObjectId==id && Post.From.Matches(name,world);
}

internal sealed class SpeechFeed {
    public readonly List<SpeechLine> Lines=new(8);
    public static string Clean(string text){
        var sb=new StringBuilder(Math.Min(text.Length,512));
        foreach(var rune in text.EnumerateRunes()){
            if(sb.Length+rune.Utf16SequenceLength>512)break;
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
        if(Lines.Count>slots)Lines.RemoveRange(0,Lines.Count-slots);
    }

    public void Add(Utterance post,int slots,float seconds,ulong id=0,int demoDelay=0){
        if(post.Text.Length==0 || post.From.Name.Length==0 || slots<1)return;
        var until=post.Time+(long)(1000*Math.Clamp(Math.Max(seconds,2.5f+post.Text.Length/21f),2f,14f));
        int index=Lines.FindIndex(x=>x.Post.From==post.From);
        if(index>=0){
            if(id==0)id=Lines[index].ObjectId;
            Lines.RemoveAt(index);
        }
        while(Lines.Count>=slots)Lines.RemoveAt(0);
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

// A floating box has no tip. A shoulder box has a short triangular pointer that
// is checked together with the text against cut-ins, pictures and the game log.
internal readonly record struct SpeechPlacement(ArtRect Box,Vector2? Tip,bool Left){
    public ArtRect Bounds=>Tip is {} p ? new(Vector2.Min(Box.Start,p),Vector2.Max(Box.End,p)):Box;

    public static bool TryPlace(ArtRect view,List<ArtRect> reserved,Vector2 size,float scale,
        Vector2? shoulder,float radius,out SpeechPlacement result){
        result=default;
        if(!(size.X>0 && size.Y>0 && scale>0 && size.X<=view.Size.X && size.Y<=view.Size.Y))return false;
        if(shoulder is {} point){
            for(int pass=0;pass<4;pass++){
                bool left=(pass&1)!=0;
                float sign=left?-1:1;
                Vector2 tip=point;
                float x=tip.X+sign*(radius+11*scale)-(left?size.X:0);
                float y=tip.Y-size.Y-(pass<2?23:42)*scale;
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
