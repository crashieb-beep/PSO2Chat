using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace SignalChat;

internal static class SpeechDisplay {
    // Measure and draw with the same font and line width. Keep badges out of
    // the message area so a channel can never obscure the start of the text.
    public static bool Draw(ImDrawListPtr draw,SpeechLine line,long now,ArtRect view,List<ArtRect> reserved,
        Vector2? shoulder,float radius,float k){
        var post=line.Post;
        if(now<post.Time || now>=line.Until || k<=0)return false;
        float unit=Math.Max(1,ImGui.GetFontSize());
        float font=18;
        float nameWidth=ImGui.CalcTextSize(post.From.Name).X*15/unit;
        float badge=ImGui.CalcTextSize(post.Label).X*12/unit;
        float maximum=Math.Min(334,view.Size.X/k-16);
        if(maximum<145)return false;
        float width=Math.Clamp(Math.Max(nameWidth+badge+38,ImGui.CalcTextSize(post.Text).X*font/unit+26),145,maximum);
        float measure()=>ImGui.CalcTextSize(post.Text,false,(width-25)*unit/font).Y*font/unit;
        float textHeight=measure();
        while(textHeight>171 && font>14){font-=1;textHeight=measure();}
        float height=40+MathF.Ceiling(textHeight);
        var size=new Vector2(width,height)*k;
        if(!SpeechPlacement.TryPlace(view,reserved,size,k,line.CanAnchor(now)?shoulder:null,radius,out var place))return false;
        reserved.Add(place.Bounds);
        float enter=Math.Clamp((now-post.Time)/165f,0,1);
        float fade=Math.Min(1,(line.Until-now)/290f);
        float grow=1-MathF.Pow(1-enter,3);
        float opacity=Math.Clamp(Math.Min(enter*1.6f,fade),0,1);
        // Grow from the corner nearest the player. An unlinked message unfolds
        // inward from its screen edge. Reattaching never replays this entrance.
        float zoom=.89f+.11f*grow;
        bool pivotRight=place.Tip.HasValue?place.Left:!place.Left;
        Vector2 pivot=new(pivotRight?size.X:0,place.Tip.HasValue?size.Y:size.Y/2);
        var origin=place.Box.Start+pivot*(1-zoom);
        float s=k*zoom;
        Vector2 P(float x,float y)=>origin+new Vector2(x,y)*s;
        uint C(uint rgb,float a=1)=>((uint)(255*a*opacity)<<24)|((rgb&255)<<16)|(rgb&0xff00)|(rgb>>16);
        uint theme=post.Channel switch {
            SpeechChannel.Tell=>0x983564u, SpeechChannel.Company=>0x24694cu,
            SpeechChannel.Linkshell=>0x694391u, SpeechChannel.Group=>0x235e9cu,
            _=>post.From.Local?0xa5262cu:0x235674u
        };
        uint header=C(theme),paper=C(0xfbfaf2,.99f),shade=C(0x090e1b,.64f);
        var a=P(0,0);var b=P(width,height);
        draw.AddRectFilled(P(-2,-1),P(width+2,height+3),shade,7*s);
        draw.AddRectFilled(P(-1,-1),P(width+1,height+1),C(0xffffff),6*s);
        draw.AddRectFilled(a,b,paper,6*s);
        draw.AddRect(a,b,header,5*s,ImDrawFlags.None,Math.Max(1,2*s));
        if(place.Tip is {} tip){
            float left=place.Left?width-36:14;
            float right=left+22;
            draw.AddTriangleFilled(P(left-2,height+1),P(right+2,height+1),tip+new Vector2(0,2*s),shade);
            draw.AddTriangleFilled(P(left-2,height),P(right+2,height),tip,header);
            draw.AddTriangleFilled(P(left+1,height-2),P(right-1,height-2),Vector2.Lerp(tip,P((left+right)/2,height),.19f),paper);
        }
        draw.PathLineTo(P(3,3));draw.PathLineTo(P(width-12,3));draw.PathLineTo(P(width-3,12));
        draw.PathLineTo(P(width-3,23));draw.PathLineTo(P(3,23));draw.PathFillConvex(header);
        var f=ImGui.GetFont();
        draw.PushClipRect(P(3,2),P(width-3,height-2),true);
        float nameSize=15*Math.Clamp((width-34-badge)/Math.Max(1,nameWidth),.55f,1);
        draw.AddText(f,s*nameSize,P(10,13-nameSize/2),C(0xffffff),post.From.Name,0);
        draw.AddText(f,s*12,P(width-badge-13,7),C(0xffffff,.9f),post.Label,0);
        draw.AddText(f,s*font,P(12,30),C(0x181b24),post.Text,(width-24)*s);
        draw.PopClipRect();
        return true;
    }
}
