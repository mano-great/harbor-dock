using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class Shell {
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int left,top,right,bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int x,y; }
    [StructLayout(LayoutKind.Sequential)] struct Bar { public int size; public IntPtr window; public uint callback,edge; public Rect bounds; public IntPtr param; }
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message,ref Bar data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string title);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr handle,int command);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint kind);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint type; public InputData data; }
    [StructLayout(LayoutKind.Explicit)] struct InputData {
        [FieldOffset(0)] public KeyboardInput keyboard;
        [FieldOffset(0)] public MouseInput mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct KeyboardInput {
        public ushort key,scan;
        public uint flags,time;
        public UIntPtr extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput {
        public int x,y;
        public uint data,flags,time;
        public UIntPtr extra;
    }
    internal static void MakeToolWindow(IntPtr window,bool nonActivating) {
        const int ExStyle=-20, NoActivate=0x08000000, ToolWindow=0x80, AppWindow=0x40000;
        int style=(GetWindowLong(window,ExStyle)&~AppWindow)|ToolWindow;
        SetWindowLong(window,ExStyle,nonActivating?style|NoActivate:style);
    }
    internal static void KeepAboveDesktop(IntPtr window) {
        if(IsIconic(window))ShowWindow(window,4);
        const uint NoSize=1, NoMove=2, NoActivate=16, NoOwnerZOrder=0x200;
        SetWindowPos(window,new IntPtr(-1),0,0,0,0,NoSize|NoMove|NoActivate|NoOwnerZOrder);
    }
    internal static void OpenDesktops(bool create) {
        const ushort ControlKey=0x11, TabKey=0x09, DKey=0x44;
        if(create) SendWindowsShortcut(ControlKey,DKey);
        else SendWindowsShortcut(TabKey);
    }
    internal static void OpenQuickSettings() {
        const ushort AKey=0x41;
        SendWindowsShortcut(AKey);
    }
    internal static void FocusNotificationArea() { SendWindowsShortcut(0x42); }
    internal static void ShowDesktop() { SendWindowsShortcut(0x44); }
    internal static void ActivateTrayButton() { SendKeys(0x20); }
    static void SendWindowsShortcut(params ushort[] chord) {
        const ushort WindowsKey=0x5b;
        var keys=new ushort[chord.Length+1];
        keys[0]=WindowsKey;
        Array.Copy(chord,0,keys,1,chord.Length);
        SendKeys(keys);
    }
    static void SendKeys(params ushort[] keys) {
        const ushort WindowsKey=0x5b;
        var inputs=new Input[keys.Length*2];
        for(int i=0;i<keys.Length;i++){
            uint flags=keys[i]==WindowsKey?1u:0u;
            inputs[i]=new Input {type=1,data=new InputData {keyboard=new KeyboardInput {key=keys[i],flags=flags}}};
            inputs[inputs.Length-1-i]=new Input {type=1,data=new InputData {keyboard=new KeyboardInput {key=keys[i],flags=flags|2u}}};
        }
        SendInput((uint)inputs.Length,inputs,Marshal.SizeOf(typeof(Input)));
    }
    static bool HasWindowFrame(IntPtr window) {
        const int WindowStyle=-16, Caption=0x00c00000, SizingFrame=0x00040000;
        return (GetWindowLong(window,WindowStyle)&(Caption|SizingFrame))!=0;
    }
    internal sealed class ForegroundScreen {
        IntPtr previousWindow;
        bool wallpaper;
        long wallpaperCheck;
        internal bool OnDesktop { get; private set; }

        internal bool Fullscreen(System.Drawing.Rectangle monitor,long now) {
            IntPtr front=GetForegroundWindow();
            IntPtr root=GetAncestor(front,2);
            if(root!=IntPtr.Zero)front=root;
            OnDesktop=front==IntPtr.Zero || !IsWindowVisible(front) || IsIconic(front) || IsDesktopLayer(front);
            if(OnDesktop || HasWindowFrame(front))return false;
            int cloaked;
            if(DwmGetWindowAttribute(front,14,out cloaked,sizeof(int))==0 && cloaked!=0)return false;
            Rect rect;
            // Some fullscreen browsers retain their maximized flag. Check their frame and bounds.
            if(!GetWindowRect(front,out rect) || rect.left>monitor.Left || rect.top>monitor.Top
                || rect.right<monitor.Right || rect.bottom<monitor.Bottom)return false;
            if(front!=previousWindow || now>=wallpaperCheck){
                previousWindow=front;
                wallpaperCheck=now+1500;
                wallpaper=IsWallpaperPlayer(front);
            }
            OnDesktop=wallpaper;
            return !wallpaper;
        }

        static bool IsDesktopLayer(IntPtr window){
            if(window==GetShellWindow())return true;
            var name=new StringBuilder(80);
            GetClassName(window,name,name.Capacity);
            string type=name.ToString();
            return type=="Progman" || type=="WorkerW" || type=="SHELLDLL_DefView";
        }

        static bool IsWallpaperPlayer(IntPtr window){
            int pid;
            GetWindowThreadProcessId(window,out pid);
            return IsWallpaperProcess(pid);
        }
        internal static bool IsWallpaperProcess(int pid){
            if(pid<=0)return false;
            try{
                using(var process=Process.GetProcessById(pid)){
                    string name=process.ProcessName;
                    if(name.Equals("Lively",StringComparison.OrdinalIgnoreCase)
                        || name.Equals("LivelyWPF",StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("Lively.Player",StringComparison.OrdinalIgnoreCase)
                        || name.Equals("LivelyCefSharp",StringComparison.OrdinalIgnoreCase))return true;
                    if(!name.Equals("mpv",StringComparison.OrdinalIgnoreCase)
                        && !name.Equals("vlc",StringComparison.OrdinalIgnoreCase))return false;
                    string path=process.MainModule.FileName;
                    return path.IndexOf(@"\Plugins\",StringComparison.OrdinalIgnoreCase)>=0
                        && (path.IndexOf(@"\12030rocksdanister.LivelyWallpaper_",StringComparison.OrdinalIgnoreCase)>=0
                        || path.IndexOf(@"\Lively Wallpaper\",StringComparison.OrdinalIgnoreCase)>=0);
                }
            }catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
             catch(System.ComponentModel.Win32Exception){return false;}
        }
    }
    internal static IntPtr DesktopList() {
        IntPtr owner=FindWindow("Progman",null), worker=IntPtr.Zero;
        for (;;) {
            var view=FindWindowEx(owner,IntPtr.Zero,"SHELLDLL_DefView",null);
            if(view!=IntPtr.Zero) return FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
            worker=FindWindowEx(IntPtr.Zero,worker,"WorkerW",null);
            if(worker==IntPtr.Zero) return IntPtr.Zero;
            owner=worker;
        }
    }
    internal static uint BarState(bool set,uint value) {
        var b=new Bar(); b.size=Marshal.SizeOf(b); b.window=FindWindow("Shell_TrayWnd",null); b.param=(IntPtr)value;
        return (uint)SHAppBarMessage(set?10u:4u,ref b).ToUInt64();
    }
    internal static void Restore(bool icons,bool autoHideChanged,bool showBar) {
        if(showBar)ShowWindow(FindWindow("Shell_TrayWnd",null),4);
        if (icons) ShowWindow(DesktopList(),5);
        if (autoHideChanged) BarState(true,BarState(false,0)&~1u);
    }
}

[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class DeviceEnumerator {}
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevices {
    void Enum(int flow,uint state,out IntPtr items);
    void GetDefault(int flow,int role,out IDevice device);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevice { void Activate(ref Guid id,uint context,IntPtr activation,[MarshalAs(UnmanagedType.IUnknown)] out object endpoint); void OpenPropertyStore(uint mode,out IntPtr store); void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }

[ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient {
    void Initialize(int mode,uint flags,long duration,long period,IntPtr format,IntPtr session);
    void GetBufferSize(out uint size);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint padding);
    [PreserveSig] int IsFormatSupported(int mode,IntPtr format,out IntPtr closest);
    void GetMixFormat(out IntPtr format);
    void GetDevicePeriod(out long normal,out long minimum);
    void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr handle);
    void GetService(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)] out object result);
}
[ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICapture {
    void GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong position,out ulong time);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

internal sealed class Spectrum {
    internal const int Size=2048;
    readonly double[] left=new double[Size],right=new double[Size],real=new double[Size],imag=new double[Size],window=new double[Size],power=new double[Size/2];
    int cursor;
    internal Spectrum(){for(int i=0;i<Size;i++)window[i]=.5-.5*Math.Cos(2*Math.PI*i/Size);}
    internal void Push(double l,double r){left[cursor]=l;right[cursor]=r;cursor=(cursor+1)%Size;}
    internal void Measure(int rate,double[] levels,double[] musicBands=null) {
        // Pack the stereo channels into one complex FFT. Combining mirrored bin powers
        // preserves energy even when the left and right channels have opposite phase.
        for(int i=0;i<Size;i++){int k=(cursor+i)%Size;real[i]=left[k]*window[i];imag[i]=right[k]*window[i];}
        for(int i=1,j=0;i<Size;i++){
            int bit=Size>>1;while((j&bit)!=0){j^=bit;bit>>=1;}j^=bit;
            if(i<j){double t=real[i];real[i]=real[j];real[j]=t;t=imag[i];imag[i]=imag[j];imag[j]=t;}
        }
        for(int span=2;span<=Size;span*=2){
            double angle=-2*Math.PI/span,cr=Math.Cos(angle),ci=Math.Sin(angle);
            for(int start=0;start<Size;start+=span){
                double wr=1,wi=0;
                for(int j=start;j<start+span/2;j++){
                    int k=j+span/2;double r=real[k]*wr-imag[k]*wi,v=real[k]*wi+imag[k]*wr;
                    real[k]=real[j]-r;imag[k]=imag[j]-v;real[j]+=r;imag[j]+=v;
                    double next=wr*cr-wi*ci;wi=wr*ci+wi*cr;wr=next;
                }
            }
        }
        for(int k=1;k<power.Length;k++){int m=Size-k;power[k]=(real[k]*real[k]+imag[k]*imag[k]+real[m]*real[m]+imag[m]*imag[m])/(Size*(double)Size);}
        ReadBands(rate,levels);
        if(musicBands!=null)ReadBands(rate,musicBands);
    }
    void ReadBands(int rate,double[] levels){
        double high=Math.Min(16000,rate*.48);
        int first=Math.Max(1,(int)Math.Ceiling(40.0*Size/rate));
        for(int i=0;i<levels.Length;i++){
            int end=Math.Min(power.Length,(int)Math.Ceiling(40*Math.Pow(high/40,(i+1.0)/levels.Length)*Size/rate));
            double energy=0;for(int k=first;k<end;k++)energy+=power[k];
            double db=10*Math.Log10(Math.Max(1e-12,energy));
            levels[i]=Math.Min(1,Math.Max(0,(db+72)/60));first=end;
        }
    }
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionManager {
    void GetAudioSessionControl(IntPtr id,uint flags,out IntPtr control);
    void GetSimpleAudioVolume(IntPtr id,uint flags,out IntPtr volume);
    void GetSessionEnumerator(out ISessionList sessions);
}
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionList {
    void GetCount(out int count);
    void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)]out object control);
}
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionIdentity {
    void GetState(out int state);
    void GetDisplayName(out IntPtr value); void SetDisplayName(IntPtr value,IntPtr context);
    void GetIconPath(out IntPtr value); void SetIconPath(IntPtr value,IntPtr context);
    void GetGroupingParam(out Guid value); void SetGroupingParam(ref Guid value,IntPtr context);
    void RegisterAudioSessionNotification(IntPtr listener); void UnregisterAudioSessionNotification(IntPtr listener);
    void GetSessionIdentifier(out IntPtr value); void GetSessionInstanceIdentifier(out IntPtr value);
    void GetProcessId(out int pid);
}
[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISessionPeak { void GetPeakValue(out float peak); }

internal sealed class WallpaperMeters : IDisposable {
    readonly System.Collections.Generic.List<ISessionPeak> meters=new System.Collections.Generic.List<ISessionPeak>();
    long nextSample, audibleUntil;

    internal void Refresh(IDevice device){
        ClearMeters();
        object manager=null;
        ISessionList sessions=null;
        try{
            Guid iid=typeof(ISessionManager).GUID;
            device.Activate(ref iid,23,IntPtr.Zero,out manager);
            ((ISessionManager)manager).GetSessionEnumerator(out sessions);
            int count;sessions.GetCount(out count);
            for(int i=0;i<count;i++){
                object control=null;
                try{
                    sessions.GetSession(i,out control);
                    var identity=control as ISessionIdentity;
                    int pid;
                    if(identity==null)continue;
                    identity.GetProcessId(out pid);
                    var meter=control as ISessionPeak;
                    if(meter!=null && Shell.ForegroundScreen.IsWallpaperProcess(pid)){
                        meters.Add(meter);
                        control=null; // Keep this reference until the next enumeration.
                    }
                }catch(COMException){}finally{if(control!=null)Marshal.ReleaseComObject(control);}
            }
        }catch(COMException){}finally{
            if(sessions!=null)Marshal.ReleaseComObject(sessions);
            if(manager!=null)Marshal.ReleaseComObject(manager);
        }
    }
    internal bool Audible(long now){
        if(now>=nextSample){
            nextSample=now+90;
            foreach(var meter in meters){
                try{float peak;meter.GetPeakValue(out peak);if(peak>.0001f){audibleUntil=now+1000;break;}}
                catch(COMException){}
            }
        }
        return now<audibleUntil;
    }
    void ClearMeters(){foreach(var meter in meters)Marshal.ReleaseComObject(meter);meters.Clear();}
    public void Dispose(){ClearMeters();audibleUntil=0;}
}

internal sealed class Playback : IDisposable {
    readonly WallpaperMeters wallpaper=new WallpaperMeters();
    internal bool WallpaperAudible(long now){return wallpaper.Audible(now);}
    readonly KeyboardPalette palette=new KeyboardPalette();
    readonly double[] musicBands=new double[RhythmGate.Bands];
    double[] colorSamples=new double[0];
    internal System.Drawing.Color Tint {get;private set;}
    IAudioClient client; ICapture capture; Spectrum spectrum=new Spectrum();
    string endpoint; long nextCheck,lastPacket; int rate,channels,block,bits; bool floating;
    byte[] bytes=new byte[0]; double[] levels=new double[0];
    internal bool Connected {get{return capture!=null;}}
    static void Release(object obj){if(obj!=null) Marshal.ReleaseComObject(obj);}
    public void Dispose(){wallpaper.Dispose();Release(capture);capture=null;Release(client);client=null;endpoint=null;}
    void Connect(){
        IDevices devices=null;IDevice device=null;IntPtr format=IntPtr.Zero;
        try{
            devices=(IDevices)new DeviceEnumerator();devices.GetDefault(0,0,out device);
            string id;device.GetId(out id);if(id==endpoint && Connected){wallpaper.Refresh(device);return;}
            Dispose();var iid=typeof(IAudioClient).GUID;object obj;device.Activate(ref iid,23,IntPtr.Zero,out obj);client=(IAudioClient)obj;
            client.GetMixFormat(out format);int tag=(ushort)Marshal.ReadInt16(format);channels=Marshal.ReadInt16(format,2);rate=Marshal.ReadInt32(format,4);
            block=Marshal.ReadInt16(format,12);bits=Marshal.ReadInt16(format,14);
            if(tag==65534)tag=Marshal.ReadInt32(format,24);
            floating=tag==3;
            if(!(floating && bits==32) && !(tag==1 && (bits==16 || bits==24 || bits==32)))throw new NotSupportedException();
            client.Initialize(0,0x20000,2000000,0,format,IntPtr.Zero);
            iid=typeof(ICapture).GUID;client.GetService(ref iid,out obj);capture=(ICapture)obj;
            spectrum=new Spectrum();Array.Clear(levels,0,levels.Length);client.Start();endpoint=id;
            wallpaper.Refresh(device);
        }finally{if(format!=IntPtr.Zero)Marshal.FreeCoTaskMem(format);Release(device);Release(devices);}
    }
    double Decode(int p){
        if(floating)return BitConverter.ToSingle(bytes,p);
        if(bits==16)return BitConverter.ToInt16(bytes,p)/32768.0;
        if(bits==24)return ((bytes[p]<<8)|(bytes[p+1]<<16)|(bytes[p+2]<<24))/2147483648.0;
        return BitConverter.ToInt32(bytes,p)/2147483648.0;
    }
    internal double[] Read(long now,int count,RhythmGate rhythm=null){
        if(levels.Length!=count)levels=new double[count];
        bool sampleRhythm=rhythm!=null && rhythm.Due(now);
        bool fresh=false;
        try{
            if(now>=nextCheck){nextCheck=now+3000;Connect();}
            if(capture!=null){
                uint available;capture.GetNextPacketSize(out available);fresh=available>0;
                while(available>0){
                    IntPtr data;uint frames,flags;ulong pos,time;capture.GetBuffer(out data,out frames,out flags,out pos,out time);
                    try{
                        bool silent=(flags&2)!=0;int length=checked((int)frames*block);
                        if(!silent){if(bytes.Length<length)bytes=new byte[length];Marshal.Copy(data,bytes,0,length);}
                        if(palette.Due(now)){
                            int sampleCount=Math.Min((int)frames,Math.Max(1,rate/1000));
                            if(colorSamples.Length<sampleCount)colorSamples=new double[sampleCount];
                            for(int i=0;i<sampleCount;i++)colorSamples[i]=silent?0:Decode(i*block);
                            palette.Update(now,colorSamples,sampleCount);Tint=palette.Tint;
                        }
                        for(int p=0;p<length;p+=block){
                            double l=silent?0:Decode(p),r=channels==1?l:silent?0:Decode(p+bits/8);spectrum.Push(l,r);
                        }
                    }finally{capture.ReleaseBuffer(frames);}
                    capture.GetNextPacketSize(out available);
                }
                if(fresh){lastPacket=now;spectrum.Measure(rate,levels,sampleRhythm?musicBands:null);}
            }
        }catch(COMException){Dispose();}catch(NotSupportedException){Dispose();}
        if(!Connected || now-lastPacket>35){Array.Clear(levels,0,count);Tint=System.Drawing.Color.Transparent;}
        // Loopback packets can arrive just after a poll. Wait for the next one
        // before adding silence, so normal packet jitter cannot invent beats.
        if(sampleRhythm && (fresh || !Connected || now-lastPacket>35))
            rhythm.Observe(now,fresh && Connected?musicBands:null);
        return levels;
    }
}
internal sealed class IconMotion {
    internal double LaunchTime=double.NegativeInfinity;
    readonly double travel, release;
    double position, baseline;
    internal IconMotion(string path) {
        uint hash=2166136261;
        foreach(char c in path)hash=unchecked((hash^c)*16777619);
        var variation=new Random(unchecked((int)hash));
        travel=34+variation.NextDouble()*9;
        release=19+variation.NextDouble()*7;
    }
    internal double Advance(double level,double dt,bool paused) {
        if(paused)level=0;
        // The recent average separates a fresh attack from a sustained note.
        double attack=Math.Max(0,level-baseline);
        baseline+=(level-baseline)*(1-Math.Exp(-12*dt));
        double drive=Math.Min(1,.46*level*level+1.8*attack);
        double target=travel*drive;
        double rate=target>position?100:release;
        position+=(target-position)*(1-Math.Exp(-rate*dt));
        return position;
    }
}

internal sealed class AudioFeed : IDisposable {
    readonly System.Threading.ManualResetEvent stop=new System.Threading.ManualResetEvent(false);
    readonly object sync=new object();
    System.Threading.Thread worker;
    double[] latest=new double[0];
    internal volatile int TintArgb;
    internal volatile bool HasRhythm;
    internal volatile bool WallpaperAudible;
    volatile int count;
    internal int Count {
        set {
            count=value;
            if(worker!=null)return;
            worker=new System.Threading.Thread(Run){IsBackground=true,Name="Dock spectrum"};
            worker.SetApartmentState(System.Threading.ApartmentState.MTA);
            worker.Start();
        }
    }
    void Run(){
        var clock=Stopwatch.StartNew();
        var rhythm=new RhythmGate();
        using(var audio=new Playback()){
            do{
                long now=clock.ElapsedMilliseconds;
                var bands=audio.Read(now,count,rhythm);
                HasRhythm=rhythm.Detected(now);
                WallpaperAudible=audio.WallpaperAudible(now);
                TintArgb=audio.Tint.ToArgb();
                lock(sync){
                    if(latest.Length!=bands.Length)latest=new double[bands.Length];
                    Array.Copy(bands,latest,bands.Length);
                }
            }while(!stop.WaitOne(8));
        }
    }
    internal double ReadFrame(ref double[] bands,bool includeBands){
        lock(sync){
            if(includeBands){
                if(bands.Length!=latest.Length)bands=new double[latest.Length];
                Array.Copy(latest,bands,latest.Length);
            }
            // The lowest 22 percent of the logarithmic bands span roughly 40-150 Hz.
            int count=(int)Math.Ceiling(latest.Length*.22);
            double peak=0;
            for(int i=0;i<count;i++)peak=Math.Max(peak,latest[i]);
            return peak;
        }
    }
    public void Dispose(){stop.Set();if(worker!=null)worker.Join();stop.Dispose();}
}



internal static class TaskbarPins {
    [DllImport("shell32.dll")] static extern int SHGetNameFromIDList(IntPtr item,uint kind,out IntPtr name);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] internal static extern int SHParseDisplayName(string name,IntPtr context,out IntPtr item,uint flags,IntPtr attrs);
    internal static bool Virtual(string path){return path.StartsWith("::",StringComparison.Ordinal);}
    static string Name(IntPtr item,uint kind){
        IntPtr ptr;
        if(SHGetNameFromIDList(item,kind,out ptr)!=0 || ptr==IntPtr.Zero)return null;
        try{return Marshal.PtrToStringUni(ptr);}finally{Marshal.FreeCoTaskMem(ptr);}
    }
    internal static void Read(System.Collections.Generic.Dictionary<string,string> entries){
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband")){
            byte[] data=key==null?null:key.GetValue("Favorites") as byte[];
            if(data==null)return;
            for(int i=0;i+5<=data.Length;){
                int size=BitConverter.ToInt32(data,i+1);i+=5;
                if(size<2 || size>data.Length-i)return;
                int end=i+size, cursor=i;
                while(cursor+2<=end){
                    int bytes=BitConverter.ToUInt16(data,cursor);
                    if(bytes==0)break;
                    if(bytes<2 || bytes>end-cursor)return;
                    cursor+=bytes;
                }
                if(cursor+2<=end){
                    IntPtr item=Marshal.AllocCoTaskMem(size);
                    try {
                        Marshal.Copy(data,i,item,size);
                        string path=Name(item,0x80028000);
                        if(!string.IsNullOrEmpty(path) && !System.IO.Path.IsPathRooted(path) && !Virtual(path))
                            path="::{4234D49B-0245-4DF3-B780-3893943456E1}\\"+path;
                        if(!string.IsNullOrEmpty(path) && (Virtual(path)||System.IO.File.Exists(path)))
                            entries[path]=Name(item,0)??path;
                    }finally{Marshal.FreeCoTaskMem(item);}
                }
                i=end;
            }
        }
    }
}

// Mirrors the single-zone Audio Spectrum and Audio Pulse paths in the project's
// G-Helper AudioVisualizer.AudioLevels and USB.Aura.OnAudioSpectrum.
internal sealed class KeyboardPalette {
    readonly System.Collections.Generic.Queue<double> peaks=new System.Collections.Generic.Queue<double>();
    long nextFrame,nextConfig;
    double envelope,hue,decay=.7;
    int baseRgb=-1,mode=26;
    internal System.Drawing.Color Tint;
    static int Setting(string json,string name,int fallback){
        var match=System.Text.RegularExpressions.Regex.Match(json,"\u0022"+name+"\u0022\\s*:\\s*(-?\\d+)");
        int value;return match.Success && int.TryParse(match.Groups[1].Value,out value)?value:fallback;
    }
    internal bool Due(long now){return now>=nextFrame;}
    internal void Update(long now,double[] samples,int count){
        nextFrame=now+50;
        if(now>=nextConfig){
            nextConfig=now+3000;
            try{
                string path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"GHelper","config.json");
                string json=System.IO.File.ReadAllText(path);
                baseRgb=Setting(json,"aura_color",-1);mode=Setting(json,"aura_mode",26);
                decay=Math.Max(0,Math.Min(1,Setting(json,"audio_decay",70)/100.0));
            }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
        }
        int size=1;while(size<count)size*=2;
        double peak=0,strongest=-1;int dominant=1;
        for(int k=0;k<8;k++){
            double re=0,im=0;
            for(int i=0;i<count;i++){
                double a=2*Math.PI*k*i/size;
                re+=samples[i]*Math.Cos(a);im+=samples[i]*Math.Sin(a);
            }
            double bar=Math.Sqrt(Math.Sqrt(re*re+im*im)*(k==0?1:2)*10000/size);
            peak=Math.Max(peak,bar);
            double weight=bar*(1+(k-1)*.15);
            if(k>0 && weight>strongest){strongest=weight;dominant=k;}
        }
        peaks.Enqueue(peak);if(peaks.Count>100)peaks.Dequeue();
        var sorted=peaks.ToArray();Array.Sort(sorted);double scale=Math.Max(1,sorted[sorted.Length-1-sorted.Length/10]);
        envelope=Math.Max(envelope*decay,peak);
        double brightness=Math.Pow(Math.Min(1,envelope/scale),3);
        var color=System.Drawing.Color.FromArgb(baseRgb);
        if(mode==26){
            if(peak>scale*.3)hue=.6*hue+.4*((color.GetHue()/360.0+(dominant-1)/9.0)%1);
            double h=hue*6;
            double r=Math.Max(0,Math.Min(1,Math.Abs(h-3)-1)),g=Math.Max(0,Math.Min(1,2-Math.Abs(h-2))),b=Math.Max(0,Math.Min(1,2-Math.Abs(h-4)));
            color=System.Drawing.Color.FromArgb((int)(255*r),(int)(255*g),(int)(255*b));
        }
        Tint=System.Drawing.Color.FromArgb(mode==26||mode==27?(int)(210*brightness):0,color.R,color.G,color.B);
    }
}


