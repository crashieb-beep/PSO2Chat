using System.Numerics;

namespace SignalChat;

// Calibration belongs to a portrait actor, never the player using the plugin.
// Work in skeleton space until the last step so the parent transform applies once.
internal sealed class ChestTracking {
    Vector3 offset;
    float span;
    public bool Calibrated {get;private set;}
    public bool Locked {get;private set;}
    public bool UpperSpine {get;private set;}
    public PortraitFocus? Focus {get;private set;}

    public void Calibrate(Vector3 chest,bool upperSpine,Vector3 head,Vector3? eyes,
                          float headScale,int race,int settled){
        if(Locked)return;
        var delta=head-chest;
        if(delta.LengthSquared() is not (>.001f and <2.25f))return;
        float unit=headScale is >.2f and <4f?headScale:1f;
        if(race==3)unit*=1.32f;
        // The first frames load the neutral pose. Estimate the eye plane from
        // the head pivot if a custom face lacks the ordinary paired eye bones.
        var eye=head+new Vector3(0,.034f,.039f)*unit;
        if(eyes is {} pair && Vector3.DistanceSquared(pair,head) is >.00008f and <.12f)eye=pair;
        var aim=Vector3.Lerp(head,eye,.68f);
        aim.Y=eye.Y+(race switch {4=>.006f,8=>.012f,_=>-.009f})*unit;
        // Include the chin, a little neck and space for ears. Long accessories
        // can extend outside the portrait without pushing the face off the bottom.
        float size=(race switch {4=>.343f,8=>.359f,7=>.347f,_=>.318f})*unit;
        offset=aim-chest;
        span=size;
        UpperSpine=upperSpine;
        Calibrated=true;
        if(settled>=10)Locked=true;
    }

    public void Follow(Vector3 chest,Vector3 origin,Quaternion rotation,Vector3 scale){
        if(!Calibrated || !(rotation.LengthSquared() is >.8f and <1.2f) ||
            !(scale.X is >.01f and <8f && scale.Y is >.01f and <8f && scale.Z is >.01f and <8f))return;
        var center=origin+Vector3.Transform((chest+offset)*scale,Quaternion.Normalize(rotation));
        float height=span*Math.Max(scale.Y,scale.X*.82f);
        if(!float.IsFinite(center.LengthSquared()) || height is not (>.028f and <5f))return;
        Focus=new PortraitFocus(center,height);
    }
}

internal readonly record struct PortraitFocus(Vector3 Center,float Span){
    // Project back through the private portrait camera, never the game viewport.
    // If the camera hasn't produced a matrix yet use the intended orbit.
    public PortraitSample Sample(Matrix4x4 view,Matrix4x4 projection,float distance){
        Vector4 clip=Vector4.Transform(new Vector4(Center,1),view*projection);
        var uv=new Vector2(.5f);
        if(clip.W>0 && clip.W>distance*.44f && clip.W<distance*2.2f){
            var p=uv+new Vector2(clip.X,-clip.Y)*(.5f/clip.W);
            if(p.X is >.12f and <.88f && p.Y is >.1f and <.9f){
                uv=p;
                distance=clip.W;
            }
        }
        float factor=MathF.Abs(projection.M11);
        float width=factor is >.2f and <16f && distance>.01f
            ?Span*factor/(2*distance):.36f;
        return new(uv,width);
    }
}

internal readonly record struct PortraitSample(Vector2 Center,float SpanU){
    public PortraitMath.Crop Crop(float aspect,float top,float bottom){
        float usable=bottom-top;
        float perPixel=MathF.Min(SpanU/usable,MathF.Min(.998f/PortraitMath.Width,.998f/(aspect*PortraitMath.Height)));
        var step=new Vector2(perPixel,perPixel*aspect);
        var half=step*new Vector2(PortraitMath.Width,PortraitMath.Height)*.5f;
        var uv=Center+new Vector2(0,(PortraitMath.Height-top-bottom)*.5f*step.Y);
        return new(Vector2.Clamp(uv,half,Vector2.One-half),step);
    }
}
