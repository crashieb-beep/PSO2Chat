using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SignalChat;

// One very short voice, opened only while a notification is playing. Gain is
// applied to the generated PCM, never to the game session or the audio device.
internal sealed class PopupAudio : IDisposable {
    const int Rate=48000, IntervalMs=325;
    const uint Mapper=uint.MaxValue;
    const int Done=1;
    int disposed,playing;
    long next;

    public void Play(int kind,int volume=35){
        if((uint)kind>4 || volume<=0 || !OperatingSystem.IsWindows() ||
           Volatile.Read(ref disposed)!=0 || Environment.TickCount64<Interlocked.Read(ref next) ||
           Interlocked.CompareExchange(ref playing,1,0)!=0)return;
        long now=Environment.TickCount64;
        if(Volatile.Read(ref disposed)!=0 || now<Interlocked.Read(ref next)){
            Volatile.Write(ref playing,0);
            return;
        }
        Interlocked.Exchange(ref next,now+IntervalMs);
        _=Task.Run(async ()=>{
            try{
                if(Volatile.Read(ref disposed)==0 && Environment.TickCount64-now<IntervalMs)
                    await Output(Synthesize(kind,volume)).ConfigureAwait(false);
            }catch(Exception){
                // A missing or disconnected device must never interrupt chat.
            }finally{
                Volatile.Write(ref playing,0);
            }
        });
    }

    // Disposal requests cancellation. The sole worker owns and closes the
    // native stream, so teardown cannot race a write or block the UI thread.
    public void Dispose()=>Interlocked.Exchange(ref disposed,1);

    internal static short[] Synthesize(int kind,int volume){
        int ms=kind switch {0=>161,1=>214,2=>255,3=>231,4=>248,_=>0};
        if(ms==0 || volume<=0)return Array.Empty<short>();
        var samples=new short[ms*(Rate/1000)];
        double gain=short.MaxValue*(Math.Min(volume,100)/100.0);
        uint seed=0x9f27a251;
        double air=0;

        // Linear chirps use integrated frequency. Both ends of every note
        // have zero slope, including the very short attacks.
        static double Note(double t,double start,double length,double a,double b,double attack=6,double overtone=.10){
            double u=(t-start)/length;
            if(u<=0 || u>=1)return 0;
            double x=u*length;
            double phase=Math.Tau*(x*.001)*(a+(b-a)*.5*u);
            double rise=Math.Min(1,x/attack);
            double envelope=rise*rise*(3-2*rise)*(1-u)*(1-u)*(1+2*u);
            return envelope*(Math.Sin(phase)+overtone*Math.Sin(2*phase));
        }
        for(int i=0;i<samples.Length;i++){
            double t=i*1000.0/Rate;
            double y;
            switch(kind){
                case 0: // Two small rounded taps.
                    y=.34*Note(t,0,62,682,794)+.37*Note(t,74,87,953,1025);
                    break;
                case 1: // A brisk upward sweep with a bright answering chime.
                    y=.32*Note(t,0,153,382,1556,4,.20)+.15*Note(t,10,114,568,1730)
                      +.36*Note(t,86,128,1318,1323,5,.13);
                    break;
                case 2: // A lightly brushed attack and a soft, falling cloud.
                    seed=unchecked(seed*1664525u+1013904223u);
                    air=.90*air+.10*(seed/2147483648.0-1);
                    y=.30*Note(t,0,116,825,456,13,.025)+.22*Note(t,53,202,580,503,19,.015)
                      +.11*Note(t,72,183,1169,998,18,.018)
                      +.16*air*Math.Pow(Math.Sin(Math.PI*t/ms),2);
                    break;
                case 3: // Three clear, overlapping glass notes.
                    y=.28*Note(t,0,124,784,784)+.27*Note(t,44,132,988,990)
                      +.31*Note(t,89,142,1175,1173);
                    break;
                default: // Low entrance sweep and a sustained open fifth.
                    y=.29*Note(t,0,106,731,267,7,.19)+.30*Note(t,53,195,662,658,10)
                      +.23*Note(t,76,172,988,992,13,.07);
                    break;
            }
            samples[i]=(short)Math.Round(gain*Math.Clamp(y,-.88,.88));
        }
        return samples;
    }

    async Task Output(short[] samples){
        if(samples.Length==0 || Volatile.Read(ref disposed)!=0)return;
        var format=new Format { Tag=1, Channels=1, SampleRate=Rate, ByteRate=Rate*2, Align=2, Bits=16 };
        // CALLBACK_NULL avoids callbacks into an unloaded plugin. Polling and
        // cancelling affect only this handle, never any other audio source.
        if(waveOutOpen(out var device,Mapper,ref format,0,0,0)!=0)return;
        nint block=0;
        bool prepared=false,queued=false;
        uint headerSize=(uint)Marshal.SizeOf<Header>();
        try{
            if(Volatile.Read(ref disposed)!=0)return;
            int bytes=checked(samples.Length*2);
            block=Marshal.AllocHGlobal(checked((int)headerSize+bytes));
            var hdr=new Header{ Data=block+(int)headerSize, Length=(uint)bytes };
            Marshal.StructureToPtr(hdr,block,false);
            Marshal.Copy(samples,0,hdr.Data,samples.Length);
            if(waveOutPrepareHeader(device,block,headerSize)!=0)return;
            prepared=true;
            if(Volatile.Read(ref disposed)!=0 || waveOutWrite(device,block,headerSize)!=0)return;
            queued=true;
            int flags=Marshal.OffsetOf<Header>(nameof(Header.Flags)).ToInt32();
            long deadline=Environment.TickCount64+samples.Length/(Rate/1000)+600;
            while(Volatile.Read(ref disposed)==0 && Environment.TickCount64<deadline){
                if((Marshal.ReadInt32(block,flags)&Done)!=0){queued=false;break;}
                await Task.Delay(12).ConfigureAwait(false);
            }
        }finally{
            if(queued)waveOutReset(device);
            if(prepared){
                prepared=waveOutUnprepareHeader(device,block,headerSize)!=0;
                for(int retry=0;prepared && retry<4;retry++){
                    await Task.Delay(12).ConfigureAwait(false);
                    prepared=waveOutUnprepareHeader(device,block,headerSize)!=0;
                }
            }
            uint closed=waveOutClose(device);
            // Never free memory still owned by a broken audio driver. Disable
            // further attempts on this instance in this exceptional case.
            if(prepared && closed!=0)Dispose();
            else if(block!=0)Marshal.FreeHGlobal(block);
        }
    }

    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format {
        public ushort Tag,Channels;
        public uint SampleRate,ByteRate;
        public ushort Align,Bits,Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public nint Data;
        public uint Length,Recorded;
        public nuint User;
        public uint Flags,Loops;
        public nint Next;
        public nuint Reserved;
    }

    const string Library="winmm.dll";
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutOpen(out nint device,uint id,ref Format format,nuint callback,nuint instance,uint flags);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutPrepareHeader(nint device,nint header,uint size);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutWrite(nint device,nint header,uint size);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutUnprepareHeader(nint device,nint header,uint size);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutReset(nint device);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint waveOutClose(nint device);
}
