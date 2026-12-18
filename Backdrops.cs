#nullable enable
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using static System.MathF;

namespace SignalChat;

/// <summary>
/// Framework-thread portrait backgrounds. Get lends the caller a pointer until
/// Dispose. Detach the last borrowed pointer from the preview before disposing.
/// No game render targets or manager slots are owned or touched by this cache.
/// </summary>
internal sealed unsafe class Backdrops(ITextureProvider textures) : IDisposable
{
    private const int Size = 128, Frames = 24, Moods = 9;
    // 216 single-mip BGRA images, at most 13.5 MiB of texels in the kernel.
    private readonly nint[] cache = new nint[Frames * Moods];
    private static readonly float[] Period = [1.20f, 1.65f, 1.24f, 1.92f, 1.16f, 2.8f, 3.4f, 1.65f, 1.8f];
    private bool disposed;

    public Texture* Get(int mood, float seconds)
    {
        if (disposed || (uint)mood >= Moods) return null;
        var t = float.IsFinite(seconds) && seconds > 0 ? seconds / Period[mood] : 0f;
        int frame = Math.Clamp((int)(Frac(t) * Frames), 0, Frames - 1);
        ref var entry = ref cache[Frames * mood + frame];
        if (entry == 0)
        {
            // ConvertToKernelTexture takes its own COM references. Dispose
            // the transient Dalamud wrap now and retain the one kernel ref.
            using var src = textures.CreateFromRaw(RawImageSpecification.Bgra32(Size, Size),
                Paint(mood, frame), $"SignalChat scene {mood + 1}/{frame}");
            entry = textures.ConvertToKernelTexture(src, leaveWrapOpen: true);
        }
        return (Texture*)entry;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        for (var i = 0; i < cache.Length; i++)
        {
            var tex = (Texture*)cache[i];
            cache[i] = 0;
            if (tex != null) tex->DecRef();
        }
    }

    private static float Frac(float x) => x - Floor(x);
    private static float Sat(float x) => Math.Clamp(x, 0f, 1f);
    private static float Sq(float v) => v * v;
    private static float Peak(float x, float width) => Sq(Sat(1f - Abs(x) / width));
    private static float Pulse(float phase) => .5f + .5f * Cos(Tau * phase);
    private static float Rand(int seed)
    {
        var v = unchecked((uint)seed * 0x9e3779b9u);
        v = unchecked((v ^ (v >> 16)) * 0x85ebca6bu);
        return ((v ^ (v >> 13)) >> 8) / 16777216f;
    }

    // Coordinates are centered, with +y down. Bright horizons and moving
    // accents deliberately cross the narrow strip on either side of the face.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static Vector3 Ground(int mood, float x, float y, float t)
    {
        float band = Peak(y, .68f);
        float stripe = x * .34f + y;
        switch (mood)
        {
            case 0:
            case 4:
            {
                bool violet = mood == 4;
                float row = violet ? y - x * .70f : y + x * .19f;
                float streak = Frac(row * 7f + .08f * Sin(Tau * t));
                float sheen = Peak(Frac(1.1f * x + .6f * row - t) - .5f, .27f);
                float core = band * (.72f + .42f * sheen)
                    + .43f * Peak(streak - .21f, .22f) + .12f * Peak(streak - .7f, .07f);
                var baseInk = violet ? new Vector3(39, 9, 84) : new Vector3(3, 21, 77);
                return baseInk + core * (violet ? new Vector3(129, 61, 158) : new Vector3(12, 116, 170))
                     + sheen * new Vector3(23, 31, 44);
            }
            case 2:
            case 7:
            {
                bool gold = mood == 7;
                float v = y + (gold ? -.08f : .03f);
                float r = Sqrt(x * x + v * v);
                float a = Atan2(v, x) / Tau;
                float ring = Frac(r * 3.1f - t);
                float u = Frac((gold ? 16 : 28) * a + (gold ? t : .24f * Sin(Tau * t)));
                float sector = (gold ? .54f : .20f) + .1f * Sin(Tau * (a * 9 - t));
                float ray = Sat((sector - u) * 17) * Sat(u * 24);
                if (gold)
                    return new Vector3(239, 100, 5)
                         + new Vector3(27, 91, 41) * (band + .54f * ray)
                         + new Vector3(35, 63, 75) * Peak(r - .24f, .31f);
                float burst = Sat((.55f - r) * 1.9f) + .22f * band;
                float fringe = Peak(ring - .72f, .14f);
                return new Vector3(88, 3, 27) + new Vector3(204, 33, 4) * (burst + .39f * ray)
                    + new Vector3(125, 118, 26) * (Sq(burst) + .5f * fringe * ray)
                    + new Vector3(84, 49, 15) * Peak(u - .81f, .15f);
            }
            case 3:
            {
                float cloud = .5f + .5f * Sin(x * 11 + y * 6 + Tau * t);
                float edge = Peak(Frac((x + y * .24f) * 3 + t) - .5f, .35f);
                return new Vector3(17, 13, 57) + new Vector3(37, 48, 91) * band
                    + new Vector3(12, 24, 48) * (cloud * .32f + edge * .49f);
            }
            case 6:
            {
                float q = (x - y * .22f) * 9;
                float s = Frac(q) - .5f;
                float panel = Peak(s, .067f) + Peak(Frac(y * 9) - .5f, .065f);
                float scan = Peak(Frac(q / 8 - t) - .5f, .18f);
                float ticks = Abs(s) < .35f && Abs(y - .113f) < .006f ? .44f : 0;
                return new Vector3(18, 34, 54) + new Vector3(59, 81, 96) * band
                    + new Vector3(46, 80, 90) * (.4f * panel + .54f * scan + ticks);
            }
            default:
            {
                float ripple = Sin(Tau * (x * .84f + t)) * .043f + Cos(Tau * (x + y + t)) * .028f;
                float glow = Peak(y + ripple, .61f);
                float wave = Peak(stripe + ripple + .05f, .081f) + .5f * Peak(stripe + ripple - .11f, .035f);
                float shine = Peak(Frac(x - y * .36f - t) - .5f, .26f);
                return mood switch
                {
                    1 => new Vector3(0, 108, 153) + new Vector3(44, 121, 54) * glow
                        + new Vector3(44, 34, 37) * (wave + shine),
                    5 => new Vector3(34, 91, 174) + new Vector3(87, 107, 71) * glow
                        + new Vector3(29, 34, 28) * (wave + .31f * shine),
                    _ => new Vector3(142, 22, 104) + new Vector3(112, 60, 68) * glow
                        + new Vector3(75, 61, 68) * (wave * .46f + shine)
                };
            }
        }
    }

    private static byte Byte(float x) => (byte)Math.Clamp(x + .5f, 0f, 255f);
    private static void Put(Span<byte> p, int i, Vector3 rgb)
    {
        p[i] = Byte(rgb.Z);
        p[i + 1] = Byte(rgb.Y);
        p[i + 2] = Byte(rgb.X);
        p[i + 3] = 255;
    }

    // Short tapered quads with antialiased edges, used for the speed trails and rain.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Stroke(Span<byte> b, int mood, int k, float t)
    {
        bool rain = mood == 3;
        float length = 5 + Rand(5*k + 7) * (rain ? 22 : 44);
        float slope = rain ? -.24f : mood == 4 ? .70f : -.19f;
        float lead = (Size + 2 * length) * Frac(Rand(5*k + 8) + t) - length;
        float track = (Rand(5*k + 9) - .5f) * 1.32f * Size + Size * .5f;
        float width = .45f + Rand(5*k + 10) * (rain ? .65f : 1.6f);
        Vector3 color = (rain ? new Vector3(69, 112, 156) :
            mood == 4 ? new Vector3(143, 76, 164) : new Vector3(90, 158, 189)) * (.3f + .7f * Rand(5*k + 11));
        for (int a = Math.Max(0, (int)(lead - length)); a < Math.Min(Size, lead); a++)
        {
            float u = Sat(1 - (lead - a) / length);
            float pos = track + (a - Size * .5f) * slope;
            for (int j = Math.Max(0, (int)pos - 3); j <= Math.Min(Size - 1, (int)pos + 3); j++)
            {
                float q = u * Sat(width * u + .55f - Abs(j - pos));
                int i = 4 * (rain ? a * Size + j : j * Size + a);
                Put(b, i, new Vector3(b[i+2],b[i+1],b[i]) + color * q);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Accent(Span<byte> b, int mood, int k, float t)
    {
        bool bubble = mood == 5, glint = mood is 1 or 7 or 8;
        int variant = mood * 37;
        float seed = Rand(k*5 + 30 + variant);
        float b0 = Rand(k*5 + 31), b1 = Rand(k*5 + 32 + variant);
        float wave = Pulse(t + seed);
        float size = bubble ? 3 + 12 * b0 : glint ? 2 + 8 * b0 : 1.5f + 2 * b0;
        float x = Size * b1 + 3 * Sin(Tau * (seed + t));
        float y = Size * Rand(k*5 + 33 + variant) - (mood == 6 ? 1 : 5) * wave;
        if (bubble) y = (Size + size * 2) * Frac(seed - t) - size;
        if (k < 4 && glint)
        {
            x = Size * (k % 2 == 0 ? .21f : .79f) + 4 * Sin(Tau * (t + seed));
            y = Size * (k < 2 ? .412f : .585f) + 3 * wave;
            size = 9 + 5 * wave;
        }
        float brightness = .08f + .92f * wave;
        bool heart = mood == 8 && k is >= 4 and < 15;
        if (heart)
        {
            size = 5 + 7 * b0;
            x = Size * (.06f + .88f * b1) + 4 * Sin(Tau * (t + seed));
            y = Size * (.26f + .5f * Rand(5*k + 33)) - 4 * wave;
        }
        var rgb = mood switch
        {
            7 => new Vector3(98, 117, 249), 8 => new Vector3(165, 234, 171),
            2 => new Vector3(219, 151, 35), _ => new Vector3(175, 232, 234)
        };
        for (int v = Math.Max(0, (int)(y - size)); v <= Math.Min(Size-1, y+size); v++)
        for (int u = Math.Max(0, (int)(x - size)); u <= Math.Min(Size-1, x+size); u++)
        {
            float dx = Abs(u-x) / size, dy = Abs(v-y) / size;
            float r = Sqrt(dx*dx + dy*dy);
            float mask = bubble ? (.18f * Sat((1-r)*6) + .31f * Peak(r-.81f, .22f))
                : glint ? .37f * Peak(r,.95f) + Sat(1.15f - dx - dy - 23 * dx * dy)
                : Peak(r, 1);
            if (heart)
            {
                float a = (v - y) / size + .23f;
                float d = a < .0f ? Sqrt(Sq(dx - .33f) + a*a) - .377f
                                   : dx * .85f + a * .58f - .60f;
                mask = .90f * Peak(d, .19f) + .19f * Sat(-d * 5);
            }
            int i = (v*Size+u)*4;
            Put(b,i,new Vector3(b[i+2],b[i+1],b[i]) + rgb * (brightness * mask));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static byte[] Paint(int mood, int frame)
    {
        float t = (float)frame / Frames;
        byte[] image = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
            Put(image,(y * Size + x) * 4,Ground(mood,(x+.5f)/Size-.5f,(y+.5f)/Size-.5f,t));
        if (mood is 0 or 3 or 4)
            for (int k = 0; k < 112; ++k) Stroke(image,mood,k,t);
        else
            for (int k = 0; k < (mood == 6 ? 16 : 38); ++k) Accent(image,mood,k,t);
        return image;
    }
}
