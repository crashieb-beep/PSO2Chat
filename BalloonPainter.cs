using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;

namespace SignalChat;

internal static class BalloonPainter {
    internal readonly record struct Layout(BubbleStyle Style,string Text,float Font,float Height,float Width);
    sealed class Entry {
        public float Unit,Limit,Min,MaxHeight,Insets;
        public nint Font;
        public Layout Result;
    }
    // Ephemeral cache keyed by the live message, with no permanent string index.
    static readonly ConditionalWeakTable<object,Entry> active=new();
    static unsafe nint CurrentFont()=>(nint)ImGui.GetFont().Handle;
    public static Layout Fit(object owner,string text,float minimum,float maximum,float maxHeight,float insets){
        var entry=active.GetOrCreateValue(owner);
        float unit=Math.Max(1,ImGui.GetFontSize());
        nint fontKey=CurrentFont();
        if(entry.Font==fontKey && entry.Unit==unit && entry.Limit==maximum && entry.Min==minimum &&
           entry.MaxHeight==maxHeight && entry.Insets==insets)return entry.Result;
        var content=BalloonText.Parse(text);
        float Measure(string value)=>ImGui.CalcTextSize(value,false).X/unit;
        float width=Math.Clamp(MathF.Ceiling(Measure(content.Text)*18+insets+4),Math.Min(maximum,minimum),maximum);
        float font=18;
        string wrapped;
        float height;
        do{
            wrapped=BalloonText.Wrap(content.Text,(width-insets-4)/font,Measure,out var rows);
            height=MathF.Ceiling(rows*font)+3;
            if(height<=maxHeight || font<=5)break;
            if(width<maximum){width=maximum;continue;}
            font-=.5f;
        }while(true);
        entry.Font=fontKey;entry.Unit=unit;entry.Limit=maximum;entry.Min=minimum;entry.MaxHeight=maxHeight;entry.Insets=insets;
        return entry.Result=new(content.Style,wrapped,font,height,width);
    }

    // Decoration stays outside the text rectangle. All four edges are drawn in
    // local coordinates, preserving the text direction in either cut-in column.
    public static void Border(ImDrawListPtr d,BubbleStyle style,Vector2 a,Vector2 b,float scale,
                              uint shade,uint outline,uint paper){
        if(style==BubbleStyle.Normal)return;
        void Edge(Vector2 begin,Vector2 end,Vector2 outward){
            int n=Math.Max(2,(int)MathF.Round(Vector2.Distance(begin,end)/((style==BubbleStyle.Thought?19:23)*scale)));
            for(int i=0;i<n;i++){
                Vector2 p=Vector2.Lerp(begin,end,(float)i/n),q=Vector2.Lerp(begin,end,(i+1f)/n);
                if(style==BubbleStyle.Thought){
                    var center=(p+q)*.5f-outward*3*scale;
                    float r=Vector2.Distance(p,q)*.61f;
                    d.AddCircleFilled(center+new Vector2(0,scale*1.5f),r+scale*1.9f,shade,18);
                    d.AddCircleFilled(center,r+1.4f*scale,outline,18);
                    d.AddCircleFilled(center,r,paper,18);
                }else{
                    var tip=Vector2.Lerp(p,q,(i&1)==0?.39f:.63f)+outward*((i&1)==0?11:6)*scale;
                    d.AddTriangleFilled(p,q,tip+outward*scale*2,shade);
                    d.AddTriangleFilled(p,q,tip,outline);
                    d.AddTriangleFilled(Vector2.Lerp(p,q,.12f),Vector2.Lerp(p,q,.88f),tip-outward*scale*2.4f,paper);
                }
            }
        }
        Edge(a,new(b.X,a.Y),-Vector2.UnitY);
        Edge(new(b.X,a.Y),b,Vector2.UnitX);
        Edge(b,new(a.X,b.Y),Vector2.UnitY);
        Edge(new(a.X,b.Y),a,-Vector2.UnitX);
    }

    public static void ThoughtTrail(ImDrawListPtr d,Vector2 edge,Vector2 tip,float k,uint line,uint paper){
        float distance=Vector2.Distance(edge,tip);
        int n=distance<32*k?2:3;
        for(int i=1;i<=n;i++){
            float f=(float)i/n;
            var point=Vector2.Lerp(edge,tip,f);
            float r=(6-4.4f*f)*k;
            d.AddCircleFilled(point,r+1.4f*k,line,14);
            d.AddCircleFilled(point,r,paper,14);
        }
    }
}
