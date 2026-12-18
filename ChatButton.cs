using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace SignalChat;

// A single mouse target. Never put a transparent window over the log or its controls.
internal static class ChatButton
{
    const ImGuiWindowFlags Flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
        ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav |
        ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse;

    public static bool Draw(Vector2 close, Vector2 extent, bool open, byte alpha)
    {
        var view=ImGui.GetMainViewport();
        if (alpha<16 || !ChatButtonLayout.TryPlace(view.Pos,view.Size,close,extent,out var pos,out var size))
            return false;
        ImGui.SetNextWindowViewport(view.ID);
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize,Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize,0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding,0f);
        bool visible=ImGui.Begin("###PSO2ChatLauncher",Flags);
        try
        {
            if (!visible) return false;
            bool pressed=ImGui.InvisibleButton("##TogglePSO2Chat",size);
            bool hover=ImGui.IsItemHovered();
            Paint(ImGui.GetWindowDrawList(),ImGui.GetItemRectMin(),size.X,open,hover,ImGui.IsItemActive(),alpha);
            if (hover)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip(open?"Close PSO2 Chat":"Open PSO2 Chat");
            }
            return pressed;
        }
        finally { ImGui.End(); ImGui.PopStyleVar(4); }
    }

    static void Paint(ImDrawListPtr d,Vector2 origin,float width,bool open,bool hover,bool held,byte alpha)
    {
        float s=width/20f;
        Vector2 P(float x,float y)=>origin+new Vector2(x,y)*s;
        uint Ink(uint rgb)=>((uint)alpha<<24)|((rgb&255)<<16)|(rgb&0xff00)|(rgb>>16);
        // Bevel and gloss follow the other circular chat controls.
        var center=P(10,10);
        d.AddCircleFilled(center,10*s,Ink(0x18191c),32);
        d.AddCircleFilled(P(10,9.6f),9.45f*s,Ink(hover?0xffedb2u:open?0x6deaffu:0x949591u),32);
        d.AddCircleFilled(P(10,10.35f),8.7f*s,Ink(held?0x132433u:open?0x164560u:0x343639u),32);
        if (!held)
        {
            d.PushClipRect(origin,P(20,10),true);
            d.AddCircleFilled(P(10,10.35f),8.65f*s,Ink(open?0x267698u:hover?0x656b70u:0x56595bu),32);
            d.PopClipRect();
        }
        // A speech balloon drawn at native scale avoids a dependency on an icon font.
        float dy=held?1:0;
        uint glyph=Ink(hover?0xfff2cau:open?0xf1ffffu:0xa1ecffu);
        d.AddTriangleFilled(P(7,11+dy),P(6.2f,15.6f+dy),P(11,12+dy),glyph);
        d.AddRectFilled(P(4.5f,5.5f+dy),P(15.5f,13.1f+dy),glyph,2.8f*s);
        for (int i=-1;i<=1;i++) d.AddCircleFilled(P(10+3*i,9.3f+dy),.95f*s,Ink(0x183141),10);
    }
}
