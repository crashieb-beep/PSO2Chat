using System.Buffers.Text;
using System.Security.Cryptography;
namespace SignalChat;

public sealed class SymbolArt {
    public string Name {get;set;}
    public string Key {get;}
    public byte[] Bytes {get;}
    public int Width {get;}
    public int Height {get;}
    public int Quality {get;}
    internal SymbolArt(byte[] bytes,int w,int h,int q=0){
        Bytes=bytes;Width=w;Height=h;Quality=q;
        Key=Convert.ToHexString(SHA256.HashData(bytes).AsSpan(0,8));
        Name="Picture "+Key[..6];
    }
}

public static class ArtCode {
    public const int MaxBytes=2700;
    public const int MaxCodeLength=3600;
    public static string Key(SymbolArt a)=>a.Key;
    public static string Encode(SymbolArt a)=>Base64Url.EncodeToString(a.Bytes);
    public static SymbolArt? Decode(string? text){
        if(text==null || text.Length is <24 or >MaxCodeLength || !text.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_'))return null;
        try{
            var bytes=Base64Url.DecodeFromChars(text);
            if(Base64Url.EncodeToString(bytes)!=text)return null;
            var pic=WebPicture.Decode(bytes);
            return new(bytes,pic.Width,pic.Height);
        }catch(Exception ex)when(ex is FormatException or InvalidDataException or ArgumentException or InvalidOperationException or IOException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or PlatformNotSupportedException or UnauthorizedAccessException){return null;}
    }
    public static SymbolArt Import(byte[] rgba,int width,int height){
        if(width<1 || height<1 || width>640 || height>640 || rgba.Length!=width*height*4)throw new InvalidDataException("Invalid image dimensions.");
        var longest=Math.Max(width,height);
        int side=Math.Min(longest,384);
        // Favor recognizable detail. Keep stepping down the resolution before allowing harsh compression.
        while(true){
            int w=Math.Max(1,(int)Math.Round((double)width*side/longest));
            int h=Math.Max(1,(int)Math.Round((double)height*side/longest));
            var pixels=Resize(rgba,width,height,w,h);
            var fit=WebPicture.Encode(pixels,w,h,67);
            if(fit.Length>0 && fit.Length<=MaxBytes){
                int q=67;
                foreach(int b in new[]{94,87,81,75,70}){
                    var better=WebPicture.Encode(pixels,w,h,b);
                    if(better.Length>0 && better.Length<=MaxBytes){fit=better;q=b;break;}
                }

                var decoded=WebPicture.Decode(fit);
                if(decoded.Width!=w||decoded.Height!=h)throw new InvalidDataException("Image verification failed.");
                return new(fit,w,h,q);
            }
            if(side<=64)break;
            side=Math.Max(64,(int)(side*.86f));
        }
        throw new InvalidDataException("Too detailed to share clearly. Try a tighter crop or simpler background.");
    }
    // Area sampling with premultiplied color keeps translucent edges free of dark halos.
    internal static byte[] Resize(byte[] source,int sw,int sh,int dw,int dh){
        if(sw==dw && sh==dh)return source;
        var target=new byte[dw*dh*4];
        double sx=(double)sw/dw,sy=(double)sh/dh;
        static byte Byte(double v)=>(byte)Math.Clamp((int)Math.Round(v),0,255);
        for(int y=0;y<dh;y++)for(int x=0;x<dw;x++){
            double l=x*sx,r=(x+1)*sx,t=y*sy,b=(y+1)*sy,red=0,green=0,blue=0,alpha=0;
            for(int j=(int)t;j<Math.Min(sh,b);j++){
                double vert=Math.Min(j+1,b)-Math.Max(j,t);
                for(int i=(int)l;i<Math.Min(sw,r);i++){
                    int k=(j*sw+i)*4;
                    double f=source[k+3]*vert*(Math.Min(i+1,r)-Math.Max(i,l));
                    red+=source[k]*f;green+=source[k+1]*f;blue+=source[k+2]*f;alpha+=f;
                }
            }
            int p=(y*dw+x)*4;
            if(alpha>0){target[p]=Byte(red/alpha);target[p+1]=Byte(green/alpha);target[p+2]=Byte(blue/alpha);}
            target[p+3]=Byte(alpha/(sx*sy));
        }
        return target;
    }
}
