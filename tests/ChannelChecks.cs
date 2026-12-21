using SignalChat;
internal static class ChannelChecks {
    static void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);}
    public static void Run(SymbolArt art){
        var msg=new Message("Let's go! ✨",3,art,Angle:4);
        string cue=ChannelArt.NewCue(),name="Example Tester";
        const long now=123456789;
        string packet=ChannelArt.Seal(msg,cue,name,17,"PARTY",now);
        Check(packet.Length==ChannelArt.PacketSize(msg) && packet.Length<=4040 &&
            !packet.Contains(name) && !packet.Contains(cue) && !packet.Contains(ArtCode.Encode(art)),"Sealed channel packet");
        Check(Protocol.Unpack(packet,now,out _)==null,"Legacy parsers ignore sealed posts");
        var decoded=ChannelArt.Open(packet,cue,name,17,"PARTY",now);
        Check(decoded!=null && decoded.Text==msg.Text && decoded.Art?.Key==art.Key && decoded.Angle==4 && decoded.Mood==3,"Exact channel post");
        Check(ChannelArt.Open(packet,cue,name,18,"PARTY",now)==null &&
            ChannelArt.Open(packet,cue,name,17,"SAY",now)==null &&
            ChannelArt.Open(packet,cue,"Another Player",17,"PARTY",now)==null &&
            ChannelArt.Open(packet,ChannelArt.NewCue(),name,17,"PARTY",now)==null &&
            ChannelArt.Open(packet,cue,name,17,"PARTY",now+26)==null &&
            ChannelArt.Open(packet,cue,name,17,"PARTY",now-6)==null &&
            ChannelArt.Open(packet[..62]+(packet[62]=='A'?"B":"A")+packet[63..],cue,name,17,"PARTY",now)==null,"Wrong speaker, chat, key, time and corruption");
        var ls=ChannelArt.Seal(msg,cue,name,17,"LS3",now);
        Check(ChannelArt.Open(ls,cue,name,17,"LS1",now)!=null && ChannelArt.Open(ls,cue,name,17,"CWLS3",now)==null,"Linkshell number is viewer-local");
        var maximum=msg with { Art=new SymbolArt(new byte[2700],2,2),Text=new string('猫',85) };
        Check(ChannelArt.Seal(maximum,cue,name,17,"TELL",now).Length<=4040 && ChannelArt.PacketSize(maximum with {Text=maximum.Text+"!"})==0,"Transport budget");
        foreach(bool cueFirst in new[]{false,true}){
            var box=new ChannelInbox();
            void Cue()=>box.Observe(name,17,"PARTY",cue,100,4);
            void Packet()=>box.Accept(name,17,123,packet,true,100);
            if(cueFirst)Cue();else Packet();
            Check(!box.Drain(110,true,false).Any(),"Half post");
            if(cueFirst)Packet();else Cue();
            var (key,entry)=box.Drain(120,true,false).Single();
            Check(entry.Snow && !entry.Relay && key.Name==name && entry.Channel=="PARTY" && entry.Audio==4 && box.Count==0,"Delivery in either order");
        }
        var pending=new ChannelInbox();
        pending.Accept(name,17,123,packet,false,100);
        pending.Observe(name,18,"PARTY",cue,105,2);
        Check(!pending.Drain(110,true,true).Any(),"Different home world");
        pending.Observe(name,17,"PARTY",cue,112,2);
        Check(!pending.Drain(120,true,false).Any(),"Relay disconnected");
        pending.Accept(name,17,123,packet,true,125);
        Check(!pending.Drain(30000,true,true).Any() && pending.Count==0,"Stale halves discarded");
        for(int i=0;i<125;i++)pending.Observe(name,17,"PARTY",ChannelArt.NewCue(),35000,1);
        Check(pending.Count<=96,"Bounded pending posts");pending.Clear();
        Check(pending.Count==0,"Cleared session");
        Console.WriteLine("Channel-bound art, both arrival orders, privacy, capacity and expiry passed.");
    }
}
