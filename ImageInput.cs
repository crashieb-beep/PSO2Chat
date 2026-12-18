using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SignalChat;

/// <summary>Imports one local JPEG or PNG frame into a bounded, straight-alpha RGBA buffer.</summary>
public static class ImageInput
{
    private const int MaxBytes = 16 * 1024 * 1024, MaxPixels = 24_000_000, MaxSide = 16384, Limit = 640;

    public static (byte[] Rgba, int Width, int Height) Load(string path)
    {
        var data = ReadLocal(path);
        bool png = data[0] == 0x89 && data.AsSpan(1, 7).SequenceEqual("PNG\r\n\x1a\n"u8);
        if (!png && !(data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff))
            throw new InvalidDataException("Choose a PNG or JPEG image.");

        // Reuse an existing STA if the caller has one. Balance successful COM initialization only.
        int hr = CoInitializeEx(0, 0);
        if (hr < 0 && hr != unchecked((int)0x80010106))
            throw new InvalidDataException("Windows imaging is unavailable.");
        try { return Decode(data, png); }
        catch (COMException e) { throw new InvalidDataException("Windows could not decode this image.", e); }
        finally { if (hr >= 0) CoUninitialize(); }
    }

    private static byte[] ReadLocal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.AsSpan(2).Contains(':') || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Choose a local file on a drive.", nameof(path));
        path = Path.GetFullPath(path);
        if (new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            throw new IOException("The image must be on a local drive.");
        // Check each parent before descending. A junction on a local drive can point to a share.
        for (int i = 3; i <= path.Length; i++)
        {
            if (i < path.Length && path[i] != '\\') continue;
            var flags = File.GetAttributes(path[..i]);
            if ((flags & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new IOException("Choose a local copy outside links and cloud placeholders.");
        }
        using var f = File.OpenRead(path);
        long length = f.Length;
        if (length is < 8 or > MaxBytes) throw new InvalidDataException("Choose a PNG or JPEG of at most 16 MiB.");
        var bytes = new byte[(int)length];
        f.ReadExactly(bytes);
        return bytes;
    }

    // WIC COM ABI from wincodec.h. Use only Windows' built-in codecs, including for unknown extensions.
    private static readonly Guid Jpeg = new("9456a480-e88b-43ea-9e73-0b2d9b71b1ca");
    private static readonly Guid Png = new("e018945b-aa86-4008-9bd4-6777a1e40c11");
    private static readonly Guid Decoder = new("9edde9e7-8dee-47ea-99df-e6faf2ed44bf");
    private static readonly Guid FactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid Factory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid Pbgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    private static readonly Guid Rgba = new("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");

    [DllImport("ole32", ExactSpelling = true)] private static extern int CoInitializeEx(nint reserved, uint mode);
    [DllImport("ole32", ExactSpelling = true)] private static extern void CoUninitialize();
    [DllImport("ole32", ExactSpelling = true)] private static extern int CoCreateInstance(in Guid cls, nint outer, uint context, in Guid iid, out nint obj);
    [DllImport("ole32", ExactSpelling = true)] private static extern unsafe int PropVariantClear(byte* value);
    [DllImport("shlwapi", ExactSpelling = true)] private static extern nint SHCreateMemStream(byte[] data, uint length);
    [DllImport("windowscodecs", ExactSpelling = true)] private static extern int WICConvertBitmapSource(in Guid fmt, nint source, out nint result);

    private static unsafe nint Method(nint obj, int index) => (*(nint**)obj)[index];
    private static void Check(int hr)
    {
        if (hr < 0) throw new COMException("Windows Imaging Component failed.", hr);
    }

    private static unsafe (byte[], int, int) Decode(byte[] data, bool png)
    {
        nint decoder = 0, frame = 0, factory = 0, premultiplied = 0, scaler = 0, rgba = 0;
        nint stream = SHCreateMemStream(data, (uint)data.Length);
        if (stream == 0) throw new InvalidDataException("Unable to open the image in memory.");
        try
        {
            Check(CoCreateInstance(png ? Png : Jpeg, 0, 1, Decoder, out decoder));
            // IWICBitmapDecoder.Initialize, GetFrame(0). Metadata is read only on demand.
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Method(decoder, 4))(decoder, stream, 0));
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Method(decoder, 13))(decoder, 0, &frame));
            uint w, h;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Method(frame, 3))(frame, &w, &h));
            if (w is 0 or > MaxSide || h is 0 or > MaxSide || (ulong)w * h > MaxPixels)
                throw new InvalidDataException("Image exceeds 24 megapixels or 16,384 pixels on one side.");
            int orientation = png ? 1 : Orientation(frame);
            nint source = frame;
            if (Math.Max(w, h) > Limit)
            {
                double scale = (double)Limit / Math.Max(w, h);
                w = (uint)Math.Max(1, Math.Round(w * scale));
                h = (uint)Math.Max(1, Math.Round(h * scale));
                // Filter in premultiplied color so transparent borders never tint the artwork.
                Check(WICConvertBitmapSource(Pbgra, frame, out premultiplied));
                Check(CoCreateInstance(FactoryClass, 0, 1, Factory, out factory));
                // IWICImagingFactory.CreateBitmapScaler, IWICBitmapScaler.Initialize (Fant area filter).
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(factory, 11))(factory, &scaler));
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, int>)Method(scaler, 8))(scaler, premultiplied, w, h, 3));
                source = scaler;
            }
            Check(WICConvertBitmapSource(Rgba, source, out rgba));
            var output = new byte[w * h * 4];
            // IWICBitmapSource.CopyPixels covers precisely this buffer.
            fixed (byte* pixels = output)
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, byte*, int>)Method(rgba, 7))(rgba, 0, 4 * w, (uint)output.Length, pixels));
            return Orient(output, (int)w, (int)h, orientation);
        }
        finally
        {
            foreach (nint p in new[] { rgba, scaler, premultiplied, factory, frame, decoder, stream })
                if (p != 0) Marshal.Release(p);
        }
    }

    private static unsafe int Orientation(nint frame)
    {
        nint reader = 0;
        byte* value = stackalloc byte[24]; // PROPVARIANT, large enough for x86 and x64.
        new Span<byte>(value, 24).Clear();
        try
        {
            // IWICBitmapFrameDecode.GetMetadataQueryReader, IWICMetadataQueryReader.GetMetadataByName.
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(frame, 8))(frame, &reader) < 0) return 1;
            fixed (char* property = "/app1/ifd/{ushort=274}")
                if (((delegate* unmanaged[Stdcall]<nint, char*, byte*, int>)Method(reader, 5))(reader, property, value) < 0) return 1;
            return *(ushort*)value == 18 && *(ushort*)(value + 8) is >= 1 and <= 8 ? *(ushort*)(value + 8) : 1;
        }
        finally
        {
            PropVariantClear(value);
            if (reader != 0) Marshal.Release(reader);
        }
    }

    // Apply EXIF orientation after scaling, so even a rotated photo needs only a small second buffer.
    private static (byte[], int, int) Orient(byte[] src, int w, int h, int o)
    {
        if (o == 1) return (src, w, h);
        var dst = new byte[src.Length];
        var a = MemoryMarshal.Cast<byte, uint>(src.AsSpan());
        var b = MemoryMarshal.Cast<byte, uint>(dst.AsSpan());
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int u = o is 2 or 3 or 7 or 8 ? w - 1 - x : x;
            int v = o is 3 or 4 or 6 or 7 ? h - 1 - y : y;
            b[o >= 5 ? u * h + v : v * w + u] = a[y * w + x];
        }
        return o >= 5 ? (dst, h, w) : (dst, w, h);
    }
}
