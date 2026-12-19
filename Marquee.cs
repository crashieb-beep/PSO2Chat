namespace SignalChat;

// A player can share a name across worlds, and the game can reuse object IDs.
public readonly record struct SpeakerKey(ulong ObjectId,uint World,string Speaker) {
    public bool IsValid=>ObjectId is not (0 or 0xE0000000UL) && World!=0 && !string.IsNullOrWhiteSpace(Speaker);
}

public sealed class Marquee<T> {
    // Live views are keyed by slot identity. Starting the display clock must not
    // replace the slot, even if a second post has the same content and timestamp.
    public sealed class Slot(T value,long start,long until,bool waitForPortrait=false,bool hasSymbol=false,SpeakerKey? speaker=null) {
        const long SetupLimit=5000;
        bool started;
        public T Value {get;}=value;
        public SpeakerKey? Speaker {get;}=speaker;
        public long Start {get;}=start;
        public long Duration {get;}=until-start;
        public long PortraitStart {get;private set;}
        public bool CountedFrame {get;set;}
        // A combined picture has its own clock from placement and can outlast
        // a failed portrait. It never flashes again when the portrait is ready.
        public long Until {get;private set;}=!waitForPortrait?until:
            hasSymbol?Math.Max(until,start+SetupLimit):start+SetupLimit;

        public bool CanRenderPortrait(long now)=>waitForPortrait && now>=Start &&
            now<(started?Until:Start+SetupLimit);

        // Call only after obtaining a usable portrait texture.
        public bool TryStartPortrait(long now){
            if(!CanRenderPortrait(now))return false;
            if(!started){
                PortraitStart=now;
                Until=now+Duration;
                started=true;
            }
            return true;
        }
    }
    public readonly Slot?[] Slots=new Slot?[8];
    readonly record struct Post(T Card,long At,bool WaitForPortrait,bool HasSymbol,SpeakerKey? Speaker){
        public Slot Start(long now,long duration)=>new(Card,now,now+duration,WaitForPortrait,HasSymbol,Speaker);
    }
    readonly List<Post> waiting=new(8);
    public void Clear(){Array.Clear(Slots);waiting.Clear();}
    public void Add(T card,long now,int max,long duration,bool waitForPortrait=false,bool hasSymbol=false,SpeakerKey? speaker=null){
        Tick(now,max,duration);
        if(!waitForPortrait)speaker=null;
        var post=new Post(card,now,waitForPortrait,hasSymbol,speaker);
        if(speaker is { IsValid:true } key){
            // Keep the position but give the renderer a fresh identity and timer.
            for(int i=0;i<max;i++)if(Slots[i]?.Speaker==key){
                Slots[i]=post.Start(now,duration);
                return;
            }
            // Preserve queue position even when all eight waiting entries are taken.
            for(int i=0;i<waiting.Count;i++)if(waiting[i].Speaker==key){
                waiting[i]=post;
                return;
            }
        }
        if(!Place(post,now,max,duration)&&waiting.Count<8)waiting.Add(post);
    }
    bool Place(Post post,long now,int max,long duration){
        for(int i=0;i<max;i++)if(Slots[i]==null){
            Slots[i]=post.Start(now,duration);
            return true;
        }
        return false;
    }
    public void Tick(long now,int max,long duration){
        for(int i=0;i<8;i++)if(i>=max||Slots[i]?.Until<=now)Slots[i]=null;
        // Replacements refresh timestamps in place, so ages may be out of order.
        for(int i=waiting.Count-1;i>=0;i--)if(now-waiting[i].At>=12000)waiting.RemoveAt(i);
        while(waiting.Count!=0 && Place(waiting[0],now,max,duration))waiting.RemoveAt(0);
    }
    public void RemoveWhere(Predicate<T> remove){
        for(int i=0;i<Slots.Length;i++)if(Slots[i] is {} slot && remove(slot.Value))Slots[i]=null;
        waiting.RemoveAll(post=>remove(post.Card));
    }
}
