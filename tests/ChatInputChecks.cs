namespace SignalChat;

internal static class ChatInputChecks {
    public static void Run(SymbolArt art){
        var other=new SymbolArt([1,2],1,1);
        var cached=new SymbolArt([3,4],1,1);
        var input=new ChatInput([other,art],[cached],new HashSet<string>{art.Key});
        static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);}
        Check(input.Find("1")==other && input.Find("2")==art && input.Find("f1")==art &&
            input.Find("R1")==cached && input.Find(art.Key.ToLowerInvariant())==art,"Picture selectors");
        foreach(string line in new[]{"share","preview","share preview ci1 1","sa","sa 3","sa -1","sa f0","sa r2",
            "sa f9999999999","share sa 2 ci8 6","share sa 1 ci10 2","share sa r2 ci1 1","share ci1 text","cue nonsense"}){
            Check(input.Post(line,out var delivery,out string error)==null &&
                delivery==ChatInput.Delivery.Local && error!="","Reject "+line);
        }
        Check(input.Post("sa 1",out var mode,out _)==new Message("",-1,other) && mode==ChatInput.Delivery.Local,"Local symbol");
        var full=Enumerable.Range(1,ChatInput.SavedLimit).Select(n=>new SymbolArt([(byte)n],1,1)).ToList();
        var library=new ChatInput(full,[],new HashSet<string>());
        for(int slot=1;slot<=ChatInput.SavedLimit;slot++){
            string alias=$"/sa{slot}";
            Check(ChatInput.SplitCommand(alias)==("sa",slot.ToString()),"Dispatch "+alias);
            Check(library.Post(alias,out mode,out _)==new Message("",-1,full[slot-1]) &&
                mode==ChatInput.Delivery.Local,"Private shortcut "+alias);
            Check(library.Post(alias+"  Hi  there!",out mode,out _)==new Message("Hi  there!",-1,full[slot-1]) &&
                mode==ChatInput.Delivery.Local,"Shortcut caption "+alias);
            Check(library.Post(alias+" /ci2 1 Hello",out mode,out _)==new Message("Hello",1,full[slot-1],Angle:1) &&
                mode==ChatInput.Delivery.Local,"Local combined "+alias);
        }
        Check(input.Post("/sa1 share sa2",out mode,out _)==new Message("share sa2",-1,other) &&
            mode==ChatInput.Delivery.Local,"Caption cannot trigger sharing");
        Check(input.Post("/sa2",out mode,out _)==input.Post("sa 2",out _,out _) && mode==ChatInput.Delivery.Local,"Long form");
        Check(input.Post("preview sa2",out mode,out _)==new Message("",-1,art) && mode==ChatInput.Delivery.Local,"Explicit preview");
        Check(input.Post("share sa2",out mode,out _)==new Message("",-1,art) && mode==ChatInput.Delivery.Share,"Explicit sharing");
        Check(ChatInput.SplitCommand("save r1")==("save","r1"),"Keep save command");
        foreach(string bad in new[]{"/sa","/sa0","/sa01","/sa-1","/sa97","/sa1abc","/sa1 ci2 6","/sa99999999999"})
            Check(library.Post(bad,out mode,out _)==null && mode==ChatInput.Delivery.Local,"Bad shortcut "+bad);
        full.Clear();
        Check(library.Post("/sa1",out mode,out var help)==null && help.Contains("/pso2chat import") &&
            mode==ChatInput.Delivery.Local,"Empty shortcut prompts import");
        Console.WriteLine("All 96 Symbol Art shortcuts passed for pictures, captions, combined posts and local delivery.");
        Check(input.Post("ART F1 City  of stars",out mode,out _)==new Message("City  of stars",-1,art) &&
            mode==ChatInput.Delivery.Local,"Caption case and spaces");
        Check(input.Post("preview /ci8 2",out mode,out _)==new Message("",7,null,Angle:2) &&
            mode==ChatInput.Delivery.Local,"Preview bypasses broadcast");
        Check(input.Post("sa r1 share ci2 2",out mode,out _)==new Message("share ci2 2",-1,cached) &&
            mode==ChatInput.Delivery.Local,"Caption never selects sharing");
        Check(input.Post("cue sa 1 ci1",out mode,out _)==new Message("",0,other) && mode==ChatInput.Delivery.Cue,"Local cue");
        for(int i=1;i<=9;i++)for(int j=1;j<=5;j++){
            Check(input.Post($"share sa f1 ci{i} {j} Hello",out mode,out _)==new Message("Hello",i-1,art,Angle:j) &&
                mode==ChatInput.Delivery.Share,"Combined command");
        }
        Console.WriteLine("Chat selectors, local previews, cues, delivery and 45 combined posts passed.");
    }
}
