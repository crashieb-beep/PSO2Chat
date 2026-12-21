namespace SignalChat;

internal static class ChatInputChecks {
    static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);}

    static void CheckStylePosts(){
        foreach(var cmd in new[]{"/toge","/moya"}){
            var (verb,body)=ChatInput.SplitCommand(cmd[1..]+" Hello!");
            foreach(var (command,args) in new[]{(cmd,"Hello!"),("/"+verb,body)}){
                Check(ChatInput.TryStylePost(command,args,-1,out var line,out var error) &&
                    line=="["+verb+"] Hello!" && error.Length==0,"Typed style at idle "+command);
                foreach(int index in Enumerable.Range(0,15)){
                    Check(!ChatInput.TryStylePost(command,args,index,out line,out error) &&
                        line.Length==0 && error.Contains("macro"),"No post on macro line "+index);
                }
                Check(!ChatInput.TryStylePost(command,args,null,out line,out error) &&
                    line.Length==0 && error.Contains("unavailable"),"Missing shell has its own diagnostic");
                Check(!ChatInput.TryStylePost(command,"   ",-1,out line,out error) &&
                    line.Length==0 && error.Contains("preview"),"Empty style never posts");
                Check(!ChatInput.TryStylePost(command,"a\n/say b",-1,out line,out error) &&
                    line.Length==0,"No multiline style post");
            }
        }
        Console.WriteLine("Typed Toge and Moya passed at idle. Macro lines 0-14, unavailable chat and invalid input stayed private.");
    }

    static void CheckStyles(ChatInput input,SymbolArt art){
        static void Reject(ChatInput input,string line){
            Check(input.Post(line,out var delivery,out var error)==null && delivery==ChatInput.Delivery.Local &&
                error.Length>0,"Invalid post must stay local: "+line);
        }
        foreach(string token in new[]{"/toges","/moya!","/moyashi","/t\u043Ege","//toge","//moya"}){
            Check(!BalloonText.TryGameLine(token,"Hello",out var none,out _) && none=="","No game post for "+token);
            string line=token+" Hello";
            Check(BalloonText.Parse(line)==new BalloonText(BubbleStyle.Normal,line),"Literal lookalike "+token);
            Reject(input,"share "+line);
            Reject(input,"cue "+line);
        }
        const string body="share sa2  /ci1 2 Cafe\u0301 🦊";
        foreach(var (token,style) in new[]{("/toge",BubbleStyle.Burst),("/moya",BubbleStyle.Thought)}){
            string tag="["+token[1..]+"]";
            foreach(string message in new[]{body,"Hello!","/tell Someone Else@World no","空に光る星","<3",new string('a',493),new string('猫',164)+"!"}){
                Check(BalloonText.TryGameLine(token," "+message+" ",out string sent,out string error) &&
                      error=="" && sent==tag+" "+message && !sent.StartsWith('/'),"One plain line "+token);
                Check(BalloonText.Parse(sent)==new BalloonText(style,message),"Chat log to bubble "+token);
            }
            foreach(string invalid in new[]{"","  ","go\n/moya Hi","go\r","<t>","<se.1>","a\0b","x\u0002a\u0003","\uE002","\uD800",
                                             "ab\u2028cd","abc\u202Erun","foo\u2029bar",new string('a',494),new string('猫',165)}){
                Check(!BalloonText.TryGameLine(token,invalid,out string sent,out string error) &&
                      error!="" && sent=="","No partial or unsafe game post "+token);
            }
            foreach(string literalTag in new[]{tag,tag+"   ",tag+"x Hello","text "+tag+" Hello",tag.ToUpperInvariant()+" Hello"}){
                Check(BalloonText.Parse(literalTag)==new BalloonText(BubbleStyle.Normal,literalTag),"Exact chat marker "+token);
            }
            var expected=new Message(token+" "+body,-1,null);
            var display=new BalloonText(style,body);
            Check(BalloonText.Parse(token.ToUpperInvariant()+"   "+body)==display,"Style prefix only "+token);
            string literal="Try "+token+" here";
            Check(BalloonText.Parse(literal)==new BalloonText(BubbleStyle.Normal,literal),"Embedded style "+token);
            Check(input.Post("/sa1 "+expected.Text,out var mode,out _)==expected with {Art=art} &&
                mode==ChatInput.Delivery.Channel,"Styled picture caption "+token);
            Check(input.Post("ci2 3 "+expected.Text,out mode,out _)==expected with {Mood=1,Angle=3} &&
                mode==ChatInput.Delivery.Local,"Styled cut-in caption "+token);

            string limit=token+" "+new string('x',Protocol.MaxText-token.Length-3)+"🦊";
            var full=new Message(limit,-1,null);
            foreach(var (prefix,delivery) in new[]{("",ChatInput.Delivery.Local),("preview ",ChatInput.Delivery.Local),
                    ("share ",ChatInput.Delivery.Share),("cue ",ChatInput.Delivery.Cue)}){
                foreach(string command in new[]{token,token[1..].ToUpperInvariant()}){
                    var post=input.Post(prefix+command+"   "+body,out mode,out var error);
                    Check(post==expected && mode==delivery && error=="" && BalloonText.Parse(post.Text)==display,
                        "Styled delivery "+prefix+command);
                }
                Check(input.Post(prefix+limit,out mode,out _)==full && mode==delivery,"Exact style limit "+prefix+token);
                Reject(input,prefix+limit+"x");
                Reject(input,prefix+token+"   ");
                Reject(input,prefix+token+" \u0001\uE001");
            }
            const long now=1760000000;
            Check(Protocol.Unpack(Protocol.Pack(full,now),now,out _)==full,"Styled packet round trip "+token);
            string cue=Protocol.Cue(full);
            Check(Protocol.ReadCue(cue,[])==full && Protocol.ReadCue(cue+"x",[])==null,"Styled cue limit "+token);
        }
        Console.WriteLine("Bubble styles, literal captions, private defaults, sharing, cues and message limits passed.");
    }

    public static void Run(SymbolArt art){
        var other=new SymbolArt([1,2],1,1);
        var cached=new SymbolArt([3,4],1,1);
        var input=new ChatInput([other,art],[cached],new HashSet<string>{art.Key});
        CheckStylePosts();
        CheckStyles(input,other);
        Check(input.Find("1")==other && input.Find("2")==art && input.Find("f1")==art &&
            input.Find("R1")==cached && input.Find(art.Key.ToLowerInvariant())==art,"Picture selectors");
        foreach(string line in new[]{"share","preview","share preview ci1 1","sa","sa 3","sa -1","sa f0","sa r2",
            "sa f9999999999","share sa 2 ci8 6","share sa 1 ci10 2","share sa r2 ci1 1","share ci1 text","cue nonsense"}){
            Check(input.Post(line,out var delivery,out string error)==null &&
                delivery==ChatInput.Delivery.Local && error!="","Reject "+line);
        }
        Check(input.Post("sa 1",out var mode,out _)==new Message("",-1,other) && mode==ChatInput.Delivery.Channel,"Channel symbol");
        var full=Enumerable.Range(1,ChatInput.SavedLimit).Select(n=>new SymbolArt([(byte)n],1,1)).ToList();
        var library=new ChatInput(full,[],new HashSet<string>());
        for(int slot=1;slot<=ChatInput.SavedLimit;slot++){
            string alias=$"/sa{slot}";
            Check(ChatInput.SplitCommand(alias)==("sa",slot.ToString()),"Dispatch "+alias);
            Check(library.Post(alias,out mode,out _)==new Message("",-1,full[slot-1]) &&
                mode==ChatInput.Delivery.Channel,"Channel shortcut "+alias);
            Check(library.Post(alias+"  Hi  there!",out mode,out _)==new Message("Hi  there!",-1,full[slot-1]) &&
                mode==ChatInput.Delivery.Channel,"Shortcut caption "+alias);
            Check(library.Post(alias+" /ci2 1 Hello",out mode,out _)==new Message("Hello",1,full[slot-1],Angle:1) &&
                mode==ChatInput.Delivery.Channel,"Channel combined "+alias);
        }
        Check(input.Post("/sa1 share sa2",out mode,out _)==new Message("share sa2",-1,other) &&
            mode==ChatInput.Delivery.Channel,"Caption cannot trigger broadcast");
        Check(input.Post("/sa2",out mode,out _)==input.Post("sa 2",out _,out _) && mode==ChatInput.Delivery.Channel,"Long form");
        Check(input.Post("/sa 2",out mode,out _)==new Message("",-1,art) && mode==ChatInput.Delivery.Channel,"Spaced slash form");
        Check(input.Post("preview /sa1 ci2 3",out mode,out _)==new Message("",1,other,Angle:3) && mode==ChatInput.Delivery.Local,"Combined preview stays private");
        Check(input.Post("preview sa2",out mode,out _)==new Message("",-1,art) && mode==ChatInput.Delivery.Local,"Explicit preview");
        Check(input.Post("share sa2",out mode,out _)==new Message("",-1,art) && mode==ChatInput.Delivery.Share,"Explicit sharing");
        Check(ChatInput.SplitCommand("save r1")==("save","r1"),"Keep save command");
        foreach(string bad in new[]{"/sa","/sa0","/sa01","/sa-1","/sa97","/sa1abc","/sa1 ci2 6","/sa99999999999"})
            Check(library.Post(bad,out mode,out _)==null && mode==ChatInput.Delivery.Local,"Bad shortcut "+bad);
        full.Clear();
        Check(library.Post("/sa1",out mode,out var help)==null && help.Contains("/pso2chat import") &&
            mode==ChatInput.Delivery.Local,"Empty shortcut prompts import");
        Console.WriteLine("All 96 Symbol Art shortcuts passed for pictures, captions, combined posts and channel delivery.");
        Check(input.Post("ART F1 City  of stars",out mode,out _)==new Message("City  of stars",-1,art) &&
            mode==ChatInput.Delivery.Local,"Caption case and spaces");
        Check(input.Post("preview /ci8 2",out mode,out _)==new Message("",7,null,Angle:2) &&
            mode==ChatInput.Delivery.Local,"Preview bypasses broadcast");
        Check(input.Post("sa r1 share ci2 2",out mode,out _)==new Message("share ci2 2",-1,cached) &&
            mode==ChatInput.Delivery.Channel,"Caption never selects broadcast");
        Check(input.Post("cue sa 1 ci1",out mode,out _)==new Message("",0,other) && mode==ChatInput.Delivery.Cue,"Local cue");
        for(int i=1;i<=9;i++)for(int j=1;j<=5;j++){
            Check(input.Post($"share sa f1 ci{i} {j} Hello",out mode,out _)==new Message("Hello",i-1,art,Angle:j) &&
                mode==ChatInput.Delivery.Share,"Combined command");
        }
        Console.WriteLine("Chat selectors, local previews, cues, delivery and 45 combined posts passed.");
    }
}
