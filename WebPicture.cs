#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace SignalChat;

/// <summary>Small, single-image WebP payloads. The only native dependency is the pinned
/// x64 libwebp 1.6.0 next to this assembly. No system codec search or metadata handling.</summary>
public static class WebPicture
{
    public const int MaxBytes=2700, MaxSide=384;
    private const string Hash="188ACFF0CE3DF371CC665ACEB5DB12A76AB26C5BAD717977A96E38C9BFEAC141";
    private static string? pluginDir;

    // Dalamud may load the managed assembly from memory, where Assembly.Location is empty.
    public static void Initialize(string pluginDirectory)
    {
        if(!Path.IsPathFullyQualified(pluginDirectory))throw new ArgumentException("Expected the absolute plugin directory.");
        pluginDir=Path.GetFullPath(pluginDirectory);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nuint Compress(nint rgba,int w,int h,int stride,float quality,out nint output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Release(nint output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Inspect(nint data,nuint size,out int width,out int height);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Expand(nint data,nuint size,nint rgba,nuint capacity,int stride);

    private sealed class Library : IDisposable
    {
        private readonly nint handle;
        internal Library()
        {
            if(!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture!=Architecture.X64)
                throw new PlatformNotSupportedException("The bundled WebP codec requires Windows x64.");
            string? dir=pluginDir??Path.GetDirectoryName(typeof(WebPicture).Assembly.Location);
            if(string.IsNullOrEmpty(dir)||!Path.IsPathFullyQualified(dir))throw new DllNotFoundException("Unknown plugin directory.");
            string file=Path.Combine(dir,"webp.dll");
            using var stream=File.OpenRead(file);
            if(stream.Length!=536064 || Convert.ToHexString(SHA256.HashData(stream))!=Hash)
                throw new InvalidDataException("Unexpected WebP library. Reinstall the complete plugin release.");
            handle=NativeLibrary.Load(file);
        }
        internal T Export<T>(string name) where T:Delegate
            => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle,name));
        public void Dispose()=>NativeLibrary.Free(handle);
    }

    private static bool InRange(int w,int h) => w is >=1 and <=MaxSide && h is >=1 and <=MaxSide;
    private static InvalidDataException Invalid()=>new("Invalid or unsupported static WebP image.");

    // Compression trials may exceed MaxBytes. Use the actual length when searching for a fit.
    public static unsafe byte[] Encode(byte[] rgba,int width,int height,float quality)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if(!InRange(width,height)||rgba.Length!=width*height*4)throw new ArgumentException("Expected tightly packed RGBA pixels up to 384 x 384.");
        if(!float.IsFinite(quality)||quality<0||quality>100)throw new ArgumentOutOfRangeException(nameof(quality));
        using var lib=new Library();
        var encode=lib.Export<Compress>("WebPEncodeRGBA");
        var free=lib.Export<Release>("WebPFree");
        nint ptr=0;
        try
        {
            nuint count;
            fixed(byte* src=rgba) count=encode((nint)src,width,height,width*4,quality,out ptr);
            if(ptr==0 || count<20 || count>4*1024*1024)throw new InvalidDataException("WebP encoding failed.");
            byte[] encoded=new byte[(int)count];
            Marshal.Copy(ptr,encoded,0,encoded.Length);
            return encoded;
        }
        finally {if(ptr!=0)free(ptr);}
    }

    private static int U24(ReadOnlySpan<byte> s) => s[0]|s[1]<<8|s[2]<<16;
    private static uint U32(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt32LittleEndian(s);

    // Allow only one VP8/VP8L frame, optionally preceded by VP8X and one ALPH.
    // Check canvas AND frame dimensions before libwebp sees any untrusted bytes.
    private static (int Width,int Height) Dimensions(ReadOnlySpan<byte> b)
    {
        if(b.Length is <26 or >MaxBytes || (b.Length&1)!=0 || !b[..4].SequenceEqual("RIFF"u8) ||
           U32(b[4..])!=b.Length-8 || !b[8..12].SequenceEqual("WEBP"u8))throw Invalid();
        int cw=0,ch=0;
        bool alphaFlag=false,alphaChunk=false;
        b=b[12..];
        while(b.Length>=8)
        {
            var tag=b[..4];
            uint count=U32(b[4..]);
            if(count==0 || count>b.Length-8)throw Invalid();
            int n=(int)count;
            if((n&1)!=0 && (8+n>=b.Length || b[8+n]!=0))throw Invalid();
            var chunk=b.Slice(8,n);
            b=b[(8+n+(n&1))..];
            if(tag.SequenceEqual("VP8X"u8))
            {
                // Metadata, animation, and reserved flags/bytes are all forbidden.
                if(cw!=0 || n!=10 || (U32(chunk)&~0x10u)!=0)throw Invalid();
                cw=1+U24(chunk[4..]); ch=1+U24(chunk[7..]);
                if(!InRange(cw,ch))throw Invalid();
                alphaFlag=chunk[0]==0x10;
                continue;
            }
            if(tag.SequenceEqual("ALPH"u8))
            {
                if(!alphaFlag || alphaChunk || n<2 || (chunk[0]&0xe2)!=0 ||
                   ((chunk[0]&1)==0 && n!=cw*ch+1))throw Invalid();
                alphaChunk=true;
                continue;
            }
            if(!b.IsEmpty)throw Invalid(); // no trailing tags, images or bytes
            int w,h;
            if(tag.SequenceEqual("VP8 "u8))
            {
                if(alphaFlag!=alphaChunk || n<=10 || U24(chunk[3..])!=0x2a019d)throw Invalid();
                int frame=U24(chunk);
                if((frame&0x19)!=0x10 || (frame>>5)==0 || (frame>>5)>n-10)throw Invalid();
                w=BinaryPrimitives.ReadUInt16LittleEndian(chunk[6..]);
                h=BinaryPrimitives.ReadUInt16LittleEndian(chunk[8..]);
            }
            else if(tag.SequenceEqual("VP8L"u8))
            {
                if(n<=5 || chunk[0]!=0x2f || alphaChunk)throw Invalid();
                uint bits=U32(chunk[1..]);
                if((bits>>29)!=0 || (cw!=0 && alphaFlag!=((bits&0x10000000u)!=0)))throw Invalid();
                w=(int)(bits&0x3fff)+1; h=(int)((bits>>14)&0x3fff)+1;
            }
            else throw Invalid();
            if(!InRange(w,h) || (cw!=0 && (cw!=w||ch!=h)))throw Invalid();
            return (w,h);
        }
        throw Invalid();
    }

    public static unsafe (byte[] Rgba,int Width,int Height) Decode(byte[] encoded)
    {
        if(encoded==null || encoded.Length is <26 or >MaxBytes)throw Invalid();
        // Work with one immutable snapshot throughout validation and decoding.
        byte[] input=(byte[])encoded.Clone();
        var (width,height)=Dimensions(input);
        using var lib=new Library();
        var inspect=lib.Export<Inspect>("WebPGetInfo");
        var decode=lib.Export<Expand>("WebPDecodeRGBAInto");
        fixed(byte* src=input)
        {
            if(inspect((nint)src,(nuint)input.Length,out int w,out int h)==0 || w!=width || h!=height)throw Invalid();
            byte[] rgba=new byte[checked(w*h*4)];
            fixed(byte* dst=rgba)
            {
                if(decode((nint)src,(nuint)input.Length,(nint)dst,(nuint)rgba.Length,w*4)!=(nint)dst)throw Invalid();
            }
            return (rgba,w,h);
        }
    }

    // Header-only probes also succeed for truncated bitstreams. Validate a complete decode.
    public static bool Valid(byte[] data)
    {
        try { _=Decode(data);return true; }
        catch(Exception ex) when(ex is InvalidDataException or IOException or UnauthorizedAccessException or
            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or PlatformNotSupportedException)
        {return false;}
    }
}

