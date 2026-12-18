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
    public static BalloonText Parse(string value){
        if(value.Length<5 || value[0]!='/')return new(BubbleStyle.Normal,value);
        int i=value.IndexOf(' ');
        var kind=StyleFor(i<0?value:value[..i]);
        if(kind==BubbleStyle.Normal || i<0)return new(BubbleStyle.Normal,value);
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
