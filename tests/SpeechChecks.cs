using System.Numerics;
using SignalChat;

internal static class SpeechChecks {
    static void Check(bool ok,string test){
        if(!ok)throw new InvalidOperationException(test);
    }
    public static void Run(){
        foreach(var k in new[]{.72f,1,1.4f}){
            foreach(float y in new[]{160,420,795}){
                var tip=SymbolLayout.Tip(new(550,y),5,k);
                Check(tip.X==550 && Math.Abs(y-tip.Y-5*k)<.001f,"Symbol follows crown at constant screen spacing");
            }
        }
        var feed=new SpeechFeed();
        var source=new SpeechSource("Nearby Friend",34,false);
        var post=new Utterance(source,"Over here!",SpeechChannel.Tell,"TELL",1000);
        feed.Add(post,8,4.5f);
        var line=feed.Lines.Single();
        Check(!line.IsCurrent(source.Name,34,0) && line.Until==5500,"Start out of range");
        line.ObjectId=65;
        Check(line.IsCurrent(source.Name,34,65) && !line.IsCurrent(source.Name,35,65) &&
            !line.IsCurrent("Someone Else",34,65) && !line.IsCurrent(source.Name,34,66),"Permanent actor identity");
        Check(!(source with {World=0}).Matches(source.Name,0),"Bare display name stays on side");
        List<ArtRect> taken=[];
        var view=new ArtRect(new(5,5),new(1915,1075));
        Vector2 size=new(222,73),anchor=new(960,508);
        SpeechPlacement At(Vector2? p){
            Check(SpeechPlacement.TryPlace(view,taken,size,1,p,30,out var place),"Bubble placement");
            Check(view.Contains(place.Bounds) && taken.All(t=>!t.Touches(place.Bounds)),"No obstacle collisions");
            return place;
        }
        var far=At(null);
        Check(far.Tip==null && far.Box.Start.X>1400,"No tail on far speaker");
        taken.Add(far.Box);
        var second=At(null);Check(second.Tip==null && second.Box.End.X<500,"Balance floating sides");
        var near=At(anchor);
        Check(near.Tip==anchor && near.Box.Start.X==anchor.X+41,"Tip meets mouth, box clears face");
        var move=At(anchor+new Vector2(110,40));
        Check(move.Tip==near.Tip+new Vector2(110,40),"Move with speaker");
        Check(At(null).Tip==null && At(anchor).Tip==near.Tip && line.Until==5500,"Leave and return, same time");
        Check(At(new(1890,700)).Left && At(new(18,700)).Left==false,"Mirror by screen edge");
        taken.Add(near.Box);Check(At(anchor).Left,"Avoid occupied right shoulder");
        taken.Add(At(anchor).Bounds);Check(At(anchor).Tip==null,"Fall back if both shoulders occupied");
        Check(!SpeechPlacement.TryPlace(view,[view],size,1,null,20,out _),"No overdraw when crowded");
        Check(!SpeechPlacement.TryPlace(view,[],new(5000,9000),1,null,20,out _),"Oversized view rejected");
        feed.Trim(5499,8,SpeechChannel.All);
        Check(feed.Lines.Count==1 && line.CanAnchor(5499),"Attach until the last frame");
        feed.Trim(5500,8,SpeechChannel.All);Check(feed.Lines.Count==0 && !line.CanAnchor(5500),"No expired arrivals");
        feed.Add(post,8,6,65,1500);
        Check(!feed.Lines[0].CanAnchor(2499) && feed.Lines[0].CanAnchor(2500),"Demo attachment");
        feed.Add(post with {Text="Updated",Time=1500},8,4);
        Check(feed.Lines.Count==1 && feed.Lines[0].Post.Text=="Updated" && feed.Lines[0].ObjectId==65,"Refresh in place");
        feed.Add(post with {From=source with {World=13},Channel=SpeechChannel.Company},8,4);
        Check(feed.Lines.Count==2,"Equal names on separate worlds");
        feed.Trim(1800,8,SpeechChannel.Default);Check(feed.Lines.Count==0,"Private channels opt-in");
        for(uint i=1;i<=16;i++)feed.Add(post with {From=source with {World=i}},8,4);
        Check(feed.Lines.Count==8 && feed.Lines[0].Post.From.World==9,"Bounded speech");
        Check(SpeechFeed.Clean("  Hi\r\n  there\u0001  🦊  ")=="Hi there 🦊","Clean visible speech");
        Check(SpeechFeed.Clean(new string('Z',511)+"🦊").Length==511,"Unicode limit");
        Console.WriteLine("Shoulder tracking, incoming side boxes, reentry, identity, channel controls and expiry passed.");
    }
}
