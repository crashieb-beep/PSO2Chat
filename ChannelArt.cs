using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
namespace SignalChat;

// Only an in-channel echo provides the one-use key. Pair transports carry the sealed
// bytes alone. Bind the key to the local chat event's sender, home world and channel.
internal static class ChannelArt {
    const string Marker="[PSO2 SA ", Prefix="PC2|SA|";
    static readonly UTF8Encoding Utf=new(false,true);
    public static string NewCue()=>Marker+Convert.ToHexString(RandomNumberGenerator.GetBytes(16))+"]";
    // Linkshell numbers reflect each member's personal ordering.
    static string Scope(string channel)=>channel.StartsWith("CWLS",StringComparison.Ordinal)?"CWLS":
        channel.StartsWith("LS",StringComparison.Ordinal)?"LS":channel;
    static byte[] Context(string name,uint world,string channel)=>
        Utf.GetBytes(FormattableString.Invariant($"PSO2/SA/1|{name}|{world}|{Scope(channel)}"));
    public static bool CueId(string line,out string id){
        id="";
        if(line.Length!=Marker.Length+33 || !line.StartsWith(Marker,StringComparison.Ordinal) || line[^1]!=']')return false;
        var hex=line.AsSpan(Marker.Length,32);
        foreach(char c in hex)if(!char.IsAsciiHexDigitUpper(c))return false;
        id=Convert.ToHexString(SHA256.HashData(Convert.FromHexString(hex)).AsSpan(0,12));
        return true;
    }
    public static bool PacketId(string packet,out string id){
        id="";
        if(packet.Length is <90 or >4040 || !packet.StartsWith(Prefix,StringComparison.Ordinal) || packet[31]!='|')return false;
        id=packet.Substring(Prefix.Length,24);
        return id.All(char.IsAsciiHexDigitUpper);
    }
    public static int PacketSize(Message item){
        if(item.Art==null || item.Art.Bytes.Length is 0 or >ArtCode.MaxBytes ||
           item.Mood is <-1 or >8 || item.Angle is <1 or >5 || Protocol.Clean(item.Text)!=item.Text ||
           Utf.GetByteCount(item.Text)>255)return 0;
        return 32+Base64Url.GetEncodedLength(39+Utf.GetByteCount(item.Text)+item.Art.Bytes.Length);
    }
    public static string Seal(Message item,string cue,string name,uint world,string channel,long time){
        if(PacketSize(item)==0 || !CueId(cue,out var id) || world==0 || name=="" || channel=="")throw new ArgumentException();
        var caption=Utf.GetBytes(item.Text);
        var plain=new byte[11+caption.Length+item.Art!.Bytes.Length];
        BinaryPrimitives.WriteInt64LittleEndian(plain,time);
        plain[8]=(byte)(item.Mood+1);plain[9]=(byte)item.Angle;plain[10]=(byte)caption.Length;
        caption.CopyTo(plain,11);item.Art.Bytes.CopyTo(plain,11+caption.Length);
        var data=new byte[28+plain.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0,12));
        using var cipher=new AesGcm(Convert.FromHexString(cue.AsSpan(Marker.Length,32)),16);
        cipher.Encrypt(data.AsSpan(0,12),plain,data.AsSpan(28),data.AsSpan(12,16),Context(name,world,channel));
        return Prefix+id+"|"+Base64Url.EncodeToString(data);
    }
    public static Message? Open(string packet,string cue,string name,uint world,string channel,long now){
        if(!PacketId(packet,out var id) || !CueId(cue,out var key) || key!=id || world==0 || name=="" || channel=="")return null;
        try{
            var data=Base64Url.DecodeFromChars(packet.AsSpan(32));
            if(data.Length<40 || Base64Url.EncodeToString(data)!=packet[32..])return null;
            var plain=new byte[data.Length-28];
            using var cipher=new AesGcm(Convert.FromHexString(cue.AsSpan(Marker.Length,32)),16);
            cipher.Decrypt(data.AsSpan(0,12),data.AsSpan(28),data.AsSpan(12,16),plain,Context(name,world,channel));
            var sent=BinaryPrimitives.ReadInt64LittleEndian(plain);
            int len=plain[10],first=11+len;
            if(sent<now-Protocol.Life || sent>now+5 || plain[8]>9 || plain[9] is <1 or >5 ||
                first>=plain.Length || plain.Length-first>ArtCode.MaxBytes)return null;
            var text=Utf.GetString(plain,11,len);
            if(Protocol.Clean(text)!=text)return null;
            var art=ArtCode.Decode(Base64Url.EncodeToString(plain.AsSpan(first)));
            return art==null?null:new(text,plain[8]-1,art,Angle:plain[9]);
        }catch(Exception e)when(e is CryptographicException or ArgumentException or FormatException){return null;}
    }
}

internal sealed class ChannelInbox {
    internal readonly record struct Key(string Name,uint World,string Id);
    internal sealed class Entry(long now) {
        public readonly long Start=now;
        public string Cue="",Channel="",Packet="";
        public long Audio;
        public bool Snow,Relay;
        public ulong Actor;
    }
    readonly Dictionary<Key,Entry> entries=[];
    public int Count=>entries.Count;
    Entry? Lookup(Key k,long now){
        if(k.Name=="" || k.World==0)return null;
        if(entries.TryGetValue(k,out var old) && now-old.Start<Protocol.Life*1000)return old;
        if(entries.Count>=96)return null;
        return entries[k]=new(now);
    }
    public void Observe(string name,uint world,string channel,string line,long now,long audio){
        if(!ChannelArt.CueId(line,out var id) || Lookup(new(name,world,id),now) is not {} e || e.Cue!="")return;
        e.Cue=line;e.Channel=channel;e.Audio=audio;
    }
    public bool Accept(string name,uint world,ulong actor,string packet,bool snow,long now){
        if(!ChannelArt.PacketId(packet,out var id))return false;
        if(Lookup(new(name,world,id),now) is {} e &&
           (e.Packet=="" || (e.Packet==packet && e.Actor==actor))){
            e.Packet=packet;e.Actor=actor;e.Snow|=snow;e.Relay|=!snow;
        }
        return true;
    }
    public IEnumerable<(Key Key,Entry Data)> Drain(long now,bool snow,bool relay){
        if(entries.Count==0)yield break;
        foreach(var (k,e) in entries){
            e.Snow&=snow;e.Relay&=relay;
            if(now-e.Start>=Protocol.Life*1000 || (!snow && !relay) || (e.Packet!="" && !e.Snow && !e.Relay)){
                entries.Remove(k);continue;
            }
            if(e.Packet=="" || e.Cue=="")continue;
            entries.Remove(k);
            yield return (k,e);
        }
    }
    public void Clear()=>entries.Clear();
}
