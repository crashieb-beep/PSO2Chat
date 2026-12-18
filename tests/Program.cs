using SignalChat;
using System.Text;
static void Check(bool ok,string test){if(!ok)throw new InvalidOperationException(test);}
const long now=1760000000;
var rng=new Random(42);
var data=new byte[640*400*4];
rng.NextBytes(data);
for(int i=3;i<data.Length;i+=4)data[i]=255;
var art=ArtCode.Import(data,640,400);
Check(art.Bytes.Length<=2700 && art.Quality>=67,"Bounded compression");
var again=ArtCode.Decode(ArtCode.Encode(art));
Check(again?.Key==art.Key && again.Bytes.SequenceEqual(art.Bytes),"Exact receiver bytes");
var m=new Message(new string('海',85),1,art);
string cue=Protocol.Cue(m);
Check(cue==$"[PSO2 Cheer {art.Key}] {m.Text}","Cue format");
var r=Protocol.ReadCue(cue,[art]);
Check(r?.Text==m.Text && r!.Mood==1 && r.Art?.Key==art.Key,"Cue round trip");
var p=Protocol.Pack(m,now);
Check(Encoding.UTF8.GetByteCount(p)<=4040,"Payload size");
r=Protocol.Unpack(p,now,out var nonce);
Check(nonce.Length==24 && r?.Text==m.Text && r!.Art!.Bytes.SequenceEqual(art.Bytes),"Pair round trip");
Check(Protocol.Unpack(p,now+26,out _)==null && Protocol.Unpack(p,now-6,out _)==null,"Expiry");
Check(Protocol.Unpack(p+"_",now,out _)==null,"Malformed data");
var tag=Protocol.Cue(new("",-1,art));
Check(Protocol.ReadCue(tag,[])?.Missing==art.Key,"Custom art missing");
Check(Protocol.ReadCue(tag,[art])?.Art==art,"Custom lookup");
Check(Protocol.Clean("\u0001\u0002Hello \u202EWorld")=="Hello World","Formatting controls");
Check(Protocol.ReadCue("[PSO2 Chat] Hello",[])?.Text=="Hello","Chat");
Check(Protocol.ReadCue("[PSO2 Nope] Hello",[])==null,"Unknown command");
Check(Protocol.ReadCue("No tags here",[])==null,"Ordinary chat");
Check(Protocol.ReadCue("[PSO2 Cheer Fox Heart] test",[])==null,"Extra token");
var spam=new Throttle();
Check(spam.Allow("one","a",1000) && !spam.Allow("one","b",2000) && !spam.Allow("one","a",4600) && spam.Allow("one","b",5000),"Rate and replay");
for(int i=0;i<4;i++)Check(spam.Allow("p"+i,"c",5500),"Burst");
Check(!spam.Allow("seventh","d",5600) && spam.Allow("seventh","d",15000),"Global rate");
for(int i=0;i<10000;i++){
    string bad="PC2|"+Convert.ToBase64String(Guid.NewGuid().ToByteArray())+new string('|',rng.Next(10));
    Check(Protocol.Unpack(bad,now,out _)==null,"Unexpected malformed packet");
    Check(ArtCode.Decode(bad)==null,"Unexpected symbol");
}
foreach(var path in args){
    var src=ImageInput.Load(Path.GetFullPath(path));
    var a=ArtCode.Import(src.Rgba,src.Width,src.Height);
    var payload=Protocol.Pack(new("Good run!",1,a),now);
    var rec=Protocol.Unpack(payload,now,out _)!.Art!;
    var before=WebPicture.Decode(a.Bytes);
    var after=WebPicture.Decode(rec.Bytes);
    Check(before.Rgba.SequenceEqual(after.Rgba),"Sender and receiver display");
    Console.WriteLine($"{Path.GetFileName(path)}    {a.Width}x{a.Height}    Q{a.Quality}    {a.Bytes.Length} B    packet {payload.Length} B");
    if(Environment.GetEnvironmentVariable("PSO2_PREVIEWS") is {} dst)
        File.WriteAllBytes(Path.Combine(dst,Path.GetFileNameWithoutExtension(path)+".webp"),rec.Bytes);
}
Console.WriteLine("Picture format, limits, payload, replay and cue checks passed.");
