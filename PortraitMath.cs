using System.Numerics;

namespace SignalChat;

// Convert the desired chest-up framing into a camera orbit. A portrait target
// may be taller than it is wide. Use its horizontal projection scale, so the
// wide, slanted crop retains the same portion of the actor at each resolution.
internal static class PortraitMath {
    static readonly (float Yaw,float Pitch)[] Angles=[(0,0),(32,0),(27,23),(27,-19),(70,0)];

    public static (Vector3 Camera,Vector3 Target) Orbit(Vector3 origin,float front, int angle,
        float height,bool small,float projectionX){
        if(angle is <1 or >5)throw new ArgumentOutOfRangeException(nameof(angle));
        if(!float.IsFinite(front))front=0;
        if(!(height>.6f && height<3.2f))height=small?.92f:1.64f;
        float scale=small?1.07f:Math.Clamp(height/1.64f,.88f,1.22f);
        float width=.92f*scale;
        float distance=projectionX is >.3f and <10 ? Math.Clamp(width*projectionX*.5f,.58f,3.8f):1.34f*scale;
        var (yaw,pitch)=Angles[angle-1];
        float az=front+yaw*(MathF.PI/180),el=pitch*(MathF.PI/180);
        var target=origin+Vector3.UnitY*(height*(small?.776f:.908f));
        var offset=new Vector3(MathF.Sin(az)*MathF.Cos(el),MathF.Sin(el),MathF.Cos(az)*MathF.Cos(el));
        return(target+distance*offset,target);
    }
}
