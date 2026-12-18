using System.Numerics;
namespace SignalChat;

// A chat picture may only occupy four intact rows of its own link.
// The chat-side preview remains available if the log scrolls or wraps.
internal static class InlineLayout {
    public const int Count=4;

    public static bool TryFit(ReadOnlySpan<Vector4> rows, Vector2 panelMin, Vector2 panelMax,
        Vector2 pixels, out Vector2 imageMin, out Vector2 imageMax) {
        imageMin=imageMax=default;
        if (rows.Length!=Count || !(pixels.X>0 && pixels.Y>0 && pixels.X<=384 && pixels.Y<=384)) return false;
        var first=rows[0];
        float h=first.W-first.Y;
        if (!(h>=2 && h<=500))return false;
        for(int i=0;i<rows.Length;i++) {
            var r=rows[i];
            if (!(r.X>=panelMin.X && r.Y>=panelMin.Y && r.Z<=panelMax.X && r.W<=panelMax.Y &&
                  r.Z-r.X>=12 && MathF.Abs(r.X-first.X)<=2 && MathF.Abs(r.Z-first.Z)<=2 &&
                  MathF.Abs(r.W-r.Y-h)<=2 && r.W>r.Y))return false;
            if(i==0)continue;
            var prev=rows[i-1];
            if(r.Y<=prev.Y || MathF.Abs(r.Y-prev.W)>h*.55f || r.W<=prev.W)return false;
        }
        Vector2 tl=new(first.X,first.Y),br=new(first.Z,rows[^1].W);
        var size=br-tl;
        if(size.Y<12)return false;
        var scaled=pixels*Math.Min((size.X-4)/pixels.X,(size.Y-4)/pixels.Y);
        imageMin=tl+(size-scaled)*.5f;
        imageMax=imageMin+scaled;
        return true;
    }
}
