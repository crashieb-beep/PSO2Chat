using System.Numerics;

namespace SignalChat;

// Convert the desired head-and-neck framing into a camera orbit. A portrait target
// may be taller than it is wide. Use its horizontal projection scale, so the
// wide, slanted crop retains the same portion of the actor at each resolution.
internal static class PortraitMath {
    static readonly (float Yaw,float Pitch)[] Angles=[(Protocol.DefaultInwardDegrees,0),(32,0),(27,23),(27,-19),(70,0)];

    public static (Vector3 Camera,Vector3 Target) Orbit(Vector3 origin,float front, int angle,
        float height,bool small,float projectionX,bool right,PortraitFocus? focus=null){
        if(angle is <1 or >5)throw new ArgumentOutOfRangeException(nameof(angle));
        if(!float.IsFinite(front))front=0;
        if(!(height>.6f && height<3.2f))height=small?.92f:1.64f;
        float scale=small?1.07f:Math.Clamp(height/1.64f,.88f,1.32f);
        // Keep the native portrait camera far enough away to load the whole head.
        // Magnification happens in the display quad, after the game draws it.
        float width=focus is {} f ? f.Span*3.08f : .92f*scale;
        float distance=projectionX is >.3f and <10 ? Math.Clamp(width*projectionX*.5f,.58f,3.8f):1.34f*scale;
        var (yaw,pitch)=Angles[angle-1];
        // In a right-handed view a positive orbit puts the nose left of the
        // head center. Keep vertical pitch and the camera distance identical.
        // Even the near-front view has a slight turn toward the other speaker.
        float az=front+(right?yaw:-yaw)*(MathF.PI/180),el=pitch*(MathF.PI/180);
        var target=focus?.Center??(origin+Vector3.UnitY*(height*(small?.776f:.908f)));
        var offset=new Vector3(MathF.Sin(az)*MathF.Cos(el),MathF.Sin(el),MathF.Cos(az)*MathF.Cos(el));
        return(target+distance*offset,target);
    }

    public const float Width=336,Height=177,Slope=29;
    public readonly record struct Crop(Vector2 Center,Vector2 PerPixel) {
        public Vector2 UV(float x,float y)=>Center+new Vector2(x-Width/2,y-Height/2)*PerPixel;
    }

    public static Crop Frame(float aspect,bool small) {
        if(!float.IsFinite(aspect)||aspect<=0)throw new ArgumentOutOfRangeException(nameof(aspect));
        float zoom=(small?.77f:.61f)/.92f;
        float u=zoom*Math.Min(1/Width,1/(Height*aspect)),v=u*aspect;
        // Raise the crop to keep the head below the sloping edge. Use the same
        // scale along both axes so a tilted border never stretches the portrait.
        float shift=(small?.036f:.0321f)*Math.Min(aspect,Width/Height);
        float half=v*Height/2;
        return new(new(.5f,Math.Clamp(.5f-shift,half,1-half)),new(u,v));
    }
}
