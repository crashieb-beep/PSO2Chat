#nullable enable
using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace SignalChat;

/// <summary>Draws into the caller's current ImGui window, using screen coordinates.
/// Portrait textures are borrowed for this frame only. Suggested bounds 580x172.</summary>
public static class CutIn
{
    public static readonly string[] Moods = { "Calm", "Cheer", "Focus", "Shock", "Worry", "Wink", "Fury" };
    private static readonly uint[] Colors = { 0x59ebff, 0xffd46a, 0x9eabff, 0xff985e, 0x9ed8ff, 0xff91cf, 0xff6d69 };
    private static float Sat(float v) => Math.Clamp(v, 0f, 1f);
    private static float Rise(float t)
    {
        float x = 1f - Sat(t);
        return 1f - x*x*x;
    }

    // Color arguments below are RGB; only the canvas converts to ImGui's packed RGBA.
    private readonly struct Canvas
    {
        public readonly ImDrawListPtr D;
        public readonly Vector2 Origin;
        public readonly float Scale, Fade;
        public Canvas(ImDrawListPtr d, Vector2 origin, float scale, float fade)
            => (D,Origin,Scale,Fade)=(d,origin,scale,fade);
        public Canvas Move(float x, float y) => new(D,P(x,y),Scale,Fade);
        public Vector2 P(float x, float y) => Origin + new Vector2(x,y)*Scale;
        public uint C(uint c, float a=1) => ((uint)(255*Sat(a*Fade)+.5f)<<24) | (c>>16) | (c&0xff00) | ((c&255)<<16);
        public void L(uint c,float x,float y,float u,float v,float w=1,float a=1)
            => D.AddLine(P(x,y),P(u,v),C(c,a),MathF.Max(.65f,Scale*w));
        public void T(uint c,float x,float y,float u,float v,float p,float q,float a=1)
        {
            var A=P(x,y);var B=P(u,v);var E=P(p,q);
            if ((u-x)*(q-y)<(v-y)*(p-x)) D.AddTriangleFilled(A,E,B,C(c,a));
            else D.AddTriangleFilled(A,B,E,C(c,a));
        }
        public void Q(uint c,float x,float y,float u,float v,float p,float q,float m,float n,float a=1)
        {
            if ((p-x)*(n-v)<(q-y)*(m-u)) D.AddQuadFilled(P(x,y),P(m,n),P(p,q),P(u,v),C(c,a));
            else D.AddQuadFilled(P(x,y),P(u,v),P(p,q),P(m,n),C(c,a));
        }
        public void R(uint c,float x,float y,float u,float v,float a=1)
            => D.AddRectFilled(P(x,y),P(u,v),C(c,a));
        public void Arc(uint c,float x,float y,float u,float v,float p,float q,float w=1,float a=1)
        {
            D.PathLineTo(P(x,y));
            D.PathBezierQuadraticCurveTo(P(u,v),P(p,q),10);
            D.PathStroke(C(c,a),ImDrawFlags.None,w*Scale);
        }
        public void Oval(uint color,float x,float y,float rx,float ry,float a=1)
        {
            if(ry<=0 || rx<=0)return;
            const float k=.55228475f;
            float e=rx*k, f=ry*k;
            int n=rx>25?8:4;
            D.PathLineTo(P(x+rx,y));
            D.PathBezierCubicCurveTo(P(x+rx,y+f),P(x+e,y+ry),P(x,y+ry),n);
            D.PathBezierCubicCurveTo(P(x-e,y+ry),P(x-rx,y+f),P(x-rx,y),n);
            D.PathBezierCubicCurveTo(P(x-rx,y-f),P(x-e,y-ry),P(x,y-ry),n);
            D.PathBezierCubicCurveTo(P(x+e,y-ry),P(x+rx,y-f),P(x+rx,y),n);
            D.PathFillConvex(C(color,a));
        }
        public void Spark(float x,float y,float r,uint color)
        {
            T(color,x,y-r,x-r*.19f,y,x+r*.19f,y);
            T(color,x,y+r,x-r*.19f,y,x+r*.19f,y);
            T(color,x-r*.72f,y,x,y-r*.20f,x,y+r*.20f);
            T(color,x+r*.72f,y,x,y-r*.20f,x,y+r*.20f);
        }
    }

    public static void Draw(Vector2 pos,Vector2 size,string speaker,string message,int mood,float seconds,float duration,IDalamudTextureWrap? portrait)
    {
        if(!float.IsFinite(seconds)||!float.IsFinite(duration)||duration<=0||seconds<0||seconds>=duration)return;
        float scale=MathF.Min(size.X/580f,size.Y/172f);
        if(!float.IsFinite(scale)||scale<=.05f)return;
        int m=(uint)mood<Colors.Length ? mood:0;
        uint accent=Colors[m];
        float end=duration-seconds;
        float enter=Rise(seconds/MathF.Min(.29f,duration*.30f));
        float leave=Rise(end/MathF.Min(.24f,duration*.30f));
        float opacity=Sat(seconds/.095f)*leave;
        float slide=-65*(1-enter)+22*(1-leave);
        var dl=ImGui.GetWindowDrawList();
        var c=new Canvas(dl,pos+(size-new Vector2(580,172)*scale)*.5f+new Vector2(slide*scale,0),scale,opacity);
        dl.PushClipRect(pos,pos+size,true);
        try
        {
            // Layered, bevelled receiver housing and split signal strip.
            c.Q(0x020713,6,12,559,12,559,169,6,169,.58f);
            c.Q(0x020713,558,12,577,31,577,150,558,169,.58f);
            c.R(0x06101f,4,6,555,165);
            c.Q(0x06101f,554,6,574,26,574,146,554,165);
            c.R(0x142639,7,9,553,162);
            c.Q(0x142639,552,9,571,27,571,145,552,162);
            dl.AddRectFilledMultiColor(c.P(169,11),c.P(553,160),c.C(0x203950),c.C(0x142639),c.C(0x0c1829),c.C(0x102236));
            c.Q(0x112033,551,11,570,28,570,144,551,160);
            c.L(accent,6,7,554,7,1.35f,.88f);
            c.L(accent,554,7,573,26,1.35f,.88f);
            c.L(accent,573,26,573,83,1.35f,.70f);
            c.L(0x7195b7,573,127,573,146,1,.74f);
            c.L(0x7195b7,573,146,554,164,1,.74f);
            c.L(0x7195b7,554,164,6,164,1,.62f);
            c.L(accent,5,7,5,164,2);
            c.Q(accent,433,7,536,7,530,13,427,13,.72f);
            c.Q(accent,541,7,550,7,544,13,535,13);
            c.Q(0x081629,212,9,262,9,214,162,165,162,.19f);

            dl.PushClipRect(c.P(7,9),c.P(207,162),true);
            try
            {
                dl.AddRectFilledMultiColor(c.P(7,9),c.P(207,162),c.C(0x122140),c.C(0x255876),c.C(0x0c1835),c.C(0x37667b));
                c.Q(accent,7,61,207,16,207,87,7,144,.33f);
                for(int i=0;i<18;i++)
                {
                    float x=222-((i*53+seconds*(46+(i%5)*26))%314);
                    float y=18+((i*31)%147)-x*.09f;
                    float length=20+(i*37)%78;
                    c.T(i%3==0?accent:0xd2f9ff,x,y,x+length,y-length*.19f,x+length,y-length*.19f+1+i%3,.15f+i%3*.10f);
                }
                if(portrait!=null && portrait.Width>0 && portrait.Height>0)
                {
                    // Center crop using matched screen and UV slopes so the image is never sheared.
                    const float aspect=200f/153f;
                    float ratio=portrait.Width/(float)portrait.Height;
                    float zoom=1.015f+.08f*(1-enter)+.009f*MathF.Sin(seconds*2);
                    float sx=MathF.Min(1,aspect/ratio)/zoom;
                    float sy=MathF.Min(1,ratio/aspect)/zoom;
                    float u=(1-sx)*.5f, v=(1-sy)*.42f;
                    dl.AddImageQuad(portrait.Handle,c.P(7,9),c.P(207,9),c.P(170,162),c.P(7,162),
                        new(u,v),new(u+sx,v),new(u+sx*.815f,v+sy),new(u,v+sy),c.C(0xffffff));
                }
                else Face(c.Move(-14*(1-enter),1.25f*MathF.Sin(seconds*3.7f)),m,seconds,accent);
                for(int i=0;i<4;i++)
                {
                    float y=28+i*36;
                    c.T(0xe8ffff,7,y,7,y+2.5f,30+i*7,y-5,.48f);
                }
                if(seconds<.48f){
                    float edge=seconds*560-32;
                    c.Q(0xffffff,edge,9,edge+17,9,edge-20,162,edge-37,162,.21f);
                }
                c.Q(0x142639,207,9,211,9,211,162,170,162);
                c.Q(0x091829,202,9,207,9,170,162,165,162);
                c.L(accent,203,9,166,162,2.2f);
                c.L(0xffffff,199,9,187,59,1.4f,.96f);
                c.L(accent,9,11,48,11,2);
                c.L(accent,9,11,9,34,2);
                for(int i=0;i<3;i++)c.Q(accent,13+9*i,157,18+9*i,148,24+9*i,148,19+9*i,157,1-i*.24f);
            }
            finally { dl.PopClipRect(); }
            c.L(accent,211,11,201,52,1.25f,.80f);
            c.L(accent,182,133,175,161,1.25f,.80f);
            c.L(accent,208,56,549,56,1,.4f);
            c.L(accent,208,56,263,56,2.2f);
            c.Q(accent,210,36,216,30,222,36,216,42);
            c.Q(0x143951,213,36,216,33,219,36,216,39);
            for(int i=0;i<5;i++)
            {
                float h=4+i*2.8f+MathF.Sin(seconds*6-i)*1.75f;
                c.R(accent,517+i*7,43-h,521+i*7,43,.9f);
            }
            c.R(0x38556c,197,149,545,151);
            c.R(accent,197,149,197+348*Sat(end/duration),151,.88f);
            float textIn=Rise((seconds-.045f)/.17f);
            var words=new Canvas(dl,c.P(17*(1-textIn),0),scale,opacity*textIn);
            Text(words,speaker??"",message??"",accent);
        }
        finally {dl.PopClipRect();}
    }

    private static void Text(Canvas c,string speaker,string message,uint accent)
    {
        var d=c.D;
        var font=ImGui.GetFont();
        float baseFont=MathF.Max(1,ImGui.GetFontSize());
        float nameWidth=ImGui.CalcTextSize(speaker).X/baseFont;
        float title=Math.Clamp(270f/MathF.Max(1,nameWidth),14,21);
        d.PushClipRect(c.P(226,14),c.P(504,53),true);
        try{d.AddText(font,title*c.Scale,c.P(229,36-title*.5f),c.C(accent),speaker,0);}
        finally{d.PopClipRect();}
        float f=21f;
        // Match the current Dalamud font and its actual wrapping. Keep multi-line chat legible.
        while(f>14 && ImGui.CalcTextSize(message,false,344*baseFont/f).Y*f/baseFont>77) f-=1;
        d.PushClipRect(c.P(197,61),c.P(552,144),true);
        try
        {
            d.AddText(font,f*c.Scale,c.P(200,67),c.C(0x000617,.7f),message,344*c.Scale);
            d.AddText(font,f*c.Scale,c.P(200,66),c.C(0xf4fbff),message,344*c.Scale);
        }
        finally{d.PopClipRect();}
    }

    // Original radio operator. The face and lids are drawn independently to support blinking and speech.
    private static void Face(Canvas c,int m,float t,uint accent)
    {
        const uint ink=0x101634, hair=0x125675, bright=0x25c9c4, skin=0xffcaab, shade=0xe98e80;
        float flutter=2.7f*MathF.Sin(t*3.4f);
        float tilt=m==3?-3:m==4?3:0;
        float talk=Sat((MathF.Sin(t*20)+MathF.Sin(t*13.7f)+.8f)*.4f)*(1-Rise((t-1.3f)/.78f));
        float blink=Sat(MathF.Abs((t+.42f)%2.85f-1.76f)/.082f);
        c.Oval(ink,94,75,72,80);
        c.T(ink,35,48,16,138+flutter,76,105);
        c.T(hair,35,56,22,130+flutter,63,95);
        c.T(ink,146,50,178,115+flutter,132,108);
        c.T(hair,145,54,172,111+flutter,137,105);
        c.Oval(0x193d67,90,69,65,73);
        c.Oval(hair,101,61,60,62);
        c.Oval(bright,108,41,46,38);
        c.Arc(0xafeef5,38,54,60,-10,120,10,2.2f,.77f);
        // Base layer and high collar.
        c.Q(0x10172b,17,166,51,133,142,131,181,166);
        c.Q(0xf0f6ff,19,165,52,135,69,139,48,166);
        c.Q(0x799cbc,23,165,43,144,54,143,38,166);
        c.Q(0xf0f6ff,130,135,148,134,188,167,141,166);
        c.L(accent,40,165,56,146,3);
        c.Q(0x95485b,73,107,124,110,124,145,84,147);
        c.T(shade,82,127,123,134,103,154);
        c.Q(0x213650,53,122,100,146,111,168,64,157);
        c.Q(0x365a75,55,125,88,143,93,153,65,140);
        c.Q(0x264763,116,148,149,125,144,152,108,167);
        c.L(accent,58,129,95,148,2.4f);
        c.L(accent,126,144,145,131,2.4f);
        c.Spark(112,154,7,accent);
        // Cheeks and continuous jaw contour.
        c=c.Move(0,tilt);
        var d=c.D;
        d.PathLineTo(c.P(55,62));
        d.PathBezierCubicCurveTo(c.P(52,25),c.P(150,10),c.P(155,55),16);
        d.PathBezierCubicCurveTo(c.P(158,88),c.P(150,111),c.P(121,130),12);
        d.PathBezierQuadraticCurveTo(c.P(112,136),c.P(101,130),8);
        d.PathBezierCubicCurveTo(c.P(76,119),c.P(55,104),c.P(55,62),12);
        d.PathFillConvex(c.C(skin));
        c.T(shade,57,62,86,65,70,107,.78f);
        c.T(shade,71,63,132,43,113,65,.65f);
        c.Arc(0xa95664,78,115,103,135,115,132,1.4f);
        c.Oval(0xff766f,83,96,11,4.2f,m==5?.66f:.26f);
        c.Oval(0xff766f,142,94,8,3.8f,m==5?.68f:.27f);
        c.T(0xcf726a,117,90,121,95,116,96,.86f);
        c.L(0xffefc9,116,87,116,91,1.55f);
        Eye(c,92,80,1,m,blink);
        Eye(c,137,78,-.76f,m,m==5?0:blink);
        if(m==1 || m==6)
        {
            float h=(m==6?9:11)+talk*4;
            c.Oval(0x782e43,115,109,12,h*.72f);
            c.Oval(0xff8478,115,111+h*.24f,7.6f,h*.31f);
            c.Arc(0xfff5da,105,106,115,108,125,104,3.5f);
        }
        else if(m==3)c.Oval(0x773646,116,109,5.5f,6+talk*2);
        else
        {
            c.Arc(0x863947,104,108,115,m==4?102:m==2?107:115,125,106,1.8f);
            if(talk>.2f)c.Oval(0xab4250,115,m==4?106:109,6.4f,talk*3);
            else c.L(0xffedcf,111,114,117,113,.95f);
        }
        // Offset swept fringe, fine highlights, and a radio headset.
        c.T(0x083955,141,32,160,55,160,96+flutter);
        c.T(bright,139,26,159,53,154,73);
        c.T(0x166783,49,49,99,25,63,126+flutter);
        c.T(0x24b7b6,54,44,91,28,68,100+flutter);
        c.T(0x0d4c68,59,43,124,22,74,71);
        c.T(bright,64,37,130,15,80,63);
        c.T(0x177b90,83,48,130,23,105,68+flutter);
        c.T(bright,86,42,137,16,110,61+flutter);
        c.T(0x157a89,117,25,139,24,136,54+flutter);
        c.T(bright,114,22,137,19,132,49+flutter);
        c.Arc(0x9dfff1,71,38,102,12,131,23,3,.82f);
        c.L(0xcafffb,82,40,89,35,2);
        c.L(0xcafffb,90,38,96,34,1.6f);
        c.L(0xb2ffef,109,42,118,32,1.6f);
        c.Arc(0x11203b,42,86,27,44,68,15,9);
        c.Arc(0xe0f9fd,40,79,30,45,66,16,4);
        c.Oval(ink,49,85,20,27);
        c.Oval(0x9eb9cf,48,84,16,23);
        c.Oval(0x283850,46,84,14,20);
        c.Oval(accent,46,84,8,13);
        c.Oval(0x172642,46,84,5,9);
        c.L(0xe6ffff,46,78,46,87,2);
        c.Arc(ink,49,97,60,122,91,118,4.8f);
        c.Arc(0x8ba8c4,49,96,60,119,91,117,1.4f);
        c.Oval(ink,92,117,8,4.4f);
        c.L(accent,92,116,96,116,1.8f);
        c.Q(0xff9a42,48,58,65,42,71,45,54,61);
        c.L(0xffefd4,55,54,64,45,2);
        if(m==1||m==5){c.Spark(167,48+flutter,9,accent);c.Spark(26,35-flutter,6,0xffffff);}
        if(m==3||m==6){
            c.L(accent,164,38,178,26,3);
            c.L(accent,169,46,188,41,2.5f);
        }
    }

    private static void Eye(Canvas c,float x,float y,float side,int m,float open)
    {
        const uint ink=0x291d39;
        float w=13*side;
        float h=(m==3?11:m==6||m==2?6.8f:8.5f)*open;
        float slope=m==6?6:m==2?4:m==4?-5:0;
        float brow=y-(m==3?19:14);
        c.Arc(ink,x-w,brow-slope*.55f,x,brow-4,x+w*.92f,brow+slope,2.55f);
        if(h<1 || m==1)
        {
            c.Arc(ink,x-w,y+1,x,y-9,x+w,y+1,2.6f);
            return;
        }
        c.Oval(0xfff8e9,x,y,MathF.Abs(w),h);
        float u=x+1.5f,r=MathF.Min(MathF.Abs(w)*.78f,h*.90f);
        c.Oval(ink,u,y,r,h);
        c.Oval(0xec892f,u,y+.5f,r*.8f,h*.84f);
        c.Oval(0xffdb65,u,y+h*.45f,r*.67f,h*.42f);
        c.Oval(ink,u,y-h*.12f,r*.46f,h*.64f);
        c.Oval(0xffffff,u-r*.32f,y-h*.35f,MathF.Min(2.4f,r*.4f),h*.28f);
        c.Oval(0xffffef,u+r*.42f,y+h*.34f,r*.16f,h*.14f);
        c.Arc(ink,x-w,y-slope*.6f,x-w*.2f,y-h*1.92f,x+w,y+slope*.34f,2.55f);
        c.T(ink,x-w*.58f,y-h*.6f,x-w*1.4f,y-h*.76f,x-w*.90f,y+.75f);
        c.Arc(0x8d4c56,x-w*.81f,y+h*.61f,x-w*.3f,y+h*1.2f,x+w*.45f,y+h*.86f,1.15f);
    }
}

