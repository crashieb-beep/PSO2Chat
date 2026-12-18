using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;

namespace SignalChat;

internal static class BalloonPainter {
    internal readonly record struct Layout(BubbleStyle Style,string Text,float Font,float Height,float Width){
        public Vector2 Padding {get;init;}
        public BalloonShape? Shape {get;init;}
        public float BodyHeight=>Height+44;
        public Vector2 Size=>new(Width+Padding.X*2,BodyHeight+Padding.Y*2);
    }
    sealed class Entry {
        public float Unit,Limit,Min,MaxHeight,Insets;
        public nint Font;
        public int Wing;
        public Layout Result;
    }
    // Ephemeral cache keyed by the live message, with no permanent string index.
    static readonly ConditionalWeakTable<object,Entry> active=new();
    static unsafe nint CurrentFont()=>(nint)ImGui.GetFont().Handle;
    public static Layout Fit(object owner,string text,float minimum,float maximum,float maxHeight,float insets,int wing=0){
        var entry=active.GetOrCreateValue(owner);
        float unit=Math.Max(1,ImGui.GetFontSize());
        nint fontKey=CurrentFont();
        if(entry.Wing==wing && entry.Font==fontKey && entry.Unit==unit && entry.Limit==maximum && entry.Min==minimum &&
           entry.MaxHeight==maxHeight && entry.Insets==insets)return entry.Result;
        float limit=maximum,available=maxHeight;
        var content=BalloonText.Parse(text);
        float Measure(string value)=>ImGui.CalcTextSize(value,false).X/unit;
        float font=content.Style==BubbleStyle.Normal?18:20;
        var pad=Padding(content.Style,maximum,maxHeight);
        maximum-=pad.X*2;
        maxHeight-=pad.Y*2;
        float width=Math.Clamp(MathF.Ceiling(Measure(content.Text)*font+insets+4),Math.Min(maximum,minimum),maximum);

        string wrapped;
        float height;
        do{
            wrapped=BalloonText.Wrap(content.Text,(width-insets-4)/font,Measure,out var rows);
            height=MathF.Ceiling(rows*font)+3;
            if(height<=maxHeight || font<=5)break;
            if(width<maximum){width=maximum;continue;}
            font-=.5f;
        }while(true);
        entry.Wing=wing;entry.Font=fontKey;entry.Unit=unit;entry.Limit=limit;entry.Min=minimum;entry.MaxHeight=available;entry.Insets=insets;
        var flow=new Layout(content.Style,wrapped,font,height,width);
        return entry.Result=content.Style==BubbleStyle.Normal?flow:flow with {
            Padding=pad,Shape=new BalloonShape(content.Style,width,flow.BodyHeight,pad,wing)
        };
    }

    static Vector2 Padding(BubbleStyle style,float width,float height){
        if(style==BubbleStyle.Normal)return default;
        float maxX=Math.Max(0,Math.Min((width-112)*.5f,width*.235f));
        float maxY=Math.Max(0,Math.Min((height-38)*.5f,height*.22f));
        return style==BubbleStyle.Burst?new(Math.Min(81,maxX),Math.Min(24,maxY)):
                                       new(Math.Min(29,maxX),Math.Min(32,maxY));
    }

    public static unsafe void Styled(ImDrawListPtr d,Layout flow,Vector2 top,float s,string name,
        Vector2? tip,uint color,uint paper,uint shade,uint white,uint ink){
        if(flow.Shape is not {} shape)return;
        var origin=top+flow.Padding*s;
        Vector2 P(float x,float y)=>origin+new Vector2(x,y)*s;
        bool burst=flow.Style==BubbleStyle.Burst;
        float w=flow.Width,h=flow.BodyHeight;
        Vector2* pts=stackalloc Vector2[shape.Rim.Length];
        for(int j=0;j<shape.Rim.Length;j++)pts[j]=origin+s*shape.Rim[j];
        float rim=burst?1:3.3f;
        d.AddPolyline(pts,shape.Rim.Length,shade,ImDrawFlags.Closed,Math.Max(2,(rim+2.3f)*s));
        d.AddPolyline(pts,shape.Rim.Length,white,ImDrawFlags.Closed,Math.Max(1.4f,(rim+1.1f)*s));
        var indices=shape.Triangles;
        if(indices.Length!=0){
            var uv=ImGui.GetFontTexUvWhitePixel();
            d.PrimReserve(indices.Length,indices.Length);
            foreach(int index in indices)d.PrimVtx(pts[index],uv,burst?color:paper);
        }else{
            // Keep text readable if the game ever supplies an invalid metric.
            d.AddRectFilled(origin,P(w,h),paper,8*s);
        }
        d.AddPolyline(pts,shape.Rim.Length,color,ImDrawFlags.Closed,Math.Max(1,rim*s));

        if(tip is {} end && (!burst || shape.Wing==0)){
            var point=(end-origin)/s;
            bool side=point.Y<h && (point.X<0 || point.X>w);
            float sign=point.X<w/2?1:-1;
            Vector2 start=side?new(point.X<0?0:w,h*.59f):
                new(Math.Clamp(point.X+sign*13,22,w-22),h);
            var basePoint=P(start.X,start.Y);
            if(burst){
                var delta=side?new Vector2(0,5*s):new Vector2(6*s,0);
                var join=basePoint+(side?new Vector2(sign*2*s,0):new Vector2(0,-2*s));
                d.AddTriangleFilled(join-delta*1.28f,join+delta*1.28f,end,white);
                d.AddTriangleFilled(join-delta,join+delta,Vector2.Lerp(end,join,.04f),color);
            }else{
                // The two ovals are deliberately detached from the cloud.
                for(int j=0;j<2;j++){
                    float rx=(j==0?8.5f:4.5f)*s;
                    var center=Vector2.Lerp(basePoint,end,j==0?.56f:.92f);
                    void Oval(float r,uint fill){
                        for(int i=0;i<18;i++){
                            float t=MathF.Tau*i/18;
                            d.PathLineTo(center+new Vector2(r*MathF.Cos(t),r*.62f*MathF.Sin(t)));
                        }
                        d.PathFillConvex(fill);
                    }
                    Oval(rx+.65f*s,white);Oval(rx,color);Oval(rx*.76f,paper);
                }
            }
        }
        if(burst){
            // The ivory core shares the facets where the long rays emerge.
            d.PathLineTo(P(4,7));d.PathLineTo(P(10,2));d.PathLineTo(P(w-20,2));
            d.PathLineTo(P(w-5,16));d.PathLineTo(P(w-5,h-6));
            d.PathLineTo(P(w-10,h-2));d.PathLineTo(P(10,h-2));d.PathLineTo(P(4,h-7));
            d.PathFillConvex(paper);
            d.AddTriangleFilled(P(w-15,7),P(w+flow.Padding.X*.16f,5),P(w-7,21),paper);
            d.AddTriangleFilled(P(5,h-16),P(-flow.Padding.X*.15f,h-6),P(9,h-7),paper);
        }
        // Name and message sit directly in the silhouette. No inner frame.
        void Banner(float dy,uint fill){
            d.PathLineTo(P(5,8+dy));d.PathLineTo(P(10,4+dy));
            d.PathLineTo(P(w-21,4+dy));d.PathLineTo(P(w-8,19+dy));d.PathLineTo(P(w-12,23+dy));
            d.PathLineTo(P(10,23+dy));d.PathLineTo(P(5,19+dy));d.PathFillConvex(fill);
        }
        Banner(1.5f,shade);Banner(0,color);
        var font=ImGui.GetFont();
        float unit=Math.Max(1,ImGui.GetFontSize());
        float nameSize=Math.Min(16,(w-36)*unit/Math.Max(1,ImGui.CalcTextSize(name,false).X));
        d.AddText(font,s*nameSize,P(11,13-nameSize/2),white,name,0);
        d.AddText(font,s*flow.Font,P(13,33),ink,flow.Text,0);
    }
}
