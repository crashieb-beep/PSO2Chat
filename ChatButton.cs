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

    public static bool Draw(Vector2 close, Vector2 extent, bool open, byte alpha, ImTextureID star)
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
            Paint(ImGui.GetWindowDrawList(),ImGui.GetItemRectMin(),size.X,open,hover,ImGui.IsItemActive(),alpha,star);
            if (hover)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.SetTooltip(open?"Close PSO2 Chat":"Open PSO2 Chat");
            }
            return pressed;
        }
        finally { ImGui.End(); ImGui.PopStyleVar(4); }
    }

    static void Paint(ImDrawListPtr d,Vector2 origin,float width,bool open,bool hover,bool held,byte alpha,ImTextureID star)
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
        // Keep the star pixel-aligned, including its pressed inset. Only the rim
        // changes color on hover/open, so the artwork keeps its original palette.
        float inset=held?MathF.Max(1,MathF.Round(s)):0;
        var topLeft=origin+new Vector2(inset);
        float side=width-2*inset;
        if (star.Handle!=0)
        {
            var (uv0,uv1)=StarUv(side);
            d.AddImage(star,topLeft,topLeft+new Vector2(side),uv0,uv1,Ink(0xffffff));
            return;
        }

        // A simple star keeps the button recognizable during asynchronous loading.
        var last=center-new Vector2(0,.44f*side);
        for (int i=1;i<=10;i++)
        {
            float a=i*MathF.PI/5;
            var next=center+new Vector2(MathF.Sin(a),-MathF.Cos(a))*((i%2==0 ? .44f : .21f)*side);
            d.AddTriangleFilled(center,last,next,Ink(0x95efff));
            last=next;
        }
    }

    // Select the nearest prefiltered size to avoid sampling the full 512px
    // emblem directly into a 20px control. See images/render-button.cjs.
    internal static (Vector2,Vector2) StarUv(float side)
    {
        ReadOnlySpan<int> sizes=[10,12,14,16,18,20,22,24,26,28,30,32,35,36,40,44,48,50,56,60,70,80,100];
        int x=1,i=0;
        while (i+1<sizes.Length && side*2>=sizes[i]+sizes[i+1])
            x+=sizes[i++]+2;
        int n=sizes[i];
        return (new(x/1024f,1/102f),new((x+n)/1024f,(1+n)/102f));
    }
}
