using System.Numerics;
namespace SignalChat;

internal static class ChatButtonLayout
{
    // ChatLog.uld uses 28-unit cells on a 24-unit pitch. Only the central
    // 20 units of each cell are visible. Start outside the full native X cell.
    public static bool TryPlace(Vector2 viewport, Vector2 size, Vector2 close, Vector2 extent,
        out Vector2 position, out Vector2 buttonSize)
    {
        position=buttonSize=default;
        if (!(size.X>0 && size.Y>0 && extent.X is >=12 and <=140 &&
              extent.Y is >=12 and <=140 && MathF.Abs(extent.X-extent.Y)<=2)) return false;
        float side=MathF.Round(extent.X*(20f/28));
        var p=new Vector2(MathF.Ceiling(close.X+extent.X),
                          MathF.Round(close.Y+(extent.Y-side)/2));
        if (!(close.X>=0 && close.Y>=0 && p.X+side<=size.X && p.Y+side<=size.Y &&
              float.IsFinite(viewport.X+p.X) && float.IsFinite(viewport.Y+p.Y))) return false;
        position=viewport+p;
        buttonSize=new(side);
        return true;
    }
}
