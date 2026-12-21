using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
namespace SignalChat;

public sealed partial class Plugin {
    // Use only the game's original sender for identity. A cosmetic name
    // replacement or another link in the message cannot identify an actor.
    static PlayerPayload? PlayerSender(IChatMessage message){
        try{
            return SeString.Parse(message.OriginalSender.Data.Span).Payloads
                .OfType<PlayerPayload>().FirstOrDefault();
        }catch(Exception){return null;}
    }

    static bool OwnSpeech(IChatMessage message,string originalName,PlayerPayload? sender,SelfIdentity? me)=>
        SpeechFeed.IsOwn(message.LogKind==XivChatType.TellOutgoing,message.LogKind==XivChatType.TellIncoming,
            me?.Name??"",me?.World??0,originalName,sender?.World.RowId??0,sender!=null,
            message.SourceKind==XivChatRelationKind.LocalPlayer);
}

internal static class SpeechDisplay {
    internal readonly record struct Metrics(Vector2 Size,BalloonPainter.Layout Flow,float NameWidth,float Badge);
    public static Metrics Measure(SpeechLine line,ArtRect view,float k){
        var post=line.Post;
        float unit=Math.Max(1,ImGui.GetFontSize());
        float nameWidth=ImGui.CalcTextSize(post.From.Name).X*15/unit;
        float badge=ImGui.CalcTextSize(post.Label).X*12/unit;
        bool styled=BalloonText.Parse(post.Text).Style!=BubbleStyle.Normal;
        float maximum=Math.Min((post.Text.Length>165?470:344)+(styled?154:0),view.Size.X/k-8);
        if(maximum<115)return default;
        float min=Math.Max(145,nameWidth+(styled?36:badge+38));
        var flow=BalloonPainter.Fit(line,post.Text,min,maximum,Math.Min(375,view.Size.Y/k-58),styled?28:24);
        return new(styled?flow.Size:new(flow.Width,40+flow.Height),flow,nameWidth,badge);
    }
    // Measure and draw with the same font and line width. Keep badges out of
    // the message area so a channel can never obscure the start of the text.
    public static bool Draw(ImDrawListPtr draw,SpeechLine line,long now,ArtRect view,List<ArtRect> reserved,
        Vector2? crown,float radius,float k){
        var post=line.Post;
        if(now<post.Time || now>=line.Until || k<=0)return false;
        var metrics=Measure(line,view,k);
        if(!SpeechPlacement.TryPlace(view,reserved,metrics.Size*k,k,line.CanAnchor(now)?crown:null,radius,out var place))return false;
        reserved.Add(place.Bounds);
        Paint(draw,line,now,metrics,place,k);
        return true;
    }

    public static void Paint(ImDrawListPtr draw,SpeechLine line,long now,Metrics metrics,
                             SpeechPlacement place,float k){
        var post=line.Post;
        var (unscaled,flow,nameWidth,badge)=metrics;
        float width=unscaled.X,height=unscaled.Y;
        var size=unscaled*k;
        float enter=Math.Clamp((now-post.Time)/165f,0,1);
        float fade=Math.Min(1,(line.Until-now)/290f);
        float grow=1-MathF.Pow(1-enter,3);
        float opacity=Math.Clamp(Math.Min(enter*1.6f,fade),0,1);
        // Grow from the corner nearest the player. An unlinked message unfolds
        // inward from its screen edge. Reattaching never replays this entrance.
        float zoom=.89f+.11f*grow;
        bool pivotRight=place.Tip.HasValue?place.Left:!place.Left;
        bool centered=post.From.Local || place.Overhead;
        Vector2 pivot=new(centered?size.X/2:pivotRight?size.X:0,place.Tip.HasValue?size.Y:size.Y/2);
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
        if(flow.Style!=BubbleStyle.Normal){
            if(post.Channel is SpeechChannel.Nearby or SpeechChannel.Plugin)header=C(0xa52d2b);
            BalloonPainter.Styled(draw,flow,a,s,post.From.Name,place.Tip,header,
                C(0xfff8f0,.985f),C(0x270e16,.34f),C(0xffffff),C(0x110f16));
            return;
        }
        draw.AddRectFilled(P(-2,-1),P(width+2,height+3),shade,7*s);
        draw.AddRectFilled(P(-1,-1),P(width+1,height+1),C(0xffffff),6*s);
        draw.AddRectFilled(a,b,paper,6*s);
        draw.AddRect(a,b,header,5*s,ImDrawFlags.None,Math.Max(1,2*s));
        if(place.Tip is {} tip){
            float left=centered?Math.Clamp((tip.X-origin.X)/s-11,7,width-29):place.Left?width-36:14;
            float right=left+22;
            draw.AddTriangleFilled(P(left-2,height+1),P(right+2,height+1),tip+new Vector2(0,2*s),shade);
            draw.AddTriangleFilled(P(left-2,height),P(right+2,height),tip,header);
            draw.AddTriangleFilled(P(left+1,height-2),P(right-1,height-2),Vector2.Lerp(tip,P((left+right)/2,height),.19f),paper);
        }
        draw.PathLineTo(P(3,3));draw.PathLineTo(P(width-12,3));draw.PathLineTo(P(width-3,12));
        draw.PathLineTo(P(width-3,23));draw.PathLineTo(P(3,23));draw.PathFillConvex(header);
        var f=ImGui.GetFont();
        draw.PushClipRect(P(3,2),P(width-3,height-2),true);
        float nameSize=15*Math.Clamp((width-34-badge)/Math.Max(1,nameWidth),.1f,1);
        draw.AddText(f,s*nameSize,P(10,13-nameSize/2),C(0xffffff),post.From.Name,0);
        draw.AddText(f,s*12,P(width-badge-13,7),C(0xffffff,.9f),post.Label,0);
        draw.AddText(f,s*flow.Font,P(12,30),C(0x181b24),flow.Text,0);
        draw.PopClipRect();
    }
}
