using System.Numerics;
using SignalChat;

internal static class BalloonChecks {
    public static void Run(){
        int checkedShapes=0;
        foreach(var style in new[]{BubbleStyle.Thought,BubbleStyle.Burst})
        foreach(int wing in new[]{-1,0,1})
        foreach(float width in new[]{112f,125,145,175,240,380,470})
        foreach(float height in new[]{51f,65,68,90,122,183,249,310})
        foreach(float span in new[]{10f,21,26,38,58,81}){
            var pad=new Vector2(span,Math.Min(span,32));
            var shape=new BalloonShape(style,width,height,pad,wing);
            var points=shape.Rim;
            var indices=shape.Triangles;
            if(indices.Length!=(points.Length-2)*3)throw new InvalidOperationException("Incomplete balloon fill");
            static double Cross(Vector2 a,Vector2 b)=>(double)a.X*b.Y-(double)a.Y*b.X;
            double area=0,filled=0;
            for(int j=0;j<points.Length;j++){
                var p=points[j];
                if(!float.IsFinite(p.LengthSquared()) || p.X< -pad.X-(wing<0?20:0) || p.X>width+pad.X+(wing>0?20:0) ||
                   p.Y< -pad.Y || p.Y>height+pad.Y)throw new InvalidOperationException("Bubble exceeded reservation");
                area+=Cross(p,points[(j+1)%points.Length]);
            }
            for(int j=0;j<indices.Length;j+=3){
                var p=points[indices[j]];
                var a=Cross(points[indices[j+1]]-p,points[indices[j+2]]-p);
                if(a<=0)throw new InvalidOperationException("Invalid fill triangle");
                filled+=a;
            }
            if(Math.Abs(filled-area)>.01*area)throw new InvalidOperationException("Unfilled or overlapping balloon");
            checkedShapes++;
        }
        Console.WriteLine($"{checkedShapes} burst and thought outlines passed across both cut-in columns and overhead.");
    }
}
