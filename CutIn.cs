using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace SignalChat;

public static class CutIn {
    public static readonly string[] Moods=Protocol.Poses;
    // Return the actual painted area so Symbol Art can avoid portraits and speech.
    internal static (Vector2 Start,Vector2 End) Draw(ImDrawListPtr d,CutInLayout frame,string name,Message m,float t,float life,
        ImTextureID face,float aspect,bool small=false,PortraitSample? tracked=null) {
        float k=frame.Scale;
        if(t<0||t>=life||k<=0 || m.Mood<0 || face.Handle==0 || !float.IsFinite(aspect) || aspect<=0)return default;
        float a=Math.Clamp(Math.Min(t/.12f,(life-t)/.25f),0,1);
        Vector2 P(float x,float y)=>frame.At(x,y);
        uint C(uint rgb,float opacity=1)=>((uint)(a*255*opacity)<<24)|((rgb&255)<<16)|(rgb&65280)|(rgb>>16);
        const float w=CutInLayout.W,h=CutInLayout.H;
        float tl=frame.TopLeft,tr=frame.TopRight,bl=frame.BottomLeft,br=frame.BottomRight;
        var crop=tracked?.Crop(aspect,frame.Top(w/2),frame.Bottom(w/2))??PortraitMath.Frame(aspect,small);

        // Each image corner samples its own local screen coordinate. The slope
        // clips the image without flipping, scaling or shearing the face.
        d.AddImageQuad(face,P(0,tl),P(w,tr),P(w,br),P(0,bl),
            crop.UV(0,tl),crop.UV(w,tr),crop.UV(w,br),crop.UV(0,bl),C(0xffffff));
        Span<Vector2> rim=stackalloc Vector2[]{
            P(4,frame.Top(4)),P(w-4,frame.Top(w-4)),P(w,tr+4),P(w,br-4),
            P(w-4,frame.Bottom(w-4)),P(4,frame.Bottom(4)),P(0,bl-4),P(0,tl+4)};
        for(int pass=0;pass<2;pass++){
            uint ink=pass==0?C(0x080c1f):C(0xd8dfed);
            for(int i=0;i<rim.Length;i++)d.AddLine(rim[i],rim[(i+1)%rim.Length],ink,(pass==0?CutInLayout.Stroke:2.1f)*k);
        }
        d.AddLine(P(4,frame.Top(4)+3),P(w-4,frame.Top(w-4)+3),C(0xffffff,.6f),Math.Max(.8f,k));
        Vector2 start=P(-3,-3),end=P(w+3,h+3);
        if(m.Text.Length==0)return(start,end);

        // Speech stays in this row and points toward its portrait. The text
        // itself is always left-aligned, including on the right-hand stack.
        var font=ImGui.GetFont();
        float unit=Math.Max(1,ImGui.GetFontSize());
        bool styled=BalloonText.Parse(m.Text).Style!=BubbleStyle.Normal;
        float min=Math.Max(CutInLayout.MinimumSpeech,ImGui.CalcTextSize(name).X*16/unit+30);
        var flow=BalloonPainter.Fit(m,m.Text,min,frame.CaptionLimit,styled?h-51:h-44,styled?28:22,frame.Right?1:-1);
        if(flow.Text.Length==0)return(start,end);
        if(styled){
            float x=frame.CaptionX(flow.Size.X),y=(h-flow.Size.Y)*.5f;
            var at=P(x,y);
            BalloonPainter.Styled(d,flow,at,k,name,P(frame.Right?-2:w+2,h*.55f),C(0xa52d2b),
                C(0xfff8f0,.985f),C(0x270e16,.34f),C(0xffffff),C(0x110f16));
            return(Vector2.Min(start,at),Vector2.Max(end,at+flow.Size*k));
        }
        float wide=flow.Width,height=32+flow.Height,bx=frame.CaptionX(wide),by=(h-height)*.5f;
        float right=bx+wide,bottom=by+height,mid=h*.5f+5;
        uint line=C(0x8e2123);
        d.AddRectFilled(P(bx-3,by-2),P(right+3,bottom+3),C(0x0b101b,.75f),7*k);
        d.AddRectFilled(P(bx-1,by-1),P(right+1,bottom+1),C(0xf4f4ed,.97f),6*k);
        d.AddRect(P(bx,by),P(right,bottom),line,5*k,ImDrawFlags.None,2.5f*k);
        d.PathLineTo(P(bx+3,by+3));d.PathLineTo(P(right-11,by+3));d.PathLineTo(P(right-3,by+12));
        d.PathLineTo(P(right-3,by+21));d.PathLineTo(P(bx+3,by+21));d.PathFillConvex(C(0xa12c2c));
        float edge=frame.Right?right:bx,sign=frame.Right?1:-1;
        d.AddTriangleFilled(P(edge-sign,mid-6),P(edge-sign,mid+10),P(edge+sign*20,mid+10),line);
        d.AddTriangleFilled(P(edge-2*sign,mid-4),P(edge-2*sign,mid+8),P(edge+sign*14,mid+8),C(0xf4f4ed));
        d.PushClipRect(P(bx+3,by+1),P(right-2,bottom-2),true);
        d.AddText(font,k*Math.Min(16,(wide-22)*unit/Math.Max(1,ImGui.CalcTextSize(name).X)),P(bx+9,by+3),C(0xffffff),name,0);
        d.AddText(font,k*flow.Font,P(bx+11,by+25),C(0x12121a),flow.Text,0);
        d.PopClipRect();
        return(Vector2.Min(start,P(bx-3,by-3)),Vector2.Max(end,P(right+3,bottom+3)));
    }
}
