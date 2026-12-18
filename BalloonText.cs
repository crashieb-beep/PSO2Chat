using System.Globalization;
using System.Text;

namespace SignalChat;

internal enum BubbleStyle { Normal, Burst, Thought }
internal readonly record struct BalloonText(BubbleStyle Style,string Text){
    public static BubbleStyle StyleFor(string token)=>token.ToLowerInvariant() switch{
        "/toge"=>BubbleStyle.Burst,
        "/moya"=>BubbleStyle.Thought,
        _=>BubbleStyle.Normal
    };
    // A visible prefix keeps the game entry plain text, even when the user's
    // own message starts with a slash. Never pass commands or payloads through.
    const string BurstTag="[toge]",ThoughtTag="[moya]";
    public static bool TryGameLine(string command,string args,out string line,out string error){
        line="";
        error="Use /toge or /moya followed by a message to post in the current FFXIV channel.";
        string tag=StyleFor(command) switch{
            BubbleStyle.Burst=>BurstTag,
            BubbleStyle.Thought=>ThoughtTag,
            _=>""
        };
        if(tag.Length==0 || string.IsNullOrWhiteSpace(args))return false;
        error="Use a single line of plain text without control codes or chat placeholders. Nothing sent.";
        foreach(var rune in args.EnumerateRunes()){
            if(rune==Rune.ReplacementChar || Rune.GetUnicodeCategory(rune) is
               UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or
               UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)return false;
        }
        int start=args.IndexOf('<');
        if(start>=0 && args.IndexOf('>',start+1)>=0)return false;
        var candidate=tag+" "+args.Trim();
        if(Encoding.UTF8.GetByteCount(candidate)>500){
            error="Message too long. Allow 493 UTF-8 bytes for the text plus the chat tag. Nothing sent.";
            return false;
        }
        line=candidate;
        error="";
        return true;
    }

    public static BalloonText Parse(string value){
        if(value.Length<5 || value[0] is not ('/' or '['))return new(BubbleStyle.Normal,value);
        int i=value.IndexOf(' ');
        if(i<0)return new(BubbleStyle.Normal,value);
        var token=value[..i];
        var kind=token switch{
            BurstTag=>BubbleStyle.Burst,
            ThoughtTag=>BubbleStyle.Thought,
            _=>StyleFor(token)
        };
        if(kind==BubbleStyle.Normal)return new(BubbleStyle.Normal,value);
        var rest=value[(i+1)..].TrimStart();
        return rest.Length==0?new(BubbleStyle.Normal,value):new(kind,rest);
    }

    // Freeze the line breaks using the actual UI font. No second wrapping pass
    // during animation, and no splitting emoji, combining marks or surrogate pairs.
    public static string Wrap(string text,float width,Func<string,float> measure,out int count){
        count=1;
        if(text.Length==0 || measure(text)<=width)return text;
        var positions=StringInfo.ParseCombiningCharacters(text);
        var sb=new StringBuilder(text.Length+24);
        int start=0;
        while(start<positions.Length){
            int a=positions[start],lo=start+1,hi=positions.Length;
            while(lo<hi){
                int mid=lo+(hi-lo+1)/2;
                int b=mid==positions.Length?text.Length:positions[mid];
                if(measure(text[a..b])<=width)lo=mid;
                else hi=mid-1;
            }
            int stop=lo;
            if(stop<positions.Length){
                for(int i=stop;i>start;i--){
                    if(text[positions[i]]==' '){stop=i;break;}
                }
            }
            int end=stop==positions.Length?text.Length:positions[stop];
            if(start!=0){sb.Append('\n');count++;}
            sb.Append(text,a,end-a);
            start=stop;
            while(start<positions.Length && text[positions[start]]==' ')start++;
        }
        return sb.ToString();
    }
}
