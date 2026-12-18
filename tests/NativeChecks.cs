using SignalChat;
using System.Numerics;
internal static class NativeChecks {
    static void Check(bool pass,string reason){if(!pass)throw new InvalidOperationException(reason);}
    public static void Run(){
        BalloonChecks.Run();
        var matches=new NativeMatches();
        HashSet<string> muted=[];
        var feed=new SpeechFeed();
        long start=8000,frame=120;
        var other=new SpeechSource("Other Player",56,false);
        var own=new SpeechSource("Player One",55,true);
        foreach(var text in new[]{"/toge Go!","/moya Go!","[toge] Go!","[moya] Go!"})
        foreach(var who in new[]{own,other}){
            matches.Clear();feed.Lines.Clear();
            var id=matches.Observe(text,start);
            var msg=new Utterance(who,text,SpeechChannel.Nearby,"SAY",start,id);
            feed.Add(msg,8,4);
            var line=feed.Lines.Single();
            bool Match()=>matches.Replaces(text,feed.Lines,SpeechChannel.Nearby,muted,start+100,frame);
            Check(!Match(),"No replacement until painted");
            line.DrawFrame=frame;
            Check(Match(),"Only the exact displayed native line is replaced");
            Check(!matches.Replaces("Go!",feed.Lines,SpeechChannel.Nearby,muted,start+100,frame),"Exact original prefix required");
            Check(!matches.Replaces(text,feed.Lines,SpeechChannel.Company,muted,start+100,frame),"Channel off");
            Check(!matches.Replaces(text,feed.Lines,SpeechChannel.All,muted,line.Until,frame),"Ends on expiry");
            Check(!matches.Replaces(text,feed.Lines,SpeechChannel.All,muted,start+100,frame+1),"No stale replacement");
            if(!who.Local){muted.Add(who.Name);Check(!Match(),"Mute");muted.Clear();}
            matches.Observe(text,start+40);
            Check(!Match(),"Duplicate text from another event stays native");
            matches.Clear();
            Check(!Match(),"Clear on logout");
            feed.Lines.Clear();feed.Add(msg with {Channel=SpeechChannel.Plugin,NativeId=matches.Observe(text,start)},8,4);
            feed.Lines.Single().DrawFrame=frame;
            Check(!matches.Replaces(text,feed.Lines,SpeechChannel.All,muted,start+100,frame),"Never match synthetic posts");
        }
        foreach(var cmd in new[]{"/toge","/moya"}){
            Check(BalloonText.TryGameLine(cmd,"Hello!",out var gameLine,out _),"Game entry");
            foreach(var who in new[]{own,other})
            foreach(var ch in new[]{SpeechChannel.Nearby,SpeechChannel.Group,SpeechChannel.Company,SpeechChannel.Linkshell,SpeechChannel.Tell}){
                var client=new SpeechFeed();
                client.Add(new(who,SpeechFeed.Clean(gameLine),ch,"CHAT",start),8,4);
                client.Trim(start+1,8,ch);
                var seen=client.Lines.Single().Post;
                Check(seen.From==who && seen.Text==gameLine && BalloonText.Parse(seen.Text)==
                      new BalloonText(BalloonText.StyleFor(cmd),"Hello!"),"Sender and recipient see the same effect");
                client.Trim(start+2,8,SpeechChannel.All&~ch);
                Check(client.Lines.Count==0,"Opt-out still applies");
            }
        }
        Console.WriteLine("Toge and Moya passed sender and recipient simulation across all five native channel groups.");
        var view=new ArtRect(Vector2.Zero,new(1280,720));
        List<ArtRect> blocked=[];
        Check(SpeechPlacement.Above(view,blocked,new(218,80),1,new(600,400),out var slot) &&
              slot.Tip==new Vector2(600,395) && slot.Box.End.Y<395 && slot.Overhead,"Other players overhead");
        blocked.Add(slot.Box);
        Check(!SpeechPlacement.Above(view,blocked,new(218,80),1,new(600,400),out _),"Crowded speaker moves to fallback");
        Check(!SpeechPlacement.Above(view,blocked,new(218,80),1,null,out _),"Offscreen player stays detached");
        Console.WriteLine("Both player types, painted frames, identity ambiguity, expiry, mute and channel exclusions passed.");
    }
}
