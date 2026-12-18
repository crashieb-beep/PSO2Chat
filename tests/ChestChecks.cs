using System.Numerics;
using SignalChat;
internal static class ChestChecks {
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    public static void Run(){
        int count=0;
        var origin=new Vector3(5,17,8);
        var rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.3f);
        foreach(var (race,dy,dz) in new (int,float,float)[]{
            (1,.2482f,.0619f),(1,.2105f,.0545f),(2,.2105f,.0545f),(2,.2482f,.0619f),
            (3,.1536f,.0162f),(4,.1977f,.0498f),(4,.2482f,.0619f),(5,.3173f,.0661f),
            (5,.2737f,.0594f),(6,.1977f,.0498f),(6,.2482f,.0619f),(7,.3173f,.0661f),
            (7,.2737f,.0594f),(8,.2105f,.0545f),(8,.2482f,.0619f)}){
            foreach(var scale in new[]{.57f,.95f,1f,1.27f,1.9f}){
                var rig=new ChestTracking();
                var chest=new Vector3(0,dy*5,-.015f);
                var head=chest+new Vector3(0,dy,dz);
                float unit=race==3?1.32f:1f;
                var eyes=head+new Vector3(0,.034f,.039f)*unit;
                var chin=head+new Vector3(0,-.068f,.05f)*unit;
                var crown=head+new Vector3(0,.127f,0)*unit;
                Vector3 World(Vector3 v)=>origin+Vector3.Transform(v*scale,rotation);
                rig.Calibrate(chest,true,head,eyes,1,race,10);
                rig.Follow(chest,origin,rotation,new Vector3(scale));
                var focus=rig.Focus!.Value;
                Check(rig.Locked,"Established a chest anchor");
                rig.Calibrate(chest,true,head+new Vector3(.08f,.04f,0),null,1,race,88);
                rig.Follow(chest,origin,rotation,new(scale));
                Check(rig.Focus==focus,"An expression cannot change calibration");
                rig.Follow(chest+Vector3.UnitY*.08f,origin,rotation,new(scale));
                Check(Vector3.Distance(rig.Focus!.Value.Center,focus.Center+Vector3.UnitY*.08f*scale)<.0001f,"Follow chest in world space");
                rig.Follow(chest,origin,rotation,new(float.NaN));
                Check(float.IsFinite(rig.Focus!.Value.Center.Y),"Invalid frame leaves focus intact");
                foreach(float aspect in new[]{.4f,.5625f,.75f,1f,1.77f,2.33f})
                foreach(int slot in Enumerable.Range(0,8))
                foreach(int angle in Enumerable.Range(1,5)){
                    const float px=3f;
                    var layout=CutInLayout.Locate(new(1920,1080),slot,8,1,.5f);
                    // Wrong height here is intentional. A calibrated rig must win.
                    var (cam,target)=PortraitMath.Orbit(origin,.3f,angle,3.1f,false,px,layout.Right,focus);
                    Check(target==focus.Center,"Target follows the rig irrespective of character height");
                    var view=Matrix4x4.CreateLookAt(cam,target,Vector3.UnitY);
                    var projection=Matrix4x4.CreatePerspectiveFieldOfView(2*MathF.Atan(1/(px*aspect)),aspect,.01f,100);
                    var sample=focus.Sample(view,projection,Vector3.Distance(cam,target));
                    var crop=sample.Crop(aspect,layout.Top(168),layout.Bottom(168));
                    Check(MathF.Abs(crop.PerPixel.Y/crop.PerPixel.X-aspect)<1e-5,"Portrait aspect ratio preserved");
                    Check(crop.UV(0,0).X>=0 && crop.UV(0,0).Y>=0 && crop.UV(336,177).X<=1 && crop.UV(336,177).Y<=1,"Sampling within image");
                    float Level(Vector3 pos){
                        var p=Vector4.Transform(new Vector4(World(pos),1),view*projection);
                        var uv=new Vector2(.5f+p.X/(2*p.W),.5f-p.Y/(2*p.W));
                        Vector2 xy=(uv-crop.Center)/crop.PerPixel+new Vector2(168,88.5f);
                        return (xy.Y-layout.Top(xy.X))/(layout.Bottom(xy.X)-layout.Top(xy.X));
                    }
                    Check(Level(eyes) is >.32f and <.67f,"Eyes near frame center");
                    Check(Level(chin) is >.5f and <.97f,"Chin inside portrait");
                    Check(Level(crown) is >.005f and <.5f,"Skull inside portrait");
                    count++;
                }
            }
        }
        var fallback=new ChestTracking();
        fallback.Calibrate(new(0,1,0),false,new(0,1.3f,.02f),null,float.NaN,1,10);
        fallback.Follow(Vector3.UnitY,Vector3.Zero,Quaternion.Identity,Vector3.One);
        Check(fallback.Focus!=null && !fallback.UpperSpine,"Alternate spine and nonstandard face");
        Console.WriteLine($"{count} chest-anchored crops passed across stature, scale, camera and slot variations.");
    }
}
