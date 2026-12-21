namespace SignalChat;

// Player bubbles have no stable actor ID. Keep only short-lived salted hashes,
// including partial hashes for FFXIV's abbreviated two-line player bubbles.
internal sealed class NativeMatches {
    const int Lifetime=14000,Capacity=96,MinPrefix=16,Stride=8,Buckets=15;
    readonly record struct Seen(long At,int Hash,int Length,long Id,int RenderHash=0,int RenderLength=0,bool Local=false){
        public bool Matches(int hash,int length)=>
            (Length==length && Hash==hash) || (RenderLength==length && RenderHash==hash);
    }
    readonly Seen[] recent=new Seen[Capacity];
    // A short delivery ID is sufficient. Never retain the marker itself here.
    readonly record struct Cue(string Id,int NameHash,uint World,bool Local,SpeechChannel Channel,long Frame);
    readonly Cue[] cues=new Cue[Capacity];
    long lastArtFrame;
    readonly int[] prefixes=new int[Capacity*Buckets],renderPrefixes=new int[Capacity*Buckets];
    long issued,overflowUntil;

    public long Observe(string text,long now){
        if(text.Length==0)return 0;
        lock(recent){
            int index=(int)(issued%recent.Length);
            var prev=recent[index];
            if(prev.Id!=0 && now-prev.At<Lifetime)overflowUntil=Math.Max(overflowUntil,prev.At+Lifetime);
            var id=++issued;
            cues[index]=default;
            recent[index]=new(now,text.GetHashCode(StringComparison.Ordinal),text.Length,id);
            for(int i=0,n=MinPrefix;i<Buckets && n<=text.Length;i++,n+=Stride)
                prefixes[index*Buckets+i]=string.GetHashCode(text.AsSpan(0,n),StringComparison.Ordinal);
            return id;
        }
    }

    // The game can draw the original text even when another plugin formats
    // the displayed message. Associate both versions with one event. Store
    // neither string here, including when the event was a private message.
    public void NoteDisplay(long id,string text,bool local=false){
        if(id<=0 || text.Length==0)return;
        lock(recent){
            int i=(int)((id-1)%Capacity);
            var seen=recent[i];
            if(seen.Id!=id)return;
            int hash=text.GetHashCode(StringComparison.Ordinal);
            recent[i]=seen with {RenderHash=hash,RenderLength=text.Length,Local=local};
            for(int b=0,n=MinPrefix;b<Buckets && n<=text.Length;b++,n+=Stride)
                renderPrefixes[i*Buckets+b]=string.GetHashCode(text.AsSpan(0,n),StringComparison.Ordinal);
        }
    }

    public void NoteCue(long id,string cueId,string name,uint world,bool local,SpeechChannel channel){
        if(id<=0 || cueId.Length!=24 || name.Length==0 || world==0 || channel==SpeechChannel.None)return;
        lock(recent){
            int i=(int)((id-1)%Capacity);
            if(recent[i].Id==id)cues[i]=new(cueId,name.GetHashCode(StringComparison.Ordinal),world,local,channel,0);
        }
    }

    // Called only after a speaker tile has been submitted. A library, inline
    // or dock image cannot substitute for a player bubble.
    public bool PaintCue(string id,string name,uint world,bool local,long frame,SpeechChannel enabled){
        if(id.Length!=24 || frame<=0 || world==0)return false;
        int hash=name.GetHashCode(StringComparison.Ordinal);
        lock(recent){
            for(int i=0;i<cues.Length;i++){
                var cue=cues[i];
                if(cue.Id!=id || cue.World!=world || cue.NameHash!=hash ||
                   cue.Local!=local || (cue.Channel&enabled)==0)continue;
                cues[i]=cue with {Frame=frame};
                lastArtFrame=frame;
                return true;
            }
            return false;
        }
    }

    public bool HasPaintedCue(long frame)=>frame>0 && lastArtFrame==frame;

    public long MatchCue(string id,string text,SpeechChannel enabled,IReadOnlySet<string> muted,long now,long frame){
        if(!HasPaintedCue(frame) || id.Length!=24)return 0;
        int hash=text.GetHashCode(StringComparison.Ordinal);
        lock(recent){
            if(now<overflowUntil)return 0;
            long match=0;
            for(int i=0;i<recent.Length;i++){
                var seen=recent[i];
                if(seen.Id==0 || now<seen.At || now-seen.At>=Lifetime || !seen.Matches(hash,text.Length))continue;
                var cue=cues[i];
                // Reject a duplicate, a filtered event, or a cue drawn for a different person.
                if(match!=0 || cue.Id!=id || cue.Frame!=frame || (cue.Channel&enabled)==0)return 0;
                if(!cue.Local)
                    foreach(string name in muted)if(name.GetHashCode(StringComparison.Ordinal)==cue.NameHash)return 0;
                match=seen.Id;
            }
            return match;
        }
    }

    public void Clear(){
        lock(recent){
            Array.Clear(recent);Array.Clear(prefixes);Array.Clear(renderPrefixes);Array.Clear(cues);
            overflowUntil=lastArtFrame=0;
        }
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
        int nativeHash=text.GetHashCode(StringComparison.Ordinal);
        int bucket=n==0?-1:Math.Min(Buckets-1,(n-MinPrefix)/Stride);
        int partial=bucket<0?0:string.GetHashCode(text.AsSpan(0,MinPrefix+bucket*Stride),StringComparison.Ordinal);
        lock(recent){
            if(now<overflowUntil)return 0;
            Seen match=default;
            bool abbreviated=false;
            foreach(var line in lines){
                var p=line.Post;
                if(p.NativeId<=0 || p.Channel==SpeechChannel.Plugin || (enabled&p.Channel)==0 ||
                   line.DrawFrame!=frame || now>=line.Until || now<p.Time ||
                   (!p.From.Local && muted.Contains(p.From.Name)))continue;
                var seen=recent[(int)((p.NativeId-1)%Capacity)];
                if(seen.Id!=p.NativeId || now-seen.At>=Lifetime)continue;
                int hash=p.Text.GetHashCode(StringComparison.Ordinal);
                if(!seen.Matches(hash,p.Text.Length))continue;
                // Allow only the exact original event or the complete painted
                // text. Never infer a changed message from a partial hash.
                bool exact=string.Equals(p.Text,text,StringComparison.Ordinal) ||
                    (seen.Hash==nativeHash && seen.Length==text.Length && seen.RenderLength>0);
                if(!exact && (n==0 || p.Text.Length<=n ||
                   !p.Text.AsSpan().StartsWith(text.AsSpan(0,n),StringComparison.Ordinal)))continue;
                if(match.Id!=0)return 0;
                match=seen;
                abbreviated=!exact;
            }
            if(match.Id==0)return 0;
            for(int i=0;i<recent.Length;i++){
                var seen=recent[i];
                if(seen.Id==0 || now-seen.At>=Lifetime || seen.Id==match.Id)continue;
                // Repeating one's own line replaces the preceding local line
                // in the feed. A filtered or unidentified echo cannot qualify.
                if(match.Local && seen.Local && seen.Id<match.Id &&
                   seen.Length==match.Length && seen.Hash==match.Hash)continue;
                if(seen.Matches(nativeHash,text.Length) || seen.Matches(match.Hash,match.Length) ||
                   (match.RenderLength>0 && seen.Matches(match.RenderHash,match.RenderLength)))return 0;
                if(bucket>=0 && ((seen.Length>n && prefixes[i*Buckets+bucket]==partial) ||
                   (seen.RenderLength>n && renderPrefixes[i*Buckets+bucket]==partial)))return 0;
            }
            shortened=abbreviated;
            return match.Id;
        }
    }
}
