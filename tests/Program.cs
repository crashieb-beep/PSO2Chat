using SignalChat;
using System.Text;
using System.Numerics;
static void Check(bool ok,string test){if(!ok)throw new InvalidOperationException(test);}
ChestChecks.Run();
PortraitChecks.Run();
{
    var remote=new SpeakerKey(1234,17,"Test Player");
    Check(PortraitMatch.Identity(remote,false,42,1234,17,"Test Player"),"Current remote actor");
    Check(!PortraitMatch.Identity(remote,false,42,4567,17,"Test Player"),"Reused object index");
    Check(!PortraitMatch.Identity(remote,false,42,1234,18,"Test Player"),"Same name on another world");
    Check(!PortraitMatch.Identity(remote,false,42,1234,17,"Other Player"),"Changed name");
    Check(!PortraitMatch.Identity(remote,false,0,1234,17,"Test Player"),"Cannot borrow self");
    Check(!PortraitMatch.Identity(remote,false,443,1234,17,"Test Player"),"Cannot use portrait clones");
    Check(PortraitMatch.Identity(remote,true,0,1234,17,"Test Player"),"Local actor");
    var order=PortraitMatch.Order.ToArray();
    Check(order[0]==3 && order.Order().SequenceEqual(Enumerable.Range(0,8)),"Matched slot policy");
    var rows=new Dictionary<(int,ushort,byte),uint>{{(1,101,2),80},{(1,203,1),210},{(0,101,2),97}};
    Check(PortraitMatch.RemoteItem(rows,1,101,2,203,1,true,out var fb)==80&&!fb,"Visible top wins");
    Check(PortraitMatch.RemoteItem(rows,1,101,9,203,1,true,out fb)==210&&fb,"Unknown top uses own compatible base");
    Check(PortraitMatch.RemoteItem(rows,1,101,9,203,1,false,out fb)==0&&fb,"No incompatible base item");
    Check(PortraitMatch.RemoteItem(rows,0,101,9,203,1,true,out fb)==0&&fb,"Unknown hat does not use body row");
    Check(PortraitMatch.RemoteItem(rows,0,0,0,101,2,true,out fb)==0&&!fb,"Hidden head stays hidden");
    var sample=new Marquee<Message>();
    var cut=new Message("",1,null,Angle:2);
    var rx=Protocol.Unpack(Protocol.Pack(cut,1234567890),1234567891,out _)!;
    sample.Add(rx,1000,8,4500,true,false,remote);
    var firstView=sample.Slots[0]!;
    Check(firstView.TryStartPortrait(4250)&&firstView.Until==8750,"Remote redraw preserves lifetime");
    sample.Add(rx,4650,8,4500,true,false,remote);
    Check(sample.Slots.Count(v=>v!=null)==1 && sample.Slots[0]!=firstView,"Local replay replaces existing portrait");
    Console.WriteLine("Remote identity, native slot order, modded equipment and redraw checks passed.");
}
var soft=new PortraitLighting();
var original=PortraitLighting.Original;
Check(soft.Fill<original.Fill && soft.Main<original.Main && soft.Horizontal==0 && soft.Vertical==original.Vertical,"Softer central portrait light");
Check(original is {Fill:66,Main:74,Horizontal:25,Vertical:-15},"Original light preset");
Check(soft.Clamped()==soft && original.Clamped()==original,"Lighting presets in range");
var extremeLight=new PortraitLighting{Fill=int.MinValue,Main=int.MaxValue,Vertical=-900,Horizontal=900};
Check(extremeLight.Clamped() is {Fill:0,Main:100,Vertical:-60,Horizontal:90},"Clamp lighting before native conversion");
Check((extremeLight with {Fill=120,Main=-1,Vertical=900,Horizontal=-900}).Clamped() is {Fill:100,Main:0,Vertical:60,Horizontal:-90},"Opposite lighting limits");
Check(System.Text.Json.JsonSerializer.Deserialize<PortraitLighting>("{}")==soft,"Missing light values use soft defaults");
var tuned=soft with {Fill=30,Horizontal=-32};
Check(System.Text.Json.JsonSerializer.Deserialize<PortraitLighting>(System.Text.Json.JsonSerializer.Serialize(tuned))==tuned,"Save and restore local tuning");
Console.WriteLine("Portrait lighting presets, limits and saved settings passed.");
const long now=1760000000;
var rng=new Random(42);
var data=new byte[640*400*4];
rng.NextBytes(data);
for(int i=3;i<data.Length;i+=4)data[i]=255;
var art=ArtCode.Import(data,640,400);
ChatInputChecks.Run(art);
ChannelChecks.Run(art);
SpeechChecks.Run();
NativeChecks.Run();
PopupChecks.Run();
{
    // The button must follow the actual X, including its optional 24-unit shift.
    int checks=0;
    foreach(float scale in new[]{.6f,.8f,.9f,1f,1.2f,1.4f,1.5f,1.75f,2f,3f})
    foreach(var viewport in new[]{Vector2.Zero,new Vector2(-1920,80),new Vector2(2500,-200)})
    foreach(int shift in new[]{0,24})
    foreach(float width in new[]{324,400,600}){
        var close=new Vector2(24+(width-28+shift)*scale,1000-28*scale);
        Vector2 extent=new(28*scale);
        Check(ChatButtonLayout.TryPlace(viewport,new(2560,1080),close,extent,out var pos,out var size),"Chat button must fit");
        var relative=pos-viewport;
        var spacing=relative+size/2-close-extent/2;
        Check(relative.X>=close.X+extent.X-.001f && MathF.Abs(spacing.X-24*scale)<=1.25f &&
              MathF.Abs(spacing.Y)<=.51f && size==new Vector2(MathF.Round(20*scale)),"Aligned beside X, clear of native controls");
        checks++;
    }
    foreach(var (anchor,extent) in new (Vector2,Vector2)[]{
        (new(785,100),new(28)),(new(710,585),new(28)),(new(-1,100),new(28)),
        (new(float.NaN,50),new(28)),(new(50,50),new(0)),(new(50,50),new(28,90)),
        (new(50,50),new(float.PositiveInfinity)),(new(50,50),new(float.NaN))})
        Check(!ChatButtonLayout.TryPlace(Vector2.Zero,new(800,600),anchor,extent,out _,out _),"Hide invalid chat button");
    Console.WriteLine($"{checks} chat button placements and off-screen/invalid guards passed.");
}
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
var timers=new Marquee<Message>();
timers.Add(together,1000,1,2000,waitForPortrait:true,hasSymbol:true);
var slow=timers.Slots[0]!;
timers.Add(together,1100,1,2000,waitForPortrait:true);
timers.Tick(5999,1,2000);
Check(slow.TryStartPortrait(5999) && ReferenceEquals(slow,timers.Slots[0]),"First texture preserves its view");
Check(slow.Start==1000 && slow.Duration==2000 && slow.PortraitStart==5999 && slow.Until==7999,"Independent clocks");
Check(slow.TryStartPortrait(7998) && slow.Until==7999 && !slow.TryStartPortrait(7999),"No extension on subsequent frames");
timers.Tick(7999,1,2000);
var next=timers.Slots[0]!;
Check(next!=slow && next.Start==7999 && next.Until==12999,"Queued portrait waits from placement");
Check(next.CanRenderPortrait(12998) && !next.TryStartPortrait(12999),"Unready portrait times out");
timers.Tick(12999,1,2000);
Check(timers.Slots[0]==null,"Failed portrait releases its slot");
timers.Add(imageOnly,13000,3,9000);
timers.Add(together,13000,3,9000,true,true);
timers.Add(together,13000,3,9000,true,true);
Check(!timers.Slots[0]!.TryStartPortrait(13010) && timers.Slots[0]!.Until==22000,"Plain picture duration");
Check(timers.Slots[1]!=timers.Slots[2] && timers.Slots[2]!.TryStartPortrait(13100),"Independent identical posts");
timers.Tick(18000,3,9000);
Check(timers.Slots[1]!.Until==22000 && !timers.Slots[1]!.CanRenderPortrait(18000),"Long picture survives failed portrait");
timers.Tick(22000,3,9000);
Check(timers.Slots[0]==null && timers.Slots[1]==null && timers.Slots[2]!.Until==22100,"Combined portrait outlasts picture");
timers.Clear();
Check(timers.Slots.All(s=>s==null),"Clear releases active portraits");
Console.WriteLine("Portrait readiness, timeout, queue and independent picture clocks passed.");
var speaker=new SpeakerKey(42,1,"A Player");
Check(speaker.IsValid && !default(SpeakerKey).IsValid && !(speaker with {World=0}).IsValid &&
    !(speaker with {ObjectId=0xE0000000UL}).IsValid && !(speaker with {Speaker=""}).IsValid,"Verified speaker key");
var reactions=new Marquee<Message>();
var hello=new Message("Hello",1,null,Angle:2);
var update=new Message("Changed",7,null,Angle:4);
var separateArt=new Marquee<Message>();
separateArt.Add(imageOnly,10,8,4500,hasSymbol:true,speaker:speaker);
reactions.Add(hello,11,8,4500,true,false,speaker);
var firstPost=reactions.Slots[0]!;
Check(firstPost.TryStartPortrait(15),"First speaker is visible");
reactions.Add(together,20,8,4500,true,true,speaker);
Check(reactions.Slots[0]!.Value==together && reactions.Slots[0]!=firstPost,"Combined post replaces portrait");
reactions.Add(update,21,8,5000,true,false,speaker);
var refreshed=reactions.Slots[0]!;
Check(refreshed.Value==update && refreshed.Speaker==speaker && refreshed.Start==21 &&
      refreshed.TryStartPortrait(100) && refreshed.Until==5100,"Latest caption, expression, camera and full timer");
separateArt.Add(imageOnly,25,8,4500,hasSymbol:true,speaker:speaker);
Check(reactions.Slots.Count(s=>s!=null)==1 && reactions.Slots.Count(s=>s?.Speaker==speaker)==1 &&
    separateArt.Slots[0]!.Value==imageOnly && separateArt.Slots[1]!.Value==imageOnly,"Standalone images stay independent");
foreach(var other in new[]{speaker with {World=2},speaker with {Speaker="B Player"},speaker with {ObjectId=43}})
    reactions.Add(hello,26,8,4500,true,false,other);
Check(reactions.Slots.Count(s=>s?.Speaker!=null)==4,"Each identity component matters");
reactions.Clear();
reactions.Add(imageOnly,100,1,9000);
for(uint i=1;i<=8;i++)reactions.Add(hello,110+i,1,9000,true,false,speaker with {World=i});
reactions.Add(update,200,1,9000,true,false,speaker);
reactions.Tick(9100,1,9000);
Check(reactions.Slots[0]!.Value==update && reactions.Slots[0]!.Speaker==speaker,"Full queue updates in place");
reactions.Tick(9101,8,9000);
Check(reactions.Slots.Count(s=>s?.Speaker==speaker)==1 && reactions.Slots[7]!.Speaker?.World==8,"No stale queued duplicate");
reactions.Clear();
reactions.Add(hello,0,1,9000,true,false,speaker);
reactions.Add(hello,1,1,9000,true,false,speaker with {World=2});
reactions.Add(hello,2,1,9000,true,false,speaker with {World=3});
reactions.Add(hello,4000,1,9000,true,false,speaker);
reactions.Add(update,4500,1,9000,true,false,speaker with {World=2});
reactions.Add(hello,8000,1,9000,true,false,speaker);
reactions.Tick(12500,8,9000);
Check(reactions.Slots[1]!.Value==update && reactions.Slots[2]==null,"Expiry behind refreshed queue entries");
Console.WriteLine("One active or queued portrait per speaker, independent Symbol Art and refreshed timers passed.");
{
    // Active positions survive a refresh and unrelated mutes, even if the queue is full.
    var wall=new Marquee<int>();
    for(int i=0;i<10;i++)wall.Add(i,100+i,8,4000,true,false,new SpeakerKey((ulong)i+1,1,"Guest "+i));
    var preserved=wall.Slots[5];
    wall.Add(30,130,8,4000,true,false,new SpeakerKey(4,1,"Guest 3"));
    Check(wall.Slots[3]!.Value==30 && wall.Slots.Count(x=>x!=null)==8,"Refresh on a full screen");
    wall.RemoveWhere(x=>x is 1 or 8);
    wall.Tick(131,8,4000);
    Check(wall.Slots[1]!.Value==9 && wall.Slots[5]==preserved,"Reuse lowest opening, skipping muted queue entries");
    wall.Tick(5200,8,4000);
    wall.Add(10,5300,8,4000,true,false,speaker);
    Check(wall.Slots[0]!.Value==10,"An empty screen starts again at top left");
}
int layouts=0;
foreach(var view in new Vector2[]{new(800,600),new(1280,720),new(1600,920),new(1920,1080),new(3440,1440),new(3840,2160)})
foreach(float scale in new[]{.65f,1f,1.6f})
foreach(float height in new[]{.03f,.19f,.5f,.85f})
for(int limit=1;limit<=8;limit++)for(int i=0;i<limit;i++){
    const float w=CutInLayout.W,h=CutInLayout.H,edge=CutInLayout.Bevel;
    var slot=CutInLayout.Locate(view,i,limit,scale,height);
    float k=slot.Scale;
    bool right=i%2==1;
    Check(slot.Right==right && k>0,"Alternate left to right");
    float inner=right?0:w,outer=w-inner;
    Check(slot.Top(outer)==0 && slot.Bottom(outer)==h,"Outer edge stays full height");
    Check(slot.Top(inner)==(i<2?edge:0),"Only first row has sloped top");
    Check(slot.Bottom(inner)==(i>=2 && i/2==(limit-1)/2?h-edge:h),"Only final row has sloped bottom");
    if(right){
        var left=CutInLayout.Locate(view,i-1,limit,scale,height);
        Check(Math.Abs(left.Origin.X+slot.At(w,0).X-view.X)<.002f && left.Origin.Y==slot.Origin.Y &&
              left.TopLeft==slot.TopRight && left.TopRight==slot.TopLeft &&
              left.BottomLeft==slot.BottomRight && left.BottomRight==slot.BottomLeft,"Horizontal mirror of rim only");
    }
    if(i>=2){
        var above=CutInLayout.Locate(view,i-2,limit,scale,height);
        float gap=slot.Origin.Y-above.At(0,h).Y-CutInLayout.Stroke*k;
        Check(Math.Abs(gap-MathF.Max(3,4*k))<.002f && above.Origin.X==slot.Origin.X,"Exact stack spacing");
    }
    if(limit==8 && i>=6){
        var first=CutInLayout.Locate(view,i-6,limit,scale,height);
        Check(h-first.TopLeft==slot.BottomLeft && h-first.TopRight==slot.BottomRight,"Bottom rim mirrors top vertically");
    }
    foreach(float entry in new[]{0f,.075f,.23f,1f}){
        var box=slot.Enter(entry,Vector2.Zero);
        Check(box.At(-3,-3).X>=0 && box.At(w+3,h+3).X<=view.X && box.At(-3,-3).Y>=0 &&
              box.At(w+3,h+3).Y<=view.Y,"Frame and rim stay on screen throughout entry");
        float x=box.CaptionX(box.CaptionLimit);
        Check(right?box.At(x-3,0).X>=view.X*.52f:box.At(x+box.CaptionLimit+3,0).X<=view.X*.48f,
              "Long speech bubbles leave the center clear");
    }
    layouts++;
}
Console.WriteLine($"45 expressions and angles x 6 commands, 3 post types, 8 slots, {layouts} mirrored placements passed. Combined packet {encoded.Length} bytes.");
foreach(var height in new[]{.9f,1.45f,1.7f,2.3f,float.NaN})
foreach(var front in new[]{0f,1f,3.14f})
foreach(var f in new[]{0f,2f,3f,4f,5.5f,float.NaN}){
    var origin=new Vector3(2,4,-7);
    var positions=new HashSet<Vector3>();
    for(int i=1;i<=5;i++){
        var (cam,center)=PortraitMath.Orbit(origin,front,i,height,height<1,f,false);
        Check(float.IsFinite(cam.Length()) && center.Y>origin.Y && positions.Add(cam),"Distinct, finite viewpoints");
        Check(i==3 ? cam.Y>center.Y : i==4 ? cam.Y<center.Y : cam.Y==center.Y,"Vertical angle");
        if(f>0){
            float nativeWidth=2*Vector3.Distance(cam,center)/f;
            var frame=PortraitMath.Frame(1,height<1);
            float width=nativeWidth*frame.PerPixel.X*PortraitMath.Width;
            float focusY=center.Y+(.5f-frame.Center.Y)*nativeWidth;
            Check(nativeWidth>.8f,"Camera stays outside the close crop");
            Check(width is >.53f and <.84f,"Head and neck fill the cut-in");
            if(float.IsFinite(height)){
                float focus=(focusY-origin.Y)/height;
                Check(height<1 ? focus is >.80f and <.84f : focus is >.91f and <.94f,"Centered at head height");
                float room=(177f/2-29f/2)/336f*width;
                Check(focusY+room>=origin.Y+height,"Space above the head under the sloping edge");
            }
        }
    }
}
// Test the projected direction of a face, rather than comparing raw yaw signs.
// Camera position, distance and pitch must survive both columns and every preset.
// Bare commands and the composition defaults must agree for every speaker.
Check(new Message("",0,null).Angle==1 && Protocol.DefaultAngle==1,"Default preset");
for(int expression=1;expression<=9;expression++){
    Check(Protocol.Command("/ci"+expression,"",out var bare) && bare.Angle==1 && bare.Text.Length==0,"Silent default");
    for(int slot=0;slot<8;slot++){
        var (cam,focus)=PortraitMath.Orbit(Vector3.Zero,0,bare.Angle,1.62f,false,3,CutInLayout.IsRight(slot));
        var vector=cam-focus;
        float yaw=MathF.Atan2(vector.X,vector.Z)*180/MathF.PI;
        Check(MathF.Abs(yaw-(slot%2==0?-12f:12f))<.001f && vector.Y==0,"Default turns 12 degrees inward");
    }
}
Console.WriteLine("All 72 bare-command positions default to a silent 12 degree inward turn.");
int facingChecks=0;
foreach(float heading in new[]{-2.8f,-1.57f,0,.72f,1.57f,3.14f})
foreach(float stature in new[]{.90f,1.55f,2.16f})
for(int angle=1;angle<=5;angle++)
for(int index=0;index<8;index+=2){
    var origin=new Vector3(5,2,-11);
    var nose=new Vector3(MathF.Sin(heading),0,MathF.Cos(heading))*.078f;
    Vector2 Project(int slot){
        var placement=CutInLayout.Locate(new(1920,1080),slot,8,1,.5f);
        var (cam,focus)=PortraitMath.Orbit(origin,heading,angle,stature,stature<1,3f,CutInLayout.IsRight(slot));
        var view=Matrix4x4.CreateLookAt(cam,focus,Vector3.UnitY);
        var facePoint=Vector3.Transform(focus+nose,view);
        Check(facePoint.Z<0 && (placement.Right ? facePoint.X<-.01f : facePoint.X>.01f),"Facing screen center");
        Check(Vector3.TransformNormal(Vector3.UnitY,view).Y>0 && view.GetDeterminant()>.999f,"Upright unreflected camera");
        facingChecks++;
        return new(facePoint.X/-facePoint.Z,facePoint.Y/-facePoint.Z);
    }
    var lhs=Project(index);
    var rhs=Project(index+1);
    Check(MathF.Abs(lhs.X+rhs.X)<1e-5f && MathF.Abs(lhs.Y-rhs.Y)<1e-5f,"Equal opposing turns and matching pitch");
}
Console.WriteLine($"{facingChecks} inward-facing portrait projections passed.");
foreach(float aspect in new[]{.4f,.5625f,.75f,1f,16f/9,2f,21f/9})
foreach(bool small in new[]{false,true}){
    var frame=PortraitMath.Frame(aspect,small);
    foreach(var corner in new[]{frame.UV(0,0),frame.UV(336,29),frame.UV(336,177),frame.UV(0,177)})
        Check(corner.X is >=0 and <=1 && corner.Y is >=0 and <=1,"Portrait stays within its source texture");
    Check(MathF.Abs(frame.PerPixel.Y/frame.PerPixel.X-aspect)<1e-5f,"No portrait stretching");
    Check(frame.Center.Y<.5f && frame.Center.X==.5f,"Centered and raised");
}
Console.WriteLine("450 camera placements and 14 portrait crops passed.");
{
    Vector4[] lines=[new(20,30,160,48),new(20,50,160,68),new(20,70,160,88),new(20,90,160,108)];
    foreach(var pixels in new Vector2[]{new(384,196),new(128,384),new(64,64)})
    foreach(float scale in new[]{.65f,1,1.5f,2f}){
        var scaled=lines.Select(r=>r*scale).ToArray();
        Check(InlineLayout.TryFit(scaled,Vector2.Zero,new(400),pixels,out var lo,out var hi),"Inline picture fits");
        Check(lo.X>=20*scale && lo.Y>=30*scale && hi.X<=160*scale && hi.Y<=108*scale &&
              Math.Abs((hi.X-lo.X)/(hi.Y-lo.Y)-pixels.X/pixels.Y)<.001f,"Inline aspect and bounds");
    }
    bool Fits(Vector4[] rows)=>InlineLayout.TryFit(rows,Vector2.Zero,new(180,120),new(128,64),out _,out _);
    Check(!Fits(lines[..3]) && !Fits([lines[0],lines[1],lines[1],lines[3]]),"Missing or repeated row");
    foreach(var delta in new Vector4[]{new(30,0,0,0),new(0,0,0,12),new(0,19,0,19),new(float.NaN,0,0,0)}){
        var changed=lines.ToArray();
        changed[2]+=delta;
        Check(!Fits(changed),"Wrapped or corrupt row rejected");
    }
    Check(!InlineLayout.TryFit(lines,new(0,36),new(180,120),new(128,64),out _,out _),"Scrolled picture uses fallback");
    Console.WriteLine("Inline Symbol Art bounds, scaling, wrapping and fallback checks passed.");
}
{
    var posts=new Throttle();
    Check(posts.Allow("one","a",1000,true) && posts.Allow("one","b",1001,true),"Coalesced valid cut-ins");
    Check(!posts.Allow("one","a",2000,true),"Duplicate state never replays");
    Check(posts.Allow("one","c",3001,true) && posts.Allow("one","d",5500,true) && posts.Allow("one","e",7900,true),"Valid jitter");
    Check(!posts.Allow("one","f",9000,true) && posts.Limited==1,"Keep speaker burst cap");
    Check(posts.Allow("one","g",11000,true),"Expired burst window");
    Console.WriteLine("Incoming burst, network timing and duplicate tests passed.");
}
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
