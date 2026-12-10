using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

internal sealed class AppTarget {
    internal string Executable, AppId, Arguments;
    internal bool Explorer;
    internal static AppTarget Read(string path,string name){
        var app=new AppTarget();
        if(TaskbarPins.Virtual(path)){app.AppId=Path.GetFileName(path);return app;}
        if(Directory.Exists(path)){app.Explorer=true;return app;}
        string target=path;
        if(string.Equals(Path.GetExtension(path),".lnk",StringComparison.OrdinalIgnoreCase)){
            object shell=null,link=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                link=((dynamic)shell).CreateShortcut(path);
                target=((dynamic)link).TargetPath;
                app.Arguments=((dynamic)link).Arguments;
            }finally{
                if(link!=null)Marshal.ReleaseComObject(link);
                if(shell!=null)Marshal.ReleaseComObject(shell);
            }
        }
        if(string.Equals(name,"File Explorer",StringComparison.OrdinalIgnoreCase)&&string.IsNullOrEmpty(target))app.Explorer=true;
        if(!string.Equals(Path.GetExtension(target),".exe",StringComparison.OrdinalIgnoreCase))return app;
        app.Executable=target;
        app.Explorer=string.Equals(Path.GetFileName(target),"explorer.exe",StringComparison.OrdinalIgnoreCase);
        string args=app.Arguments??"";
        var web=Regex.Match(args,@"(?:-taskbar-tab\s+|--app-id=)""?([a-z0-9-]+)",RegexOptions.IgnoreCase);
        if(web.Success)app.AppId=web.Groups[1].Value;
        if(File.Exists(target)&&string.Equals(Path.GetFileName(target),"firefox.exe",StringComparison.OrdinalIgnoreCase)
            && FileVersionInfo.GetVersionInfo(target).OriginalFilename=="desktop-launcher.exe"){
            foreach(var hive in new[]{Microsoft.Win32.Registry.CurrentUser,Microsoft.Win32.Registry.LocalMachine}){
                using(var key=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\firefox.exe")){
                    string installed=key==null?null:key.GetValue(null) as string;
                    if(File.Exists(installed)){app.Executable=installed;break;}
                }
            }
        }
        return app;
    }
    internal bool Matches(AppWindow w){
        if(!string.IsNullOrEmpty(AppId))
            return string.Equals(AppId,w.AppId,StringComparison.OrdinalIgnoreCase)
                || (AppId.IndexOf('!')<0 && w.AppId.IndexOf(AppId,StringComparison.OrdinalIgnoreCase)>=0);
        if(Explorer)return w.Class=="CabinetWClass" || w.Class=="ExploreWClass";
        return !string.IsNullOrEmpty(Executable)&&string.Equals(Executable,w.Executable,StringComparison.OrdinalIgnoreCase);
    }
}
internal sealed class AppWindow {
    internal IntPtr Handle;
    internal string Title,Executable,Class,AppId;
    delegate bool Visitor(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor callback,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hwnd,Visitor callback,IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int length);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder text,int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr handle,int flags,StringBuilder name,ref int length);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr handle,ref uint length,StringBuilder id);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);
    [StructLayout(LayoutKind.Sequential)] struct Key {internal Guid format;internal uint id;}
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore{
        void GetCount(out uint count);
        void GetAt(uint index,out Key key);
        [PreserveSig] int GetValue(ref Key key,IntPtr value);
    }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr window,ref Guid iid,out IStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(IntPtr variant);
    static string WindowAppId(IntPtr hwnd){
        Guid iid=typeof(IStore).GUID;
        IStore store;
        if(SHGetPropertyStoreForWindow(hwnd,ref iid,out store)!=0 || store==null)return "";
        IntPtr value=Marshal.AllocCoTaskMem(24);
        for(int i=0;i<24;i+=8)Marshal.WriteInt64(value,i,0);
        try{
            var key=new Key{format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),id=5};
            return store.GetValue(ref key,value)==0 && Marshal.ReadInt16(value)==31?Marshal.PtrToStringUni(Marshal.ReadIntPtr(value,8))??"":"";
        }finally{PropVariantClear(value);Marshal.FreeCoTaskMem(value);Marshal.ReleaseComObject(store);}
    }
    static void DescribeProcess(uint pid,out string executable,out string appId){
        executable=appId="";
        IntPtr process=OpenProcess(0x1000,false,pid);
        if(process==IntPtr.Zero)return;
        try{
            int length=2048;var name=new StringBuilder(length);
            if(QueryFullProcessImageName(process,0,name,ref length))executable=name.ToString();
            uint size=256;var id=new StringBuilder((int)size);
            if(GetApplicationUserModelId(process,ref size,id)==0)appId=id.ToString();
        }finally{CloseHandle(process);}
    }
    internal static List<AppWindow> Read(AppTarget target){
        var windows=new List<AppWindow>();
        EnumWindows(delegate(IntPtr hwnd,IntPtr data){
            if(!Shell.IsWindowVisible(hwnd))return true;
            int style=GetWindowLong(hwnd,-20),cloaked;
            if((style&0x80)!=0 || ((style&0x40000)==0 && GetWindow(hwnd,4)!=IntPtr.Zero)
                || (DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked!=0))return true;
            uint pid;GetWindowThreadProcessId(hwnd,out pid);
            if(target==null && pid==CurrentProcessId)return true;
            var title=new StringBuilder(512);
            if(GetWindowText(hwnd,title,title.Capacity)==0)return true;
            if(target==null){windows.Add(new AppWindow{Handle=hwnd,Title=title.ToString()});return true;}
            var cls=new StringBuilder(128);GetClassName(hwnd,cls,cls.Capacity);
            var w=new AppWindow{Handle=hwnd,Title=title.ToString(),Class=cls.ToString()};
            DescribeProcess(pid,out w.Executable,out w.AppId);
            if(!string.IsNullOrEmpty(target.AppId)){
                string id=WindowAppId(hwnd);
                if(!string.IsNullOrEmpty(id))w.AppId=id;
                if(w.Class=="ApplicationFrameWindow" && !target.Matches(w)){
                    EnumChildWindows(hwnd,delegate(IntPtr child,IntPtr unused){
                        uint childPid;GetWindowThreadProcessId(child,out childPid);
                        if(childPid==pid)return true;
                        string exe,app;DescribeProcess(childPid,out exe,out app);
                        if(string.IsNullOrEmpty(app))return true;
                        w.AppId=app;return !target.Matches(w);
                    },IntPtr.Zero);
                }
            }
            if(target.Matches(w))windows.Add(w);
            return true;
        },IntPtr.Zero);
        return windows;
    }
    static readonly int CurrentProcessId=Process.GetCurrentProcess().Id;
    internal bool Activate(){
        if(!Shell.IsWindowVisible(Handle))return false;
        if(IsIconic(Handle))ShowWindowAsync(Handle,9);
        SetForegroundWindow(Handle);
        return true;
    }
}

internal sealed class WindowPreview : Window {
    [StructLayout(LayoutKind.Sequential)] struct Size {internal int width,height;}
    [StructLayout(LayoutKind.Sequential)] struct Properties {
        internal uint flags;
        internal Shell.Rect dest,src;
        internal byte opacity;
        [MarshalAs(UnmanagedType.Bool)] internal bool visible;
        [MarshalAs(UnmanagedType.Bool)] internal bool clientOnly;
    }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail,out Size size);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Properties properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    readonly List<IntPtr> thumbnails=new List<IntPtr>();
    internal WindowPreview(Window owner,Button anchor,IList<AppWindow> windows){
        Owner=owner;ShowActivated=false;ShowInTaskbar=false;Topmost=true;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        Background=new SolidColorBrush(Color.FromRgb(29,34,45));
        var frame=new Border{Padding=new Thickness(9),BorderBrush=new SolidColorBrush(Color.FromRgb(83,100,124)),BorderThickness=new Thickness(1)};
        var panel=new WrapPanel();
        bool pictures=windows.Count<=8;
        double cardWidth=218, cardHeight=pictures?151:40;
        int columns=Math.Min(windows.Count,Math.Min(4,Math.Max(1,(int)((SystemParameters.WorkArea.Width-24)/cardWidth))));
        Width=20+columns*cardWidth;
        Height=20+Math.Min(pictures?8:10,(windows.Count+columns-1)/columns)*cardHeight;
        panel.Width=columns*cardWidth;
        frame.Child=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=pictures || windows.Count<=columns*10?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto};
        Content=frame;
        var toDip=PresentationSource.FromVisual(owner).CompositionTarget.TransformFromDevice;
        Point position=toDip.Transform(anchor.PointToScreen(new Point(anchor.ActualWidth/2,0)));
        var work=SystemParameters.WorkArea;
        Left=Math.Max(work.Left,Math.Min(work.Right-Width,position.X-Width/2));
        Top=Math.Max(work.Top,position.Y-Height-10);
        for(int i=0;i<windows.Count;i++){
            var window=windows[i];
            var title=new TextBlock{Text=window.Title,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            var placeholder=new Border{Background=new SolidColorBrush(Color.FromRgb(18,24,34))};
            var card=new Grid();
            card.RowDefinitions.Add(new RowDefinition{Height=new GridLength(27)});
            card.Children.Add(title);
            if(pictures){
                card.RowDefinitions.Add(new RowDefinition());
                Grid.SetRow(placeholder,1);card.Children.Add(placeholder);
            }
            var button=new Button{Background=Background,Foreground=Brushes.White,BorderBrush=Brushes.Transparent,
                Padding=new Thickness(6,1,6,5),Width=cardWidth,Height=cardHeight,Content=card,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,ToolTip=window.Title};
            System.Windows.Automation.AutomationProperties.SetName(button,window.Title);
            button.Click+=delegate{window.Activate();Close();};
            panel.Children.Add(button);
            if(pictures)ContentRendered+=delegate{AddThumbnail(window.Handle,placeholder);};
        }
        Closed+=delegate{foreach(var thumbnail in thumbnails)DwmUnregisterThumbnail(thumbnail);};
    }
    void AddThumbnail(IntPtr source,FrameworkElement area){
        IntPtr thumbnail=RegisterThumbnail(this,source);
        if(thumbnail==IntPtr.Zero)return;
        thumbnails.Add(thumbnail);
        PositionThumbnail(this,thumbnail,area,255);
    }
    internal static IntPtr RegisterThumbnail(Window window,IntPtr source){
        IntPtr thumbnail;
        return DwmRegisterThumbnail(new WindowInteropHelper(window).Handle,source,out thumbnail)==0
            ?thumbnail:IntPtr.Zero;
    }
    internal static void ReleaseThumbnail(IntPtr thumbnail){DwmUnregisterThumbnail(thumbnail);}
    internal static void PositionThumbnail(Window window,IntPtr thumbnail,FrameworkElement area,byte opacity){
        Size size;
        if(DwmQueryThumbnailSourceSize(thumbnail,out size)!=0||size.width<1||size.height<1)return;
        var dip=PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
        var origin=dip.Transform(area.TranslatePoint(new Point(),window));
        var bounds=dip.Transform(new Point(area.ActualWidth,area.ActualHeight));
        double scale=Math.Min(bounds.X/size.width,bounds.Y/size.height);
        int width=(int)(size.width*scale),height=(int)(size.height*scale);
        int x=(int)(origin.X+(bounds.X-width)/2),y=(int)(origin.Y+(bounds.Y-height)/2);
        var props=new Properties{flags=13,dest=new Shell.Rect{left=x,top=y,right=x+width,bottom=y+height},visible=true,opacity=opacity};
        DwmUpdateThumbnailProperties(thumbnail,ref props);
    }
}

