using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

[assembly:System.Reflection.AssemblyTitle("Harbor Dock")]
[assembly:System.Reflection.AssemblyProduct("Harbor Dock")]
[assembly:System.Reflection.AssemblyFileVersion("1.0.13.0")]

class Dock : Window {
    const double Cell=47;
    const double BottomGap=12;
    const double HoverGrowth=.48;
    const string HoverSetting="MagnifyIconsOnHover";
    readonly StackPanel row=new StackPanel {Orientation=Orientation.Horizontal};
    WindowPreview previews;
    Button previewAnchor;
    long previewDeadline;
    readonly List<Button> buttons=new List<Button>();

    readonly List<string> items=new List<string>();
    readonly HashSet<string> manual=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> hidden=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> pinNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    const string Settings=@"Software\HarborDock\Launcher";
    readonly AudioFeed audio=new AudioFeed();
    readonly MusicPlayback music=new MusicPlayback();
    readonly DesktopControls desktops=new DesktopControls();
    readonly DesktopControls systemTray;
    readonly Shell.ForegroundScreen foreground=new Shell.ForegroundScreen();
    readonly EdgeSlide dockSlide;
    double previousFrame=-1;
    long previewHoverUntil;
    int scanRevision;
    bool scanning;
    double[] frameLevels=new double[0];
    long trayRevealUntil;
    bool trayBusy, syncApps=true, magnifyOnHover=true;
    bool fullscreen,pointerHeld,wasOnDesktop;
    IntPtr dockHandle;
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly DispatcherTimer timer=new DispatcherTimer();
    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    Border shelf; int page,capacity; long nextScan; bool showIcons,changeBar,showBar,armed,paused;
    static readonly string Startup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"Harbor Dock.lnk");
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct FileIcon {
        public IntPtr handle; public int index; public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attr,out FileIcon info,uint size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    static Brush ColorBrush(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
    BatteryGauge battery;
    long nextBatteryCheck;
    readonly SolidColorBrush keyboardTint=new SolidColorBrush(Colors.Transparent);
    public Dock() {
        systemTray=new DesktopControls(OpenTrayOverflow);
        Title="Harbor Dock"; WindowStyle=WindowStyle.None; AllowsTransparency=true; Background=Brushes.Transparent;
        ShowInTaskbar=false; ShowActivated=false; Topmost=true; ResizeMode=ResizeMode.NoResize; Height=122;
        shelf=new Border {CornerRadius=new CornerRadius(22), BorderThickness=new Thickness(1),BorderBrush=ColorBrush("#80D5E4F6"),
            Background=new LinearGradientBrush(Color.FromArgb(234,60,69,85),Color.FromArgb(244,29,34,45),90),
            Height=58,Padding=new Thickness(9,0,9,0),VerticalAlignment=VerticalAlignment.Bottom, HorizontalAlignment=HorizontalAlignment.Center,Child=row};
        var layout=new Grid {ClipToBounds=true}; layout.Children.Add(shelf); Content=layout;
        dockSlide=new EdgeSlide(shelf,Height);
        var menu=new Forms.ContextMenuStrip();
        var motion=menu.Items.Add("Pause music animation"); motion.Click+=delegate {paused=!paused;motion.Text=paused?"Resume music animation":"Pause music animation";};
        var nativeRestore=menu.Items.Add("Restore Windows desktop and exit",null,delegate {if(File.Exists(Startup)) File.Delete(Startup);Close();});
        var nativeSync=new Forms.ToolStripMenuItem("Sync desktop and taskbar apps");
        nativeSync.Click+=delegate {SetAutoSync(!syncApps);};
        var nativeMagnify=new Forms.ToolStripMenuItem("Magnify icons on hover");
        nativeMagnify.Click+=delegate {SetHoverMagnification(!magnifyOnHover);};
        menu.Items.Insert(0,nativeSync);
        menu.Items.Insert(1,nativeMagnify);
        menu.Opening+=delegate {nativeSync.Checked=syncApps;nativeMagnify.Checked=magnifyOnHover;};
        tray.Text="Harbor Dock"; tray.Icon=System.Drawing.SystemIcons.Application; tray.ContextMenuStrip=menu; tray.Visible=true;
        var context=new ContextMenu(); var pause=new MenuItem {Header="Pause music animation"}; pause.Click+=delegate {motion.PerformClick();};context.Items.Add(pause);
        var restore=new MenuItem {Header="Restore Windows desktop and exit"}; restore.Click+=delegate {nativeRestore.PerformClick();};context.Items.Add(restore);
        var sync=new MenuItem {Header="Sync desktop and taskbar apps",IsCheckable=true};
        sync.Click+=delegate {SetAutoSync(sync.IsChecked);};context.Items.Add(sync);
        var magnify=new MenuItem {Header="Magnify icons on hover",IsCheckable=true};
        magnify.Click+=delegate {SetHoverMagnification(magnify.IsChecked);};
        context.Items.Add(magnify);
        context.Opened+=delegate {pause.Header=motion.Text;sync.IsChecked=syncApps;magnify.IsChecked=magnifyOnHover;}; shelf.ContextMenu=context;
        AddPinControls(context);
        AllowDrop=true;
        DragOver+=delegate(object sender,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;e.Handled=true;};
        Drop+=delegate(object sender,DragEventArgs e){var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null)Pin(paths);};
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Settings)){
            if(key!=null){
                syncApps=!Equals(key.GetValue("AutoSyncApps"),0);
                magnifyOnHover=!Equals(key.GetValue(HoverSetting),0);
                foreach(string line in key.GetValue("Items") as string[]??new string[0]){
                    if(line.StartsWith("+"))manual.Add(line.Substring(1));
                    if(line.StartsWith("-"))hidden.Add(line.Substring(1));
                }
            }
        }
        Loaded+=delegate {
            dockHandle=new WindowInteropHelper(this).Handle;
            Shell.MakeToolWindow(dockHandle,false);
            Scan(true);
            var list=Shell.DesktopList();showIcons=Shell.IsWindowVisible(list);
            showBar=Shell.IsWindowVisible(Shell.FindWindow("Shell_TrayWnd",null));
            uint state=Shell.BarState(false,0); changeBar=(state&1)==0;
            var proc=Process.GetCurrentProcess();
            Process.Start(new ProcessStartInfo(proc.MainModule.FileName,string.Format("--watch {0} {1} {2} {3} {4}",proc.Id,proc.StartTime.ToUniversalTime().Ticks,showIcons,changeBar,showBar)){UseShellExecute=false});
            armed=true;
            if(showIcons) Shell.ShowWindow(list,0);
            if(changeBar) Shell.BarState(true,state|1u);
            desktops.Owner=this;
            desktops.Place();
            desktops.Show();
            systemTray.Owner=this;
            systemTray.Place();
            systemTray.Show();
            timer.Interval=TimeSpan.FromMilliseconds(50); timer.Tick+=Tick;Tick(null,EventArgs.Empty);timer.Start();
            CompositionTarget.Rendering+=RenderFrame;
        };
        Closed+=delegate {CompositionTarget.Rendering-=RenderFrame;timer.Stop();music.Dispose();audio.Dispose();tray.Dispose(); if(armed) Shell.Restore(showIcons,changeBar,showBar);};
    }
    void SetAutoSync(bool enabled){
        syncApps=enabled;
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings))
            key.SetValue("AutoSyncApps",enabled?1:0,Microsoft.Win32.RegistryValueKind.DWord);
        Scan(true);
    }
    void SetHoverMagnification(bool enabled){
        magnifyOnHover=enabled;
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings))
            key.SetValue(HoverSetting,enabled?1:0,Microsoft.Win32.RegistryValueKind.DWord);
    }
    async void OpenTrayOverflow(Shell.Point anchor){
        if(trayBusy)return;
        trayBusy=true;
        trayRevealUntil=clock.ElapsedMilliseconds+900;
        IntPtr taskbar=Shell.FindWindow("Shell_TrayWnd",null);
        try{
            bool opened=await Task.Run(()=>TrayOverflow.Open(taskbar,anchor));
            if(!opened && IsLoaded && !fullscreen){
                var menu=new ContextMenu{
                    PlacementTarget=systemTray,
                    Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom
                };
                menu.Items.Add(new MenuItem{Header="Hidden tray icons unavailable",IsEnabled=false});
                var settings=new MenuItem{Header="Windows taskbar settings"};
                settings.Click+=delegate{Launch("ms-settings:taskbar");};
                menu.Items.Add(settings);
                menu.IsOpen=true;
            }
        }finally{
            trayRevealUntil=0;
            trayBusy=false;
        }
    }
    string Label(string path){
        string name;
        if(pinNames.TryGetValue(path,out name))return name;
        return Path.GetFileNameWithoutExtension(path);
    }
    void SavePins(){
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Settings))
            key.SetValue("Items",manual.Select(p=>"+"+p).Concat(hidden.Select(p=>"-"+p)).ToArray(),Microsoft.Win32.RegistryValueKind.MultiString);
        Scan(true);
    }
    void Pin(IEnumerable<string> paths){
        foreach(string path in paths){manual.Add(path);hidden.Remove(path);}
        SavePins();
    }
    void AddPinControls(ContextMenu menu){
        var add=new MenuItem {Header="Add app or shortcut…"};
        add.Click+=delegate{
            var picker=new Microsoft.Win32.OpenFileDialog{Multiselect=true,DereferenceLinks=false,Title="Add to dock"};
            if(picker.ShowDialog(this)==true)Pin(picker.FileNames);
        };
        menu.Items.Insert(0,add);
        var restore=new MenuItem {Header="Show removed icons"};
        menu.Items.Insert(1,restore);
        menu.Opened+=delegate{
            restore.Items.Clear();
            foreach(string path in hidden.OrderBy(Label)){
                var entry=path;
                var item=new MenuItem{Header=Label(entry)};
                item.Click+=delegate{hidden.Remove(entry);if(!syncApps)manual.Add(entry);SavePins();};
                restore.Items.Add(item);
            }
            restore.IsEnabled=restore.Items.Count>0;
        };
    }
    async void Scan(bool force) {
        if(!force && scanning)return;
        int revision=++scanRevision;
        bool includeDesktop=syncApps;
        var added=manual.ToArray();
        var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        List<string> found;
        if(force){
            found=ReadItems(includeDesktop,added,names);
        }else{
            scanning=true;
            try{found=await Task.Run(()=>ReadItems(includeDesktop,added,names));}
            finally{scanning=false;}
            if(!IsLoaded || revision!=scanRevision)return;
        }
        if(includeDesktop){
            pinNames.Clear();
            foreach(var pair in names)pinNames.Add(pair.Key,pair.Value);
        }
        found=found.Where(p=>!hidden.Contains(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int fit=Math.Max(1,(int)((SystemParameters.PrimaryScreenWidth-180-Cell)/Cell));
        if(!force && fit==capacity && items.SequenceEqual(found)) return;
        items.Clear();items.AddRange(found);capacity=fit;page=Math.Min(page,Math.Max(0,(items.Count-1)/fit));Build();
    }
    static List<string> ReadItems(bool includeDesktop,string[] added,Dictionary<string,string> names){
        var found=new List<string>();
        if(includeDesktop){
            foreach(string dir in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar")}) {
                try{
                    foreach(var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(file=>file.Name,StringComparer.CurrentCultureIgnoreCase)){
                        if((entry.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)found.Add(entry.FullName);
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            TaskbarPins.Read(names);
            found.AddRange(names.Keys);
        }
        found.AddRange(added.Where(p=>TaskbarPins.Virtual(p)||File.Exists(p)||Directory.Exists(p)));
        return found;
    }
    Button Tile(object content,string name,Action action) {
        var art=content as FrameworkElement;
        if(art!=null){
            var layers=new Grid{Width=art.Width,Height=art.Height};
            layers.Children.Add(art);
            layers.Children.Add(new Border{Background=keyboardTint,OpacityMask=new VisualBrush(art),IsHitTestVisible=false});
            content=layers;
        }
        var b=new Button {Content=content,ToolTip=name,Width=Cell,Height=48,Background=Brushes.Transparent,Foreground=Brushes.White,BorderThickness=new Thickness(0),FontSize=23,Cursor=System.Windows.Input.Cursors.Hand,RenderTransformOrigin=new Point(.5,.95)};
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var hit=new FrameworkElementFactory(typeof(Border));hit.SetValue(Border.BackgroundProperty,Brushes.Transparent);hit.AppendChild(presenter);b.Template=new ControlTemplate(typeof(Button)){VisualTree=hit};
        System.Windows.Automation.AutomationProperties.SetName(b,name);
        var group=new TransformGroup();group.Children.Add(new ScaleTransform());group.Children.Add(new TranslateTransform());b.RenderTransform=group;
        b.Click+=delegate {action();};row.Children.Add(b);return b;
    }
    static string ShellPath(string path){const string apps=@"::{4234D49B-0245-4DF3-B780-3893943456E1}\";return path.StartsWith(apps,StringComparison.OrdinalIgnoreCase)?@"shell:AppsFolder\"+path.Substring(apps.Length):path;}
    static void Launch(string path) {
        try {var info=TaskbarPins.Virtual(path)?new ProcessStartInfo("explorer.exe",ShellPath(path)):new ProcessStartInfo(path);info.UseShellExecute=true;Process.Start(info);}
        catch(Exception ex){MessageBox.Show(ex.Message,"Harbor Dock");}
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="SHGetFileInfoW")] static extern IntPtr SHGetItemIcon(IntPtr item,uint attr,out FileIcon info,uint size,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct IconSize { public int width,height; }
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItemImage { [PreserveSig] int GetImage(IconSize size,uint flags,out IntPtr bitmap); }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IItemImage factory);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
    static BitmapSource ShellArtwork(string path){
        Guid iid=typeof(IItemImage).GUID;
        IItemImage factory;
        if(SHCreateItemFromParsingName(ShellPath(path),IntPtr.Zero,ref iid,out factory)!=0)return null;
        IntPtr handle=IntPtr.Zero;
        try{
            if(factory.GetImage(new IconSize{width=64,height=64},4,out handle)!=0 || handle==IntPtr.Zero)return null;
            var source=Imaging.CreateBitmapSourceFromHBitmap(handle,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();return source;
        }finally{if(handle!=IntPtr.Zero)DeleteObject(handle);Marshal.ReleaseComObject(factory);}
    }
    static object ReadIcon(string path) {
        var artwork=ShellArtwork(path);
        if(artwork!=null)return new Image{Source=artwork,Width=35,Height=35,Stretch=Stretch.Uniform};
        FileIcon info;uint size=(uint)Marshal.SizeOf(typeof(FileIcon));
        if(TaskbarPins.Virtual(path)){
            IntPtr item;if(TaskbarPins.SHParseDisplayName(ShellPath(path),IntPtr.Zero,out item,0,IntPtr.Zero)!=0)return "◇";
            try{SHGetItemIcon(item,0,out info,size,0x108);}finally{Marshal.FreeCoTaskMem(item);}
        }else SHGetFileInfo(path,0,out info,size,0x100);
        if(info.handle==IntPtr.Zero) return "◇";
        try {var icon=Imaging.CreateBitmapSourceFromHIcon(info.handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());icon.Freeze();
            return new Image {Source=icon,Width=35,Height=35,Stretch=Stretch.Uniform};} finally {DestroyIcon(info.handle);}
    }
    void Build() {
        ClosePreviews();
        buttons.Clear();appTargets.Clear();row.Children.Clear();
        var logo=new System.Windows.Shapes.Path {
            Width=26,Height=26,Stretch=Stretch.Fill,Fill=ColorBrush("#66CFFF"),
            Data=Geometry.Parse("M0,0 H11 V11 H0 Z M13,0 H24 V11 H13 Z M0,13 H11 V24 H0 Z M13,13 H24 V24 H13 Z")
        };
        var start=Tile(logo,"Windows Start",delegate { Forms.SendKeys.SendWait("^{ESC}"); });
        start.Tag=new IconMotion("Windows Start");
        buttons.Add(start);
        if(items.Count>capacity)Tile("‹","Previous apps",delegate {page=(page+(items.Count-1)/capacity)%((items.Count-1)/capacity+1);Build();});
        foreach(var path in items.Skip(page*capacity).Take(capacity)) {
            string entry=path;
            string name=Label(entry);
            AppTarget app;
            try{app=AppTarget.Read(entry,name);}catch(COMException){app=new AppTarget();}
            Button button=null;
            button=Tile(ReadIcon(entry),name,delegate {OpenApp(entry,app,button);});
            button.MouseEnter+=delegate{if(previewAnchor!=button){ClosePreviews();previewAnchor=button;previewDeadline=clock.ElapsedMilliseconds+240;}};
            ToolTipService.SetInitialShowDelay(button,1000);
            button.ToolTipOpening+=delegate(object sender,ToolTipEventArgs e){if(previews!=null)e.Handled=true;};

            var actions=new ContextMenu();
            var remove=new MenuItem{Header="Remove from dock"};
            remove.Click+=delegate{hidden.Add(entry);SavePins();};
            actions.Items.Add(remove);
            AddPinControls(actions);
            var open=new MenuItem{Header="Open new window"};
            open.Click+=delegate{Bounce(button);LaunchNew(entry,app);};
            actions.Items.Insert(0,open);
            actions.Opened+=delegate{ClosePreviews();};
            button.ContextMenu=actions;
            appTargets[button]=app;
            button.Tag=new IconMotion(entry);
            buttons.Add(button);
        }
        if(items.Count>capacity)Tile("›","Next apps",delegate {page=(page+1)%((items.Count-1)/capacity+1);Build();});
        if(items.Count==0)Tile("⌂","Desktop folder",delegate {Launch(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));});
        audio.Count=Math.Max(1,buttons.Count-1);
        Width=Math.Min(SystemParameters.PrimaryScreenWidth,row.Children.Count*Cell+105);
    }
    readonly Dictionary<Button,AppTarget> appTargets=new Dictionary<Button,AppTarget>();
    void ClosePreviews(){
        if(previews!=null)previews.Close();
        previews=null;previewAnchor=null;
    }
    void ShowPreviews(Button anchor,List<AppWindow> windows){
        ClosePreviews();
        if(windows.Count==0)return;
        var popup=new WindowPreview(this,anchor,windows);
        previews=popup;
        previewAnchor=anchor;
        previewDeadline=clock.ElapsedMilliseconds+450;
        popup.Closed+=delegate{if(previews==popup){previews=null;previewAnchor=null;}};
        popup.Show();
    }
    void Bounce(Button button){
        if(SystemParameters.ClientAreaAnimation)((IconMotion)button.Tag).LaunchTime=clock.Elapsed.TotalSeconds;
    }
    void OpenApp(string entry,AppTarget target,Button button){
        if(target.Explorer && Directory.Exists(entry)){Bounce(button);Launch(entry);return;}
        var windows=AppWindow.Read(target);
        if(windows.Count==0){ClosePreviews();Bounce(button);Launch(entry);}
        else if(windows.Count==1){windows[0].Activate();ClosePreviews();}
        else ShowPreviews(button,windows);
    }
    static void LaunchNew(string entry,AppTarget app){
        string name=Path.GetFileName(app.Executable)??"";
        if(app.AppId==null && (name.Equals("firefox.exe",StringComparison.OrdinalIgnoreCase)
            ||name.Equals("chrome.exe",StringComparison.OrdinalIgnoreCase)||name.Equals("msedge.exe",StringComparison.OrdinalIgnoreCase))){
            string flag=name.Equals("firefox.exe",StringComparison.OrdinalIgnoreCase)?"-new-window about:blank":"--new-window";
            try{Process.Start(new ProcessStartInfo(app.Executable,(app.Arguments??"")+" "+flag){UseShellExecute=true});}
            catch(Exception ex){MessageBox.Show(ex.Message,"Harbor Dock");}
        }else Launch(entry);
    }
    void UpdatePreviews(long now){
        if(previewAnchor==null)return;
        if(fullscreen || !dockSlide.Interactive){ClosePreviews();return;}
        if(previewAnchor.IsMouseOver || (previews!=null && previews.IsMouseOver)){
            if(previews!=null){previewDeadline=now+450;return;}
            if(now>=previewDeadline){
                var anchor=previewAnchor;
                previewAnchor=null;
                ShowPreviews(anchor,AppWindow.Read(appTargets[anchor]));
            }
        }else if(now>=previewDeadline)ClosePreviews();
    }
    void Tick(object sender,EventArgs args) {
        IntPtr taskbar=Shell.FindWindow("Shell_TrayWnd",null);
        long now=clock.ElapsedMilliseconds;
        if(now>=trayRevealUntil && Shell.IsWindowVisible(taskbar))Shell.ShowWindow(taskbar,0);
        if(now>=nextScan) {nextScan=now+1500;Scan(false);}
        double x=(SystemParameters.PrimaryScreenWidth-Width)/2,y=SystemParameters.PrimaryScreenHeight-Height-BottomGap;
        if(Left!=x)Left=x;if(Top!=y)Top=y;
        var screenBounds=Forms.Screen.PrimaryScreen.Bounds;
        fullscreen=foreground.Fullscreen(screenBounds,now);
        if(foreground.OnDesktop && !wasOnDesktop){
            Shell.KeepAboveDesktop(dockHandle);
            Shell.KeepAboveDesktop(new WindowInteropHelper(desktops).Handle);
            Shell.KeepAboveDesktop(new WindowInteropHelper(systemTray).Handle);
        }
        wasOnDesktop=foreground.OnDesktop;
        desktops.Place();
        systemTray.Place(battery!=null);
        Shell.Point cursor;
        if(Shell.GetCursorPos(out cursor)){
            TrackPointer(cursor,screenBounds,now);
            desktops.TrackPointer(cursor,screenBounds,fullscreen);
            systemTray.TrackPointer(cursor,screenBounds,fullscreen);
        }
        if(now>=nextBatteryCheck){
            nextBatteryCheck=now+2500;
            int charge=BatteryGauge.ReadCharge();
            if(charge>=0){
                if(battery==null){
                    battery=new BatteryGauge{Owner=this,Opacity=fullscreen?0:1};
                    battery.Show();
                }
                battery.SetCharge(charge);
            }else if(battery!=null){
                battery.Close();
                battery=null;
            }
        }
        UpdatePreviews(now);
    }
    void TrackPointer(Shell.Point cursor,System.Drawing.Rectangle screen,long now){
        if(fullscreen){pointerHeld=false;previewHoverUntil=0;return;}
        bool onScreen=screen.Contains(cursor.x,cursor.y);
        bool atEdge=onScreen && cursor.y>=screen.Bottom-3;
        var local=PointFromScreen(new Point(cursor.x,cursor.y));
        double half=shelf.ActualWidth/2+10;
        bool overDock=onScreen && Math.Abs(local.X-Width/2)<=half && local.Y>=0;
        bool menuOpen=shelf.ContextMenu.IsOpen || buttons.Any(button=>button.ContextMenu!=null && button.ContextMenu.IsOpen);
        // Allow crossing the small gap from an icon to its window previews.
        if(previews!=null && (overDock || previews.IsMouseOver))previewHoverUntil=now+350;
        bool canKeepOpen=pointerHeld || dockSlide.Interactive;
        pointerHeld=atEdge || (canKeepOpen && (overDock || menuOpen || (previews!=null && now<previewHoverUntil)));
    }
    void RenderFrame(object sender,EventArgs args) {
        double now=((RenderingEventArgs)args).RenderingTime.TotalSeconds;
        if(now==previousFrame)return;
        double dt=previousFrame<0 ? 1.0/60 : Math.Min(.10,Math.Max(0,now-previousFrame));
        previousFrame=now;
        dockSlide.Update(!fullscreen && (pointerHeld || music.Playing || audio.HasRhythm || audio.WallpaperAudible),fullscreen,dt);
        desktops.Update(fullscreen,dt);
        systemTray.Update(fullscreen,dt);
        double bass=0;
        if(!fullscreen && !paused && (battery!=null || dockSlide.Visible))
            bass=audio.ReadFrame(ref frameLevels,dockSlide.Visible);
        if(battery!=null){
            battery.Opacity=fullscreen?0:1;
            if(!fullscreen)battery.Update(dt,bass);
        }
        if(!dockSlide.Visible || fullscreen)return;
        var rgb=System.Drawing.Color.FromArgb(audio.TintArgb);
        var tint=Color.FromArgb(paused?(byte)0:rgb.A,rgb.R,rgb.G,rgb.B);
        if(keyboardTint.Color!=tint)keyboardTint.Color=tint;
        double hoverStep=1-Math.Exp(-23*dt);
        // Sample against the shelf, so a moving icon can't change its own hover target.
        Shell.Point screenPointer;
        Point pointer=new Point();
        bool nearby=false;
        if(magnifyOnHover && Shell.GetCursorPos(out screenPointer)){
            pointer=row.PointFromScreen(new Point(screenPointer.x,screenPointer.y));
            nearby=pointer.Y>=-62 && pointer.Y<=row.ActualHeight+5
                && pointer.X>=0 && pointer.X<=row.ActualWidth;
        }
        double animationTime=clock.Elapsed.TotalSeconds;
        for(int i=0;i<buttons.Count;i++) {
            var b=buttons[i];
            var motion=(IconMotion)b.Tag;
            double level=i==0?bass:!paused && i-1<frameLevels.Length?frameLevels[i-1]:0;
            double height=motion.Advance(level,dt,paused);
            double distance=nearby?Math.Abs(pointer.X-VisualTreeHelper.GetOffset(b).X-Cell/2)/Cell:2;
            double proximity=Math.Max(0,1-distance/2);
            double hover=proximity*proximity*(3-2*proximity);
            var transforms=((TransformGroup)b.RenderTransform).Children;
            var scale=(ScaleTransform)transforms[0];
            scale.ScaleX+=(1+HoverGrowth*hover-scale.ScaleX)*hoverStep;
            scale.ScaleY=scale.ScaleX;
            double age=animationTime-motion.LaunchTime;
            double bounce=age<.46?12*Math.Abs(Math.Sin(age/.46*Math.PI*2))*(1-age/.46):0;
            ((TranslateTransform)transforms[1]).Y=-height-6*(scale.ScaleX-1)/HoverGrowth-bounce;
        }
    }
    [STAThread] public static int Main(string[] args) {
        if(args.Length==6 && args[0]=="--watch") {
            try {using(var p=Process.GetProcessById(int.Parse(args[1]))) {if(p.StartTime.ToUniversalTime().Ticks==long.Parse(args[2]))p.WaitForExit();}}catch(ArgumentException){}
            Shell.Restore(bool.Parse(args[3]),bool.Parse(args[4]),bool.Parse(args[5]));return 0;
        }
        if(args.Length==1 && args[0]=="--test") {
            if(BatteryGauge.BatteryPercent(1,Forms.BatteryChargeStatus.NoSystemBattery)!=-1
                || BatteryGauge.BatteryPercent(1,Forms.BatteryChargeStatus.Unknown)!=-1
                || BatteryGauge.BatteryPercent(.75f,Forms.BatteryChargeStatus.Charging)!=75)return 5;
            var spectrum=new Spectrum();
            var levels=new double[18];
            for(int i=0;i<Spectrum.Size;i++){
                double sample=.18*Math.Sin(2*Math.PI*100*i/48000)+.12*Math.Sin(2*Math.PI*6000*i/48000);
                spectrum.Push(sample,-sample);
            }
            spectrum.Measure(48000,levels);
            if(levels[2]<.55 || levels[15]<.5 || levels[8]>.05)return 2;
            for(int i=0;i<Spectrum.Size;i++)spectrum.Push(0,0);
            spectrum.Measure(48000,levels);
            if(levels.Any(value=>value!=0))return 3;
            using(var audio=new Playback()){audio.Read(0,18);return audio.Connected?0:4;}
        }
        bool first;using(var mutex=new Mutex(true,"Local\\HarborDesktopDock",out first)) {
            if(first){
                var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                using(var tools=new DesktopTools()){
                    var dock=new Dock();
                    app.MainWindow=dock;
                    app.Run(dock);
                }
            }
        }return 0;
    }
}














