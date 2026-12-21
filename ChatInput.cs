using System.Globalization;
namespace SignalChat;

// Numbers follow the unfiltered Library order. A prefix selects favorites or recent.
internal sealed class ChatInput(IReadOnlyList<SymbolArt> saved,IReadOnlyList<SymbolArt> recent,ISet<string> favorites) {
    public const int SavedLimit=96;
    public enum Delivery { Local, Share, Cue, Channel }
    public enum Album { Saved, Favorites, Recent }
    public IEnumerable<SymbolArt> Pictures(Album album)=>album switch {
        Album.Recent=>recent,
        Album.Favorites=>saved.Where(a=>favorites.Contains(a.Key)),
        _=>saved
    };
    public static (string Word,string Tail) Split(string line){
        var parts=line.Trim().Split(' ',2,StringSplitOptions.TrimEntries);
        return (parts[0].ToLowerInvariant(),parts.Length==2?parts[1]:"");
    }
    public static bool Number(string s,out int n)=>int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n) && n>0;
    // Expand only a complete command token. Never interpret a caption as a new command.
    public static (string Word,string Tail) SplitCommand(string line){
        var (word,tail)=Split(line);
        string token=word.StartsWith('/')?word[1..]:word;
        if(token=="sa")return ("sa",tail);
        if(token.StartsWith("sa",StringComparison.Ordinal) && token.Length>2 && token[2]!='0' &&
           Number(token[2..],out int slot) && slot<=SavedLimit)
            return ("sa",tail.Length==0?token[2..]:$"{token[2..]} {tail}");
        return (word,tail);
    }
    // The shell stores a signed index. Idle is -1 and a macro starts at line 0.
    // Both /toge and /pso2chat toge (and both Moya forms) pass this gate.
    public static bool TryStylePost(string command,string args,int? macroLine,out string line,out string error){
        line="";
        if(macroLine is null){
            error="FFXIV chat is unavailable. Nothing sent.";
            return false;
        }
        if(macroLine>=0){
            error="A game macro is running. Wait for it to finish before posting. Nothing sent.";
            return false;
        }
        if(BalloonText.TryGameLine(command,args,out line,out error))return true;
        error+=" Use /pso2chat preview toge Hello for a private test.";
        return false;
    }

    public SymbolArt? Find(string id){
        if(id.Length==16 && id.All(char.IsAsciiHexDigit))
            return saved.Concat(recent).FirstOrDefault(a=>a.Key.Equals(id,StringComparison.OrdinalIgnoreCase));
        var album=id.ToLowerInvariant() switch {
            ['f',..]=>Album.Favorites,
            ['r',..]=>Album.Recent,
            _=>Album.Saved
        };
        if(album!=Album.Saved)id=id[1..];
        return Number(id,out var n)?Pictures(album).ElementAtOrDefault(n-1):null;
    }

    // Never infer sharing from a caption or from the broadcast preference for /ci.
    // Parse the complete post before resolving any delivery action.
    public Message? Post(string line,out Delivery delivery,out string error){
        delivery=Delivery.Local;
        error="Try /sa1 or /pso2chat preview ci8 2.";
        var (word,tail)=SplitCommand(line);
        bool channel=word=="sa";
        bool share=word=="share";
        bool cue=word=="cue";
        if(share || cue || word=="preview")(word,tail)=SplitCommand(tail);
        SymbolArt? picture=null;
        if(word is "sa" or "art"){
            var (id,caption)=Split(tail);
            picture=Find(id);
            if(picture==null){
                error=saved.Count==0 && Number(id,out _) ?
                    "No saved pictures. Use /pso2chat import, save a picture and try /sa1." :
                    "Picture unavailable. Use /pso2chat list, list favorites or list recent.";
                return null;
            }
            (word,tail)=Split(caption);
            if(!word.StartsWith("/ci",StringComparison.Ordinal) &&
                !(word.StartsWith("ci",StringComparison.Ordinal) && word.Length>2 && char.IsAsciiDigit(word[2]))){
                word="";
                tail=caption;
            }
        }
        Message result;
        if(word=="" && picture!=null){
            if(tail.Length>Protocol.MaxText){error="Picture captions allow up to 150 characters.";return null;}
            result=new(Protocol.Clean(tail),-1,picture);
        }else if(BalloonText.StyleFor(word.StartsWith('/')?word:"/"+word)!=BubbleStyle.Normal){
            var spoken=(word.StartsWith('/')?word:"/"+word)+" "+tail;
            if(spoken.Length>Protocol.MaxText || Protocol.Clean(tail).Length==0){error="Enter a line of up to 150 characters including the style.";return null;}
            result=new(Protocol.Clean(spoken),-1,null);
        }
        else{
            string token=word.StartsWith('/')?word:"/"+word;
            if(!Protocol.Command(token,tail,out var cut)){
                error="Use ci1 to ci9, with an optional angle 1 to 5 and up to 150 characters.";
                return null;
            }
            result=cut with {Art=picture};
        }
        delivery=share?Delivery.Share:cue?Delivery.Cue:channel?Delivery.Channel:Delivery.Local;
        error="";
        return result;
    }
}
