using SignalChat;
using System.Text;
using System.Numerics;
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
Check(cue==$"[PSO2 ci2.1 {art.Key}] {m.Text}","Cue format");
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
foreach(var bad in new[]{"4Oops","0","6 hi","11","-1","3.0","9","oops","5oops Hi"}){
    Check(!Protocol.Command("/ci2",bad,out _),"Invalid angle '"+bad+"'");
}
Check(!Protocol.Command("/ci0","1",out _)&&!Protocol.Command("/ci10","1",out _),"Invalid expression");
Check(Protocol.Command("/ci9","",out var def) && def.Text=="" && def.Angle==1,"Default angle");
for(int e=1;e<=9;e++)for(int a=1;a<=5;a++){
    foreach(string suffix in new[]{"","  "," Hey, you!","  42   apples!","  おはよう 👋"," /ci6 3"}){
        Check(Protocol.Command("/ci"+e,a+suffix,out var result) && result.Text==suffix.Trim() && result.Angle==a && result.Mood==e-1,"Parsing");
        var rec=Protocol.Unpack(Protocol.Pack(result,now),now,out _);
        Check(rec!=null && rec.Text==result.Text && rec.Angle==a && rec.Mood==e-1 && rec.Art==null,"Speech roundtrip");
        var local=Protocol.ReadCue(Protocol.Cue(result),[]);
        Check(local?.Text==result.Text && local!.Mood==e-1 && local.Angle==a,"Cue speech");
    }
}
var imageOnly=Protocol.Unpack(Protocol.Pack(new("",-1,art),now),now,out _)!;
Check(imageOnly.Art!=null && imageOnly.Mood==-1 && imageOnly.Text=="","No automatic portrait");
var together=new Message(new string('海',85),8,art,Angle:5);
var encoded=Protocol.Pack(together,now);
var received=Protocol.Unpack(encoded,now,out _)!;
Check(received.Art!=null&&received.Mood==8&&received.Angle==5&&encoded.Length<=4040,"Pair combined");
var combinedCue=Protocol.ReadCue(Protocol.Cue(together),[together.Art!]);
Check(combinedCue?.Art?.Key==together.Art!.Key && combinedCue.Mood==8 && combinedCue.Angle==5,"Combined cue");
var screen=new Marquee<int>();
for(int i=0;i<9;i++)screen.Add(i,1000+i,8,5000);
Check(screen.Slots.Select(s=>s!.Value).SequenceEqual(Enumerable.Range(0,8)),"Eight simultaneous");
screen.Tick(6000,8,5000);Check(screen.Slots[0]?.Value==8,"Queue replaces an expired slot");
screen.Tick(15000,8,5000);Check(screen.Slots.All(s=>s==null),"Expiry");
foreach(var view in new System.Numerics.Vector2[]{new(1280,720),new(1920,1080),new(3440,1440),new(3840,2160)}){
    for(int limit=1;limit<=8;limit++)for(int i=0;i<limit;i++){
        var (xy,k)=Marquee<int>.Locate(view,i,limit,1.6f,.85f);
        Check(xy.X>=0&&xy.Y>=0&&xy.X+434*k<=view.X&&xy.Y+254*k<=view.Y,"On-screen bounds");
        for(int j=0;j<i;j++){
            var v=Marquee<int>.Locate(view,j,limit,1.6f,.85f).Origin;
            Check(Math.Abs(xy.X-v.X)>=432*k || Math.Abs(xy.Y-v.Y)>=254*k,"No overlapping slots");
        }
    }
}
Console.WriteLine($"45 poses x 6 commands, three post types, eight slots, 144 placements passed. Combined packet {encoded.Length} bytes.");
foreach(var height in new[]{.9f,1.45f,1.7f,2.3f,float.NaN})
foreach(var front in new[]{0f,1f,3.14f})
foreach(var f in new[]{0f,2f,3f,4f,5.5f,float.NaN}){
    var origin=new Vector3(2,4,-7);
    var positions=new HashSet<Vector3>();
    for(int i=1;i<=5;i++){
        var (cam,center)=PortraitMath.Orbit(origin,front,i,height,height<1,f);
        Check(float.IsFinite(cam.Length()) && center.Y>origin.Y && positions.Add(cam),"Distinct, finite viewpoints");
        Check(i==3 ? cam.Y>center.Y : i==4 ? cam.Y<center.Y : cam.Y==center.Y,"Vertical angle");
        if(f>0){
            float width=2*Vector3.Distance(cam,center)/f;
            Check(width is >.79f and <1.13f,"Stable portrait crop");
        }
    }
}
Console.WriteLine("450 camera placements passed.");
var spam=new Throttle();
Check(spam.Allow("one","a",1000) && !spam.Allow("one","b",2000) && !spam.Allow("one","a",4600) && spam.Allow("one","b",5000),"Rate and replay");
for(int i=0;i<14;i++)Check(spam.Allow("p"+i,"c",5500),"Burst");
Check(!spam.Allow("seventeenth","d",5600) && spam.Allow("seventeenth","d",15000),"Global rate");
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
