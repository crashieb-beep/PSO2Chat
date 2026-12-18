using System.Numerics;
namespace SignalChat;

// A slot has one fixed origin, whether or not the speaker adds a caption.
// Only the frame outline is mirrored. Its vertices always run TL, TR, BR, BL.
internal readonly record struct CutInLayout(
    Vector2 Origin, float Scale, bool Right, float CaptionLimit,
    float TopLeft, float TopRight, float BottomRight, float BottomLeft) {
    public const float W=PortraitMath.Width,H=PortraitMath.Height,Bevel=PortraitMath.Slope;
    public const float Stroke=5, SpeechGap=22, SideInset=39, MinimumSpeech=155;
    public Vector2 At(float x,float y)=>Origin+new Vector2(x,y)*Scale;
    public float CaptionX(float width)=>Right?-SpeechGap-width:W+SpeechGap;
    public float Top(float x)=>TopLeft+(TopRight-TopLeft)*x/W;
    public float Bottom(float x)=>BottomLeft+(BottomRight-BottomLeft)*x/W;

    public static bool IsRight(int index)=>(index&1)!=0;

    public static CutInLayout Locate(Vector2 view,int index,int limit,float scale,float height) {
        if(limit is <1 or >8 || index<0 || index>=limit)throw new ArgumentOutOfRangeException();
        int row=index/2,rows=(limit+1)/2;
        bool right=IsRight(index);
        // Keep the requested size unless a stack or two inward-facing bubbles
        // would run out of room. Leave at least three clear pixels between rims.
        float horizontal=view.X*.46f/(SideInset+W+SpeechGap+MinimumSpeech+8);
        float vertical=(view.Y*.96f-3*(rows-1))/(rows*(H+Stroke)+4*(rows-1));
        float k=MathF.Max(0,MathF.Min(MathF.Min(horizontal,vertical),scale*view.Y/1080f));
        float pitch=(H+Stroke)*k+MathF.Max(3,4*k);
        float stack=(H+Stroke)*k+(rows-1)*pitch;
        float y=(view.Y-stack)*Math.Clamp(height,.03f,.85f)+Stroke*k/2+row*pitch;
        float inset=view.X*.02f+SideInset*k;
        float x=right?view.X-inset-W*k:inset;
        float speech=Math.Clamp(view.X*.46f/MathF.Max(k,.0001f)-SideInset-W-SpeechGap-8,MinimumSpeech,310);
        float top=row==0?Bevel:0,bottom=row>0 && row==rows-1?Bevel:0;
        return new(new(x,y),k,right,speech,right?top:0,right?0:top,right?H:H-bottom,right?H-bottom:H);
    }

    // Slide from the outer margin without taking a portrait off-screen.
    public CutInLayout Enter(float t,Vector2 viewport) {
        float progress=Math.Clamp(t/.23f,0,1);
        float shift=SideInset*Scale*MathF.Pow(1-progress,3);
        return this with {Origin=viewport+Origin+new Vector2(Right?shift:-shift,0)};
    }
}
