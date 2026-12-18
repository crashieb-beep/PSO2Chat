using SignalChat;

internal static class PopupChecks {
    static void FocusChecks(){
        // Synthetic window handles only. No OS focus changes or audio devices.
        nint front=42;
        bool minimized=false,unavailable=false;
        var game=new AudioFocus(h=>unavailable?throw new InvalidOperationException():h==front && !minimized);
        if(game.Capture()!=0 || game.Allows(0))throw new Exception("Missing game window");
        long live=game.Update(42);
        if(live==0 || !game.Allows(live) || game.Update(42)!=live)throw new Exception("Stable focus");
        front=76;
        if(game.Allows(live) || game.Capture()!=0)throw new Exception("Interrupt playback between frames");
        long background=game.Capture();
        front=42;
        long resumed=game.Capture();
        if(game.Allows(live) || game.Allows(background) || !game.Allows(resumed))
            throw new Exception("Delayed speech replayed after switching back");
        minimized=true;
        if(game.Update(42)!=0 || game.Allows(resumed))throw new Exception("Minimized");
        minimized=false;
        long restored=game.Update(42);
        front=43;
        if(game.Update(43)==0 || game.Allows(restored))throw new Exception("Window replacement");
        long active=game.Capture();
        unavailable=true;
        if(game.Allows(active))throw new Exception("Focus probe failure");
        unavailable=false;
        if(game.Allows(active) || game.Update(0)!=0)throw new Exception("Window loss");
        front=0;
        if(game.Update(42)!=0)throw new Exception("Desktop has no foreground window");
        Console.WriteLine("Focus, interruption, background silence, stale speech, minimization, window recreation and unavailable focus passed.");
    }
    public static void Run(){
        FocusChecks();
        string[] lines=["Hello","/toge Hello","/moya Hello"];
        string[] native=["Hello","[toge] Hello","[moya] Hello"];
        int[] lengths=[12480,74208,45360];
        ChatClips[] flags=[ChatClips.Normal,ChatClips.Toge,ChatClips.Moya];
        for(int mask=0;mask<=7;mask++){
            for(int style=0;style<lines.Length;style++){
                int kind=(int)BalloonText.Parse(lines[style]).Style;
                if(BalloonText.Parse(native[style])!=BalloonText.Parse(lines[style]) ||
                   kind!=style || PopupAudio.Enabled(kind,(ChatClips)mask)!=(((ChatClips)mask&flags[style])!=0))
                    throw new Exception("Incorrect sound switch routing");
            }
            if(!PopupAudio.Enabled(3,(ChatClips)mask) || !PopupAudio.Enabled(4,(ChatClips)mask))
                throw new Exception("Picture and cut-in sounds must be independent");
        }
        for(int i=0;i<5;i++){
            var full=PopupAudio.Samples(i,100);
            var quiet=PopupAudio.Samples(i,35);
            if(full.Length==0 || quiet.Length!=full.Length || PopupAudio.Samples(i,0).Length!=0 ||
               !full.SequenceEqual(PopupAudio.Samples(i,101)) || full.All(s=>s==0))
                throw new Exception("Sound settings or cached data changed");
            if(i>=3)continue;
            if(full.Length!=lengths[i] || full[0]!=0 || full[^1]!=0 ||
               Array.FindIndex(full,v=>Math.Abs((int)v)>=256) is <0 or >2400 ||
               Array.FindLastIndex(full,v=>Math.Abs((int)v)>=32)<full.Length-4800)
                throw new Exception("Check clip assignment, duration, onset or trailing silence");
            for(int j=0;j<full.Length;j++){
                if(Math.Abs((int)full[j])>=short.MaxValue || quiet[j]!=full[j]*35/100)
                    throw new Exception("Distortion or incorrect volume scaling");
            }
        }
        if(PopupAudio.Samples(-1,35).Length!=0 || PopupAudio.Samples(5,35).Length!=0)
            throw new Exception("Unexpected sound kind");
        Console.WriteLine("Three bundled clips, all eight switch combinations, timing, volume, mute and independent art and portrait sounds passed.");
    }
}
