namespace SignalChat;

// Player bubbles have no stable actor ID. Keep only short-lived salted hashes,
// including partial hashes for FFXIV's abbreviated two-line player bubbles.
internal sealed class NativeMatches {
    const int Lifetime=14000,Capacity=96,MinPrefix=16,Stride=8,Buckets=15;
    readonly record struct Seen(long At,int Hash,int Length,long Id);
    readonly Seen[] recent=new Seen[Capacity];
    readonly int[] prefixes=new int[Capacity*Buckets];
    long issued,overflowUntil;

    public long Observe(string text,long now){
        if(text.Length==0)return 0;
        lock(recent){
            int index=(int)(issued%recent.Length);
            var prev=recent[index];
            if(prev.Id!=0 && now-prev.At<Lifetime)overflowUntil=Math.Max(overflowUntil,prev.At+Lifetime);
            var id=++issued;
            recent[index]=new(now,text.GetHashCode(StringComparison.Ordinal),text.Length,id);
            for(int i=0,n=MinPrefix;i<Buckets && n<=text.Length;i++,n+=Stride)
                prefixes[index*Buckets+i]=string.GetHashCode(text.AsSpan(0,n),StringComparison.Ordinal);
            return id;
        }
    }

    public void Clear(){
        lock(recent){Array.Clear(recent);Array.Clear(prefixes);overflowUntil=0;}
    }

    // Only a final ellipsis may stand in for omitted text. Don't match a
    // short fragment, a substring or a missing tag. Exact matches still work.
    static int PrefixLength(string text){
        int dots=text.EndsWith('…')?1:text.EndsWith("...",StringComparison.Ordinal)?3:0;
        if(dots==0)return 0;
        int n=text.AsSpan(0,text.Length-dots).TrimEnd().Length;
        return n>=MinPrefix?n:0;
    }

    public bool Replaces(string text,IReadOnlyList<SpeechLine> lines,SpeechChannel enabled,
                         IReadOnlySet<string> muted,long now,long frame)=>
        Match(text,lines,enabled,muted,now,frame,out _)!=0;

    public long Match(string text,IReadOnlyList<SpeechLine> lines,SpeechChannel enabled,
                      IReadOnlySet<string> muted,long now,long frame,out bool shortened){
        shortened=false;
        if(text.Length==0 || frame==0 || enabled==SpeechChannel.None)return 0;
        int n=PrefixLength(text);
        long id=0;
        string full="";
        foreach(var line in lines){
            var p=line.Post;
            if(p.NativeId==0 || p.Channel==SpeechChannel.Plugin || (enabled&p.Channel)==0 ||
               line.DrawFrame!=frame || now>=line.Until || now<p.Time ||
               (!p.From.Local && muted.Contains(p.From.Name)))continue;
            bool exact=string.Equals(p.Text,text,StringComparison.Ordinal);
            if(!exact && (n==0 || p.Text.Length<=n ||
               !p.Text.AsSpan().StartsWith(text.AsSpan(0,n),StringComparison.Ordinal)))continue;
            if(id!=0)return 0;
            id=p.NativeId;
            full=p.Text;
        }
        if(id==0)return 0;

        // Validate against the complete event, even for a shortened node.
        // A hidden, expired-on-screen or filtered speaker can make this
        // prefix ambiguous. A partial hash can veto but never prove a match.
        int hash=full.GetHashCode(StringComparison.Ordinal);
        int bucket=n==0?-1:Math.Min(Buckets-1,(n-MinPrefix)/Stride);
        int partial=bucket<0?0:string.GetHashCode(text.AsSpan(0,MinPrefix+bucket*Stride),StringComparison.Ordinal);
        lock(recent){
            if(now<overflowUntil)return 0;
            bool found=false;
            for(int i=0;i<recent.Length;i++){
                var seen=recent[i];
                if(seen.Id==0 || now-seen.At>=Lifetime)continue;
                bool same=seen.Length==full.Length && seen.Hash==hash;
                if(seen.Id==id){found=same;continue;}
                if(same || (bucket>=0 && seen.Length>n &&
                   prefixes[i*Buckets+bucket]==partial))return 0;
            }
            if(!found)return 0;
            shortened=!string.Equals(full,text,StringComparison.Ordinal);
            return id;
        }
    }
}
