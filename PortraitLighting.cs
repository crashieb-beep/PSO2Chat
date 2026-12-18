namespace SignalChat;

// Local portrait settings only. The native portrait API takes brightness as
// bytes and the two angles in degrees, vertical first. Limit the tuning range
// before converting, including when loading hand-edited settings.
internal readonly record struct PortraitLighting {
    public const int MaxBrightness=100,MaxHorizontal=90,MaxVertical=60;
    public int Fill {get;init;}=42;
    public int Main {get;init;}=54;
    public int Horizontal {get;init;}=0;
    public int Vertical {get;init;}=-15;
    public PortraitLighting(){}
    public static PortraitLighting Original=>new(){Fill=66,Main=74,Horizontal=25,Vertical=-15};
    public PortraitLighting Clamped()=>new(){
        Fill=Math.Clamp(Fill,0,MaxBrightness),
        Main=Math.Clamp(Main,0,MaxBrightness),
        Horizontal=Math.Clamp(Horizontal,-MaxHorizontal,MaxHorizontal),
        Vertical=Math.Clamp(Vertical,-MaxVertical,MaxVertical)
    };
}
