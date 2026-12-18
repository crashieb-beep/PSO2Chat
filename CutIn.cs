using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace SignalChat;

// Fixed slots preserve a speaker's position when another message expires.
public static class CutIn {
    public static readonly string[] Moods=Protocol.Poses;
    public static void Draw(ImDrawListPtr d,Vector2 origin,float k,string name,Message m,float t,float life,
        ImTextureID face,float aspect,bool right) {
        if(t<0||t>=life||k<=0)return;
        float a=Math.Clamp(Math.Min(t/.12f,(life-t)/.25f),0,1);
        float entry=1-MathF.Pow(1-Math.Clamp(t/.23f,0,1),3);
        origin.X+=(right?1:-1)*k*60*(1-entry);
        Vector2 P(float x,float y)=>origin+new Vector2(x,y)*k;
        uint C(uint rgb,float opacity=1)=>((uint)(a*255*opacity)<<24)|((rgb&255)<<16)|(rgb&65280)|(rgb>>16);
        void Line(float x,float y,float u,float v,uint col,float w=1,float op=1)=>d.AddLine(P(x,y),P(u,v),C(col,op),Math.Max(.8f,w*k));
        void Edge(float x,float y,float w,float h,float slope,uint color,float stroke){
            Vector2[] p=[P(x+4,y),P(x+w-4,y+slope),P(x+w,y+slope+5),P(x+w,y+h-5),P(x+w-5,y+h),P(x+4,y+h),P(x,y+h-4),P(x,y+5)];
            for(int i=0;i<p.Length;i++)d.AddLine(p[i],p[(i+1)%p.Length],C(color),stroke*k);
        }
        if(m.Mood<0 || face.Handle==0 || !float.IsFinite(aspect) || aspect<=0)return;
        bool words=m.Text.Length>0;
        const float w=336,h=177,x=39,slope=29;
        float y=words?67:33;
        // Crop the isolated portrait and backdrop together. The diagonal rim is
        // a clip boundary, never a shear applied to the speaker's face.
        float ux=Math.Min(1/w,1/(h*aspect)),uy=ux*aspect;
        Vector2 UV(float dx,float dy)=>new(.5f+(dx-w*.5f)*ux,.5f+(dy-h*.5f)*uy);
        d.AddImageQuad(face,P(x,y),P(x+w,y+slope),P(x+w,y+h),P(x,y+h),
            UV(0,0),UV(w,slope),UV(w,h),UV(0,h),C(0xffffff));
        Edge(x,y,w,h,slope,0x080c1f,5);
        Edge(x,y,w,h,slope,0xd8dfed,2.1f);
        Line(x+3,y+3,x+w-4,y+slope+3,0xffffff,1,.6f);
        if(!words)return;
        var font=ImGui.GetFont();
        float unit=Math.Max(1,ImGui.GetFontSize()),size=18;
        float wide=Math.Clamp(MathF.Max(ImGui.CalcTextSize(name).X*16/unit,ImGui.CalcTextSize(m.Text).X*size/unit)+30,155,310);
        float Measure()=>ImGui.CalcTextSize(m.Text,false,(wide-22)*unit/size).Y*size/unit;
        while(size>12&&Measure()>57)size-=.5f;
        float height=32+Math.Min(60,Measure()),bx=418-wide,by=Math.Max(0,71-height);
        float end=by+height;
        uint line=C(0x8e2123);
        d.AddRectFilled(P(bx-3,by-2),P(421,end+3),C(0x0b101b,.75f),7*k);
        d.AddRectFilled(P(bx-1,by-1),P(419,end+1),C(0xf4f4ed,.97f),6*k);
        d.AddRect(P(bx,by),P(418,end),line,5*k,ImDrawFlags.None,2.5f*k);
        d.PathLineTo(P(bx+3,by+3));d.PathLineTo(P(407,by+3));d.PathLineTo(P(415,by+12));
        d.PathLineTo(P(415,by+21));d.PathLineTo(P(bx+3,by+21));d.PathFillConvex(C(0xa12c2c));
        float tip=bx+23;
        d.AddTriangleFilled(P(tip-4,end-2),P(tip+23,end-2),P(tip-15,end+27),line);
        d.AddTriangleFilled(P(tip-1,end-3),P(tip+20,end-3),P(tip-10,end+19),C(0xf4f4ed));

        d.PushClipRect(P(bx+3,by+1),P(416,end-2),true);
        d.AddText(font,k*Math.Min(16,(wide-22)*unit/Math.Max(1,ImGui.CalcTextSize(name).X)),P(bx+9,by+3),C(0xffffff),name,0);
        d.AddText(font,k*size,P(bx+11,by+25),C(0x12121a),m.Text,(wide-22)*k);
        d.PopClipRect();
    }
}
