using System.Globalization;
using System.Text;
using System.Security.Cryptography;

namespace SignalChat;

// Only locally verified identities are attached to these records. No name is accepted on the wire.
public record Message(string Text, int Mood, SymbolArt? Art, string Missing = "", int Angle=Protocol.DefaultAngle);
public static class Protocol
{
    static readonly string[] Legacy = ["Calm","Cheer","Focus","Shock","Worry","Wink","Fury"];
    public const int MaxText = 150;
    public const int Life = 25;
    public const int DefaultAngle = 1;
    public const int DefaultInwardDegrees = 12;
    static readonly UTF8Encoding Utf = new(false,true);
    public static string Clean(string? s) {
        if(string.IsNullOrEmpty(s))return "";
        var sb = new StringBuilder();
        foreach (var r in s.EnumerateRunes()) {
            if (sb.Length+r.Utf16SequenceLength>MaxText)break;
            if(Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)continue;
            sb.Append(r.ToString());
        }
        return sb.ToString().Trim();
    }
    public static readonly string[] Poses=["Neutral","Smile","Angry","Sad","Suspicious","Eyes shut","Silent","Big smile","Wink"];
    public static readonly string[] Angles=[$"Inward {DefaultInwardDegrees}°","Three-quarter","Above","Below","Side"];
    public static bool Command(string command,string args,out Message result){
        result=new("",-1,null);
        if(command.Length!=4||!command.StartsWith("/ci",StringComparison.OrdinalIgnoreCase)||
             command[3] is <'1' or >'9')return false;
        args=args.Trim();
        int angle=DefaultAngle;
        var tokens=args.Split(' ',2,StringSplitOptions.TrimEntries);
        if(tokens[0].Length>0 && tokens[0].All(char.IsAsciiDigit)){
            if(tokens[0].Length!=1 || tokens[0][0] is <'1' or >'5')return false;
            angle=tokens[0][0]-'0';
            args=tokens.Length==2?tokens[1]:"";
        }
        else if(tokens[0].Length>0)return false;
        if(args.Length>MaxText)return false;
        result=new(Clean(args),command[3]-'1',null,Angle:angle);
        return true;
    }
    public static string Pack(Message item,long ts) {
        var msg=Convert.ToBase64String(Utf.GetBytes(Clean(item.Text)));
        if(item.Art!=null && Utf.GetByteCount(Clean(item.Text))>255)throw new ArgumentException("Use up to 255 UTF-8 bytes with a visual.");
        if(item.Mood is < -1 or >8 || item.Angle is <1 or >5 ||
           (item.Mood<0 && msg=="" && item.Art==null))throw new ArgumentException("Invalid message");
        string art=item.Art==null?"":ArtCode.Encode(item.Art);
        var id=Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        var s=item.Mood<0?FormattableString.Invariant($"PC2|{ts}|{id}|-1|{msg}|{art}"):
            FormattableString.Invariant($"PC3|{ts}|{id}|{item.Mood}|{msg}|{art}|{item.Angle}");
        if(s.Length>4040)throw new ArgumentException("Too much data");
        return s;
    }
    static int Translate(int legacy)=>legacy switch{-1=>-1,0=>0,1=>7,2=>4,3=>4,4=>3,5=>8,6=>2,_=>-2};
    public static Message? Unpack(string? packet,long now,out string id) {
        id="";
        if(packet==null || packet.Length is <35 or >4040)return null;
        string[] x=packet.Split('|');
        bool newer=x[0]=="PC3";
        if((!newer && x[0]!="PC2")|| x.Length!=(newer?7:6) || x[2].Length!=24 || !x[2].All(char.IsAsciiHexDigit)
          || !long.TryParse(x[1],NumberStyles.None,CultureInfo.InvariantCulture,out long t)||t<now-Life||t>now+5
          || !int.TryParse(x[3],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int mood)
          || (newer ? mood is <0 or >8 : mood is <-1 or >6)
          || x[4].Length>800 || x[5].Length>ArtCode.MaxCodeLength)return null;
        int angle=DefaultAngle;
        if(!newer)mood=Translate(mood);
        else if(x[6].Length!=1 || (angle=x[6][0]-'0') is <1 or >5)return null;
        try {
            var text=Utf.GetString(Convert.FromBase64String(x[4]));
            if(text.Length>MaxText || Clean(text)!=text)return null;
            var art=x[5]==""?null:ArtCode.Decode(x[5]);
            if(art==null && (x[5]!=""||(text==""&&mood<0)))return null;
            id=x[2];return new(text,mood,art,Angle:angle);
        }catch(Exception e) when(e is FormatException or ArgumentException){return null;}
    }
    public static string Cue(Message item){
        var parts=new List<string>();
        if(item.Mood>=0){
            parts.Add($"ci{item.Mood+1}.{item.Angle}");
        }
        if(item.Art is {} a)parts.Add(a.Key);
        if(parts.Count==0)parts.Add("Chat");
        return ("[PSO2 "+string.Join(" ",parts)+"] "+Clean(item.Text)).TrimEnd();
    }
    public static Message? ReadCue(string? s,IEnumerable<SymbolArt> shelf){
        if(s==null||s.Length>220||!s.StartsWith("[PSO2 ",StringComparison.Ordinal))return null;
        int end=s.IndexOf(']');
        if(end<7||end>48 || (end+1<s.Length && s[end+1]!=' '))return null;
        var content=s[(end+1)..].Trim();
        if(content.Length>MaxText)return null;
        string text=Clean(content);
        int mood=-1,angle=DefaultAngle;SymbolArt? art=null;string missing="";
        string[] parts=s[6..end].Split(' ');
        if(parts.Length>2)return null;
        foreach(string word in parts){
            int pose=Array.IndexOf(Legacy,word);
            if(pose>=0 && mood==-1)mood=Translate(pose);
            else if(word.Length==5 && word.StartsWith("ci",StringComparison.Ordinal) && word[3]=='.' &&
               word[2] is >='1' and <='9' && word[4] is >='1' and <='5' && mood==-1){
                mood=word[2]-'1';angle=word[4]-'0';
            }else if(word.Length==16 && word.All(char.IsAsciiHexDigit) && art==null && missing==""){
                art=shelf.FirstOrDefault(a=>a.Key==word);
                if(art==null)missing=word;
            }else if(word!="Chat" || parts.Length!=1)return null;
        }
        return text==""&&art==null&&missing==""&&mood<0?null:new(text,mood,art,missing,angle);
    }
}
public sealed class Throttle {
    readonly Dictionary<string,long> seen=new(StringComparer.Ordinal);
    readonly Dictionary<string,long> speakers=new(StringComparer.Ordinal);
    readonly Queue<long> total=new();
    // Only authenticated Snowcloak cut-ins can arrive in a provider batch.
    // Keep the global limit, TTL, nonce and per-speaker burst limit independent.
    readonly Dictionary<string,Queue<long>> bursts=new(StringComparer.Ordinal);
    public int Limited {get;private set;}
    public bool Allow(string speaker,string nonce,long timeMs,bool verifiedCutIn=false){
        while(total.TryPeek(out var first) && timeMs-first>=10000)total.Dequeue();
        if(seen.Count>0)foreach(var k in seen.Where(x=>timeMs-x.Value>=35000).Select(x=>x.Key).ToArray())seen.Remove(k);
        string id=speaker+"|"+nonce;
        if(seen.ContainsKey(id))return false;
        if(total.Count>=16){Limited++;return false;}
        if(verifiedCutIn){
            if(!bursts.TryGetValue(speaker,out var recent)){
                foreach(var s in bursts.Where(b=>timeMs-b.Value.Last()>=10000).Select(b=>b.Key).ToArray())bursts.Remove(s);
                bursts[speaker]=recent=new();
            }
            while(recent.TryPeek(out var oldest) && timeMs-oldest>=10000)recent.Dequeue();
            if(recent.Count>=5){Limited++;return false;}
            recent.Enqueue(timeMs);
        }else if(speakers.TryGetValue(speaker,out long prev)&&timeMs-prev<2500){Limited++;return false;}
        seen.Add(id,timeMs);
        if(speakers.Count>256)speakers.Clear();
        speakers[speaker]=timeMs;total.Enqueue(timeMs);return true;
    }
}
