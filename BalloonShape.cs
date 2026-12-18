using System.Numerics;

namespace SignalChat;

// Points describe the whole bubble, in reading order around the rim. The
// writing area occupies (0,0)..(w,h). Only the wings compress in tight slots.
internal sealed class BalloonShape {
    public readonly Vector2[] Rim;
    public readonly int[] Triangles;
    public readonly int Wing;
    internal BalloonShape(BubbleStyle kind,float w,float h,Vector2 room,int wing=0){
        Wing=wing;
        var points=new List<Vector2>(180);
        float x=Math.Max(1,room.X-3), y=Math.Max(1,room.Y-3);
        void P(float u,float v)=>points.Add(new(u,v));
        void Arc(float a,float b,float c,float d,float e,float f){
            var start=points[^1];
            for(int i=1;i<=16;i++){
                float t=i/16f,r=1-t;
                points.Add(start*(r*r*r)+new Vector2(a,b)*(3*r*r*t)+
                           new Vector2(c,d)*(3*r*t*t)+new Vector2(e,f)*(t*t*t));
            }
        }
        if(kind==BubbleStyle.Burst){
            // Four long flares, contrasting short impact lines and broken corners.
            P(w*.23f,0);P(w*.91f,0);P(w+x*.36f,-y*.54f);P(w-1,3);
            P(w+x,-y*.56f);P(w,h*.32f);P(w,h*.38f);
            if(wing>0)P(w+room.X+19,h*.5f+6);else P(w+x*.65f,h*.4f);
            P(w,h*.53f);P(w,h*.71f);
            P(w+x,h+y*.57f);P(w,h*.83f);P(w-1,h-4);P(w-8,h);
            P(w*.90f,h);P(w+x*.1f,h+y);P(w*.74f,h);
            P(w*.12f,h);P(-x*.32f,h+y*.76f);P(2,h-5);
            P(-x,h+y*.57f);P(0,h*.68f);P(0,h*.61f);
            if(wing<0)P(-room.X-19,h*.5f+6);else P(-x*.63f,h*.55f);
            P(0,h*.44f);P(0,h*.32f);
            P(-x,-y*.56f);P(0,h*.1f);P(7,0);P(w*.12f,0);P(-x*.06f,-y);
        }else{
            // Asymmetric overlapping clouds joined into a single closed contour.
            // Keep each lobe near its original size as a longer message
            // extends the straight bridges between the two ends.
            float u=Math.Min(w,184), z=w-u;
            P(0,13);
            Arc(-x*.55f,10,-x*.6f,0,-x*.32f,-y*.10f);
            Arc(-x*1.8f,-y*.57f,u*.04f,-y*1.36f,u*.24f,-y*.83f);
            Arc(u*.295f,-y*.72f,u*.305f,-y*.61f,u*.31f,-y*.51f);
            Arc(u*.45f,-y*.56f,u*.55f,-y*.32f,u*.56f,0);
            P(z+u*.62f,0);
            Arc(z+u*.64f,-y*.43f,z+u*.85f,-y*.43f,z+u*.87f,0);
            P(w-11,0);P(w,12);P(w,h*.68f);
            Arc(w+x*.65f,h*.72f,w+x*.70f,h*.92f,w+x*.17f,h*.99f);
            Arc(w+x*.38f,h+y*.56f,z+u*.82f,h+y*.74f,z+u*.75f,h+y*.25f);
            Arc(z+u*.68f,h+y*.27f,z+u*.65f,h+y*.14f,z+u*.66f,h);
            P(u*.37f,h);
            Arc(u*.45f,h+y*.16f,u*.37f,h+y*.77f,u*.23f,h+y*.48f);
            Arc(u*.11f,h+y*.52f,u*.04f,h+y*.34f,u*.06f,h+y*.10f);
            Arc(-x*.97f,h+y*.09f,-x*.91f,h*.81f,0,h*.79f);
        }
        Rim=points.ToArray();
        Triangles=Triangulate(Rim);
    }

    static float Cross(Vector2 a,Vector2 b,Vector2 c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    // The outlines are concave. Triangulate once on layout change, with no
    // inner strokes or translucent overlapping pieces during the fade.
    static int[] Triangulate(Vector2[] p){
        var order=Enumerable.Range(0,p.Length).ToList();
        var triangles=new List<int>((p.Length-2)*3);
        while(order.Count>2){
            bool ear=false;
            for(int i=0;i<order.Count;i++){
                int a=order[(i+order.Count-1)%order.Count],b=order[i],c=order[(i+1)%order.Count];
                if(Cross(p[a],p[b],p[c])<=0)continue;
                bool clear=true;
                foreach(int j in order){
                    if(j==a || j==b || j==c)continue;
                    if(Cross(p[a],p[b],p[j])>=0 && Cross(p[b],p[c],p[j])>=0 &&
                       Cross(p[c],p[a],p[j])>=0){clear=false;break;}
                }
                if(!clear)continue;
                triangles.Add(a);triangles.Add(b);triangles.Add(c);
                order.RemoveAt(i);
                ear=true;
                break;
            }
            if(!ear)return [];
        }
        return triangles.ToArray();
    }
}
