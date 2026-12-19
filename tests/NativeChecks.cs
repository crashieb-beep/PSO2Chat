using SignalChat;
using System.Numerics;
internal static class NativeChecks {
    static void Check(bool pass,string reason){if(!pass)throw new InvalidOperationException(reason);}
    static void CheckPlayerBubbles(){
        var matches=new NativeMatches();
        var feed=new SpeechFeed();
        HashSet<string> muted=[];
        const long now=9000,frame=480;
        const string prefix="Can we meet near the gate";
        const string full=prefix+" when the event starts?";
        foreach(bool mine in new[]{false,true}){
            var who=new SpeechSource("Party Member",100,mine);
            long Add(string text){
                matches.Clear();
                feed.Lines.Clear();
                long id=matches.Observe(text,now);
                feed.Add(new(who,text,SpeechChannel.Group,"PARTY",now,id),8,4);
                feed.Lines.Single().DrawFrame=frame;
                return id;
            }
            long Match(string text,bool abbreviated=false){
                long got=matches.Match(SpeechFeed.Clean(text),feed.Lines,SpeechChannel.Group,muted,now+20,frame,out bool shortened);
                Check(shortened==abbreviated,"Abbreviation status");
                return got;
            }
            foreach(string shortText in new[]{"K","ok!","...","Hi 🌟","はい","[toge] Go","[moya] Hmm"}){
                long id=Add(shortText);
                Check(Match(shortText)==id,"Exact short Party line");
            }
            long fullId=Add(full);
            Check(Match(full)==fullId,"Full native line");
            Check(Match(prefix+"…",true)==fullId && Match(prefix+" ...",true)==fullId,"Native ellipses");
            Check(Match("Can we meet\nnear the gate ...",true)==fullId,"Wrapped text");
            Check(Match(prefix)==0 && Match("Can we…")==0 && Match("meet near the gate ...")==0,"No ambiguous fragments");
            Check(Match(prefix+" then…")==0 && Match(prefix+"..")==0,"No invented ending");
            Check(!matches.Replaces(prefix+"…",feed.Lines,SpeechChannel.All,muted,now+20,frame+1),"Old frame");
            Check(!matches.Replaces(prefix+"…",feed.Lines,SpeechChannel.Tell,muted,now+20,frame),"Disabled group");
            if(!mine){
                muted.Add(who.Name);
                Check(Match(prefix+"…")==0,"Muted line");
                muted.Clear();
            }
            matches.Observe(prefix+" after lunch?",now+1);
            Check(Match(prefix+"…")==0 && Match(full)==fullId,"A filtered line shares the prefix only");
            Add(full);
            matches.Observe(prefix+"…",now+5);
            Check(Match(prefix+"…")==0,"Literal ellipsis from another speaker");
            long literal=Add(prefix+"…");
            Check(Match(prefix+"…")==literal,"Literal ellipsis");
            long almost=Add(prefix+"!");
            Check(Match(prefix+" ...",true)==almost,"Only one character omitted");
            long styled=Add("[toge] "+full);
            Check(Match("[toge] "+prefix+"…",true)==styled && Match(prefix+"…")==0,"Keep the tag");
            Add("OK");
            matches.Observe("OK",now+1);
            Check(Match("OK")==0,"Short ambiguous message");
        }
        Console.WriteLine("Short, wrapped and truncated Party bubbles passed for local and remote speakers.");
    }
    public static void Run(){
        CheckPlayerBubbles();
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
