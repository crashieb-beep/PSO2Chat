using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SignalChat;

[Flags]
internal enum ChatClips { Normal=1, Toge=2, Moya=4, All=Normal|Toge|Moya }

// A message belongs to the uninterrupted foreground session it arrived in.
// Zero means silent. No game objects or Dalamud services cross to the audio worker.
internal sealed class AudioFocus(Func<nint,bool> isForeground) {
    readonly object gate=new();
    nint window;
    long generation;
    bool active;

    public long Update(nint gameWindow){
        lock(gate){
            if(gameWindow!=window){window=gameWindow;active=false;}
            return Sample();
        }
    }
    public long Capture(){lock(gate)return Sample();}
    public bool Allows(long session)=>session!=0 && session==Capture();

    long Sample(){
        bool focused=false;
        try{focused=window!=0 && isForeground(window);}
        catch(Exception){ /* An unavailable window is always silent. */ }
        if(focused && !active)generation++;
        active=focused;
        return active?generation:0;
    }
}

// Use one voice for all notifications. A single worker owns the native handle
// until playback ends or the next eligible sound replaces the current one.
internal sealed class PopupAudio : IDisposable {
    const int Rate=48000, IntervalMs=325;
    const uint Mapper=uint.MaxValue;
    const int Done=1;
    sealed record Request(int Kind,int Volume,long Started,long Session);
    readonly AudioFocus focus=new(window=>OperatingSystem.IsWindows() &&
        GetForegroundWindow()==window && !IsIconic(window));

    [DllImport("user32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern nint GetForegroundWindow();
    [DllImport("user32.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool IsIconic(nint window);

    public long Capture()=>focus.Capture();
    public void UpdateWindow(nint window){
        if(focus.Update(window)==0 && current!=null)Stop();
    }
    bool CanContinue(Request request)=>ReferenceEquals(current,request) && focus.Allows(request.Session);
    readonly object gate=new();
    volatile Request? current;
    bool disposed,playing;
    long next,rateSession;

    internal static bool Enabled(int kind,ChatClips clips)=>kind switch {
        0=>(clips&ChatClips.Normal)!=0,
        1=>(clips&ChatClips.Toge)!=0,
        2=>(clips&ChatClips.Moya)!=0,
        3 or 4=>true,
        _=>false
    };

    public void Play(int kind,int volume=35,bool preview=false,long? received=null){
        if((uint)kind>4 || volume<=0 || !OperatingSystem.IsWindows())return;
        lock(gate){
            long now=Environment.TickCount64;
            var session=focus.Capture();
            if(disposed || session==0 || (received.HasValue && received.Value!=session) ||
               (!preview && rateSession==session && now<next))return;
            rateSession=session;
            next=now+IntervalMs;
            current=new(kind,volume,now,session);
            if(playing)return;
            playing=true;
            _=Task.Run(Run);
        }
    }

    async Task Run(){
        while(true){
            Request request;
            lock(gate){
                if(current is not {} item){playing=false;return;}
                request=item;
            }
            try{
                if(CanContinue(request) && Environment.TickCount64-request.Started<IntervalMs)
                    await Output(Samples(request.Kind,request.Volume),request).ConfigureAwait(false);
            }catch(Exception){
                // A missing or disconnected device must never interrupt chat.
            }finally{
                lock(gate){
                    if(ReferenceEquals(current,request))current=null;
                }
            }
        }
    }

    public void Stop(int kind=-1){
        lock(gate){
            if(kind<0 || current?.Kind==kind){current=null;next=0;}
        }
    }

    public void Dispose(){
        lock(gate){disposed=true;current=null;}
    }

    static readonly Lazy<short[]>[] Clips=[
        new(()=>ReadWave("normal")),new(()=>ReadWave("toge")),new(()=>ReadWave("moya"))
    ];

    // The three bundled WAVs are canonical 48 kHz signed mono PCM with a
    // 44-byte header. No external files, MP3 decoder or device gain changes.
    static short[] ReadWave(string name){
        using var stream=typeof(PopupAudio).Assembly.GetManifestResourceStream($"SignalChat.Audio.{name}.wav")
            ?? throw new InvalidDataException(name);
        using var r=new BinaryReader(stream);
        if(r.ReadUInt32()!=0x46464952 || r.ReadUInt32()!=stream.Length-8 ||
           r.ReadUInt32()!=0x45564157 || r.ReadUInt32()!=0x20746d66 || r.ReadUInt32()!=16 ||
           r.ReadUInt16()!=1 || r.ReadUInt16()!=1 || r.ReadUInt32()!=Rate ||
           r.ReadUInt32()!=Rate*2 || r.ReadUInt16()!=2 || r.ReadUInt16()!=16 ||
           r.ReadUInt32()!=0x61746164)throw new InvalidDataException(name);
        int bytes=r.ReadInt32();
        if(bytes<=0 || bytes>Rate*4 || (bytes&1)!=0 || bytes!=stream.Length-44)
            throw new InvalidDataException(name);
        var pcm=new short[bytes/2];
        stream.ReadExactly(MemoryMarshal.AsBytes(pcm.AsSpan()));
        return pcm;
    }

    internal static short[] Samples(int kind,int volume){
        if(volume<=0 || (uint)kind>4)return [];
        volume=Math.Min(100,volume);
        if(kind<Clips.Length){
            var clip=Clips[kind].Value;
            var scaled=new short[clip.Length];
            for(int i=0;i<clip.Length;i++)scaled[i]=(short)(clip[i]*volume/100);
            return scaled;
        }
        int ms=kind==3?231:248;
        var samples=new short[ms*(Rate/1000)];
        double gain=short.MaxValue*(volume/100.0);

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

    async Task Output(short[] samples,Request request){
        if(samples.Length==0 || !CanContinue(request))return;
        var format=new Format { Tag=1, Channels=1, SampleRate=Rate, ByteRate=Rate*2, Align=2, Bits=16 };
        // CALLBACK_NULL avoids callbacks into an unloaded plugin. Polling and
        // cancelling affect only this handle, never any other audio source.
        if(waveOutOpen(out var device,Mapper,ref format,0,0,0)!=0)return;
        nint block=0;
        bool prepared=false,queued=false;
        uint headerSize=(uint)Marshal.SizeOf<Header>();
        try{
            if(!CanContinue(request))return;
            int bytes=checked(samples.Length*2);
            block=Marshal.AllocHGlobal(checked((int)headerSize+bytes));
            var hdr=new Header{ Data=block+(int)headerSize, Length=(uint)bytes };
            Marshal.StructureToPtr(hdr,block,false);
            Marshal.Copy(samples,0,hdr.Data,samples.Length);
            if(waveOutPrepareHeader(device,block,headerSize)!=0)return;
            prepared=true;
            if(!CanContinue(request) || waveOutWrite(device,block,headerSize)!=0)return;
            queued=true;
            int flags=Marshal.OffsetOf<Header>(nameof(Header.Flags)).ToInt32();
            long deadline=Environment.TickCount64+samples.Length/(Rate/1000)+600;
            // Keep checking even when the game stops drawing in the background.
            // Losing focus exits through waveOutReset on this handle only.
            while(CanContinue(request) && Environment.TickCount64<deadline){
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
