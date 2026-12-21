using System.Numerics;
using SignalChat;

internal static class SpeechChecks {
    static void Check(bool ok,string test){
        if(!ok)throw new InvalidOperationException(test);
    }
    static void CheckWrapping(){
        static float Measure(string s)=>s.Sum(ch=>ch=='W'?3:1);
        static void Wrapped(string text,float width,string expected){
            var wrapped=BalloonText.Wrap(text,width,Measure,out int rows);
            Check(wrapped==expected && rows==expected.Split('\n').Length,"Wrap "+text+" at "+width);
        }
        Wrapped("",7,"");
        Wrapped("Go north",8,"Go north");
        Wrapped("Go north now",9,"Go north\nnow");
        Wrapped("WiiiW",5,"Wii\niW");
        // Even a glyph wider than a line must be emitted intact and make progress.
        string[] clusters=["é","e\u0301","🦊","👍🏽","👩\u200D🚀","🇯🇵","海"];
        Wrapped(string.Concat(clusters),1,string.Join('\n',clusters));
        string longLine=string.Concat(Enumerable.Repeat("e\u0301🦊海",409))+"End";
        Check(longLine.Length==2048 && SpeechFeed.Clean(longLine+"!",2048)==longLine,"Native chat limit");
        var lines=BalloonText.Wrap(longLine,11,Measure,out var count).Split('\n');
        Check(count==lines.Length && count>100 && string.Concat(lines)==longLine &&
            lines.All(s=>s.Length>0 && Measure(s)<=11 && !char.IsLowSurrogate(s[0]) && s[0]!='\u0301'),
            "Long unbroken chat keeps every grapheme and respects the measured width");
        Console.WriteLine("Word breaks, variable glyph widths, composed emoji and long native messages passed.");
    }

    static void CheckOwnership(){
        const string me="Local Player";
        Check(SpeechFeed.IsOwn(true,false,me,34,"Tell Recipient",87,true),"Outgoing tell uses the local speaker");
        Check(!SpeechFeed.IsOwn(false,true,me,34,me,34,true) &&
            !SpeechFeed.IsOwn(false,true,me,34,me,0,false),"Incoming tell cannot claim local speech");
        Check(SpeechFeed.IsOwn(false,false,me,34,me,34,true) &&
            SpeechFeed.IsOwn(false,false,me,34,me,0,false),"Exact home world or plain original name");
        Check(!SpeechFeed.IsOwn(false,false,me,34,me,35,true) &&
            !SpeechFeed.IsOwn(false,false,me,34,me,0,true) &&
            !SpeechFeed.IsOwn(false,false,me,0,me,0,true),"A player payload requires matching known worlds");
        Check(!SpeechFeed.IsOwn(false,false,me,34,"Other Player",34,true) &&
            !SpeechFeed.IsOwn(false,false,me,34,"Local Player II",0,false) &&
            !SpeechFeed.IsOwn(false,false,"",0,"",0,false),"No partial or absent sender matches");

        Check(SpeechFeed.IsOwn(false,false,me,34,"",0,false,true) &&
              SpeechFeed.IsOwn(false,false,me,34,me,0,true,true),"Explicit local echo fills missing sender data");
        Check(!SpeechFeed.IsOwn(false,true,me,34,"",0,false,true) &&
              !SpeechFeed.IsOwn(false,false,me,34,me,35,true,true) &&
              !SpeechFeed.IsOwn(false,false,me,34,"Someone Else",0,false,true) &&
              !SpeechFeed.IsOwn(false,false,me,34,"",0,false,false),"Never guess a conflicting or unknown source");
        var feed=new SpeechFeed();
        var local=new Utterance(new(me,34,true),"My line",SpeechChannel.Nearby,"SAY",1000);
        var remote=local with {From=new(me,35,false),Text="Other world"};
        feed.Add(remote,1,6);
        feed.Add(local,1,6,65);
        feed.Add(remote,1,6);
        Check(feed.Lines.Single().Post==local,"Owner takes and keeps the last slot");
        for(uint i=35;i<=44;i++)feed.Add(remote with {From=new(me,i,false)},3,6);
        Check(feed.Lines.Count==3 && feed.Lines.Any(x=>x.Post==local) &&
            feed.Lines.Select(x=>x.Post.From.World).SequenceEqual(new uint[]{34,43,44}),"Crowd evicts oldest remote only");
        feed.Trim(1300,1,SpeechChannel.All);
        Check(feed.Lines.Single().Post==local,"Reduced slots preserve own line");
        var updated=local with {Channel=SpeechChannel.Tell,Label="TELL",Text="New line",Time=1400};
        feed.Add(updated,3,6);
        Check(feed.Lines.Single().Post==updated && feed.Lines[0].IsCurrent(me,34,65),"One owner across channels");
        feed.Trim(1500,3,SpeechChannel.All&~SpeechChannel.Tell);
        Check(feed.Lines.Count==0,"Channel filter still applies to local tells");
        feed.Add(local,1,6);
        feed.Trim(7000,1,SpeechChannel.All);
        Check(feed.Lines.Count==0,"Priority ends at expiry");
        Console.WriteLine("Tell direction, native sender identity, local priority and channel changes passed.");
    }

    static void CheckOwnColumn(){
        Vector2 text=new(344,90),art=new(216,135);
        static float CenterX(ArtRect r)=>(r.Start.X+r.End.X)/2;
        static bool Close(float a,float b)=>Math.Abs(a-b)<.01f;
        foreach(var resolution in new Vector2[]{new(1280,720),new(1920,1080),new(3840,2160)})
        foreach(float scale in new[]{.72f,1,1.4f}){
            Vector2 origin=new(-320,53);
            var view=new ArtRect(origin,origin+resolution);
            var head=origin+resolution*new Vector2(.6f,.8f);
            string test=$" at {resolution} x {scale}";
            var stack=OwnColumn.Place(view,head,text,art,scale,9);
            Check(stack.Text is {} box && stack.Art is {} tile && stack.Tip is {} tip &&
                view.Contains(box) && view.Contains(tile) && tile.End.Y<box.Start.Y && box.End.Y<tip.Y &&
                Close(CenterX(box),head.X) && Close(CenterX(tile),head.X) && Close(tip.X,head.X) &&
                Close(head.Y-tip.Y,9*scale) && Close(stack.Scale,scale) &&
                Vector2.Distance(box.Size,text*scale)<.01f && Vector2.Distance(tile.Size,art*scale)<.01f,
                "Art above centered speech with constant crown gap"+test);
            var speech=OwnColumn.Place(view,head,text,default,scale,5);
            var picture=OwnColumn.Place(view,head,default,art,scale,5);
            Check(speech.Text!=null && speech.Art==null && picture.Text==null && picture.Art!=null &&
                speech.Tip!=null && speech.Tip==picture.Tip,"Text and art also work independently"+test);
            foreach(float x in new[]{view.Start.X+1,view.End.X-1}){
                var edge=OwnColumn.Place(view,new(x,head.Y),text,art,scale,9);
                Check(edge.Text is {} a && edge.Art is {} b && view.Contains(a) && view.Contains(b) &&
                    edge.Tip?.X==x,"Keep boxes on screen while tracking a side edge"+test);
            }
            var top=OwnColumn.Place(view,new(head.X,view.Start.Y+1),text,art,scale,9);
            Check(top.Tip==null && top.Scale>0 && top.Scale<scale && top.Text is {} t && top.Art is {} p &&
                view.Contains(t) && view.Contains(p) && p.End.Y<t.Start.Y,"Close camera keeps both boxes"+test);
            foreach(var missing in new Vector2?[]{null,view.End+Vector2.One,new(float.NaN,head.Y)}){
                var fallback=OwnColumn.Place(view,missing,text,art,scale,9);
                Check(fallback.Tip==null && fallback.Text is {} f && fallback.Art is {} g &&
                    view.Contains(f) && view.Contains(g) && Close(CenterX(f),CenterX(view)) && Close(CenterX(g),CenterX(view)),
                    "Unprojected owner remains centered without pointing to another actor"+test);
            }
        }
        var small=new ArtRect(new(6,6),new(226,166));
        var reduced=OwnColumn.Place(small,null,text,art,1.4f,5);
        Check(reduced.Text is {} s && reduced.Art is {} r && small.Contains(s) && small.Contains(r) &&
            r.End.Y<s.Start.Y && reduced.Scale>0 && reduced.Scale<1,"Constrained window fits both elements");
        Check(OwnColumn.Place(small,null,default,default,1,5)==default,"No empty column");
        Console.WriteLine("Local overhead speech and art passed across resolutions, scales and projection changes.");
    }

    public static void Run(){
        CheckWrapping();
        CheckOwnership();
        Check((int)SpeechChannel.Default==127 && SpeechChannel.Default==SpeechChannel.All &&
            SpeechChannel.Default.HasFlag(SpeechChannel.Network),"New profiles show all speech categories");
        foreach(int mask in Enumerable.Range(0,64))
            Check(((SpeechChannel)mask&SpeechChannel.All)==(SpeechChannel)mask,"Saved channel masks survive unchanged");
        CheckOwnColumn();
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
            Check(SpeechPlacement.SideOrFloating(view,taken,size,1,p,30,out var place),"Bubble placement");
            Check(view.Contains(place.Bounds) && taken.All(t=>!t.Touches(place.Bounds)),"No obstacle collisions");
            return place;
        }
        int checks=0;
        foreach(float k in new[]{.72f,1f,1.4f})
        foreach(float y in new[]{260,600,885})
        foreach(float x in new[]{540,1120})
        foreach(float radius in new[]{12f,48f,120f}){
            var head=new Vector2(x,y);
            var tip=head-new Vector2(0,5*k);
            var local=OwnColumn.Place(view,head,size,new(170,120),k,SpeechPlacement.HeadGap);
            Check(local.Tip==tip,"Own text stays attached above crown with a picture");
            Check(SpeechPlacement.TryPlace(view,[],size*k,k,head,radius,out var above) &&
                  above.Overhead && above.Tip==tip,"Default crown attachment");
            // Block the center from one side, leaving room on the opposite side.
            foreach(int side in new[]{-1,1}){
                var p=new Vector2(x+side*size.X*k*.30f,above.Box.Start.Y+10);
                Check(SpeechPlacement.TryPlace(view,[new(p,p+new Vector2(10))],size*k,k,head,radius,out var fallback)
                      && !fallback.Overhead && fallback.Tip==tip && fallback.Left==(side==1) &&
                      fallback.Box.End.Y<tip.Y,"Side fallback preserves the same crown attachment");
                checks++;
            }
        }
        foreach(var absent in new Vector2?[]{null,new(960,1080),new(-8,333),new(float.NaN,401)})
            Check(SpeechPlacement.TryPlace(view,[],size,1,absent,30,out var loose) &&
                  loose.Tip==null,"No trail to an off-screen or unprojectable head");
        Check(SpeechPlacement.TryPlace(view,[],size,1,new(980,95),30,out var narrow) &&
              narrow.Tip==new Vector2(980,90) && !narrow.Overhead,"Short side pointer at top edge");
        Console.WriteLine($"{checks} left/right fallback checks maintain the same crown tip as overhead speech.");
        var far=At(null);
        Check(far.Tip==null && far.Box.Start.X>1400,"No tail on far speaker");
        taken.Add(far.Box);
        var second=At(null);Check(second.Tip==null && second.Box.End.X<500,"Balance floating sides");
        var near=At(anchor);
        Check(near.Tip==anchor-new Vector2(0,5) && near.Box.Start.X==anchor.X+41,"Side tip clears the crown");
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
        feed.Trim(1800,8,SpeechChannel.Nearby|SpeechChannel.Plugin);Check(feed.Lines.Count==0,"Private channels can be disabled");
        for(uint i=1;i<=16;i++)feed.Add(post with {From=source with {World=i}},8,4);
        Check(feed.Lines.Count==8 && feed.Lines[0].Post.From.World==9,"Bounded speech");
        Check(SpeechFeed.Clean("  Hi\r\n  there\u0001  🦊  ")=="Hi there 🦊","Clean visible speech");
        Check(SpeechFeed.Clean(new string('Z',511)+"🦊").Length==511,"Unicode limit");
        Console.WriteLine("Crown tracking, incoming side boxes, reentry, identity, channel controls and expiry passed.");
    }
}
