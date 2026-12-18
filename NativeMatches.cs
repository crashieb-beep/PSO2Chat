namespace SignalChat;

// The player bubble UI exposes text but no stable actor ID. A duplicate from
// another sender (even in a disabled channel) must not hide the wrong bubble.
// Keep only short-lived salted hashes for collision checks, never a chat log.
internal sealed class NativeMatches {
    readonly record struct Seen(long At,int Hash,int Length,long Id);
    readonly Seen[] recent=new Seen[96];
    long issued,overflowUntil;

    public long Observe(string text,long now){
        if(text.Length==0)return 0;
        lock(recent){
            int index=(int)(issued%recent.Length);
            var prev=recent[index];
            if(prev.Id!=0 && now-prev.At<14000)overflowUntil=prev.At+14000;
            var id=++issued;
            recent[index]=new(now,text.GetHashCode(StringComparison.Ordinal),text.Length,id);
            return id;
        }
    }

    public void Clear(){
        lock(recent){Array.Clear(recent);overflowUntil=0;}
    }

    public bool Replaces(string text,IReadOnlyList<SpeechLine> lines,SpeechChannel enabled,
                         IReadOnlySet<string> muted,long now,long frame){
        if(text.Length==0 || frame==0 || enabled==SpeechChannel.None)return false;
        long id=0;
        foreach(var line in lines){
            var p=line.Post;
            if(p.NativeId==0 || p.Channel==SpeechChannel.Plugin || (enabled&p.Channel)==0 ||
               line.DrawFrame!=frame || now>=line.Until || now<p.Time ||
               (!p.From.Local && muted.Contains(p.From.Name)) ||
               !string.Equals(p.Text,text,StringComparison.Ordinal))continue;
            if(id!=0)return false;
            id=p.NativeId;
        }
        if(id==0)return false;
        int hash=text.GetHashCode(StringComparison.Ordinal);
        lock(recent){
            if(now<overflowUntil)return false;
            bool found=false;
            foreach(var seen in recent){
                if(seen.Id==0 || now-seen.At>=14000 || seen.Hash!=hash || seen.Length!=text.Length)continue;
                if(seen.Id!=id)return false;
                found=true;
            }
            return found;
        }
    }
}
