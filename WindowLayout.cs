using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

internal static class DesktopWindow {
    internal static readonly uint ThisProcess=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] internal static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] internal static extern int SetWindowLong(IntPtr window,int index,int value);
    [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out Shell.Rect rect,int size);

    internal static uint ProcessId(IntPtr window){uint id;GetWindowThreadProcessId(window,out id);return id;}

    internal static bool IsApp(IntPtr window){
        if(window==IntPtr.Zero || !Shell.IsWindowVisible(window) || IsIconic(window))return false;
        var process=ProcessId(window);
        if(process==0 || process==ThisProcess)return false;
        // Ordinary app windows have a caption or participate in the Windows app switcher.
        return (GetWindowLong(window,-16)&0x00c00000)!=0 || (GetWindowLong(window,-20)&0x40000)!=0;
    }
}

internal sealed class WindowLayoutHistory {
    [StructLayout(LayoutKind.Sequential)] struct Placement {
        internal int length,flags,show;
        internal Shell.Point minimized,maximized;
        internal Shell.Rect normal;
    }
    struct Saved {internal uint process;internal Placement placement;}
    readonly Dictionary<IntPtr,Saved> history=new Dictionary<IntPtr,Saved>();
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr window,ref Placement placement);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr window,ref Placement placement);

    internal bool CanArrange(IntPtr window){
        return DesktopWindow.IsApp(window) && (DesktopWindow.GetWindowLong(window,-16)&0x00040000)!=0;
    }

    internal bool Arrange(IntPtr window,Rect fraction){
        if(!CanArrange(window))return false;
        var placement=new Placement{length=Marshal.SizeOf(typeof(Placement))};
        if(!GetWindowPlacement(window,ref placement))return false;
        var previous=placement;
        var screen=Forms.Screen.FromHandle(window);
        var work=screen.WorkingArea;
        const int gap=8;
        // WINDOWPLACEMENT uses workspace coordinates for regular app windows.
        int x=screen.Bounds.Left+(int)(work.Width*fraction.X)+gap;
        int y=screen.Bounds.Top+(int)(work.Height*fraction.Y)+gap;
        int width=Math.Max(1,(int)(work.Width*fraction.Width)-2*gap);
        int height=Math.Max(1,(int)(work.Height*fraction.Height)-2*gap);
        placement.normal=new Shell.Rect{left=x,top=y,right=x+width,bottom=y+height};
        placement.flags=0;
        placement.show=1;
        if(!SetWindowPlacement(window,ref placement))return false;

        if(history.Count>=48){
            var dead=new List<IntPtr>();
            foreach(var saved in history)if(!DesktopWindow.IsWindow(saved.Key))dead.Add(saved.Key);
            foreach(var stale in dead)history.Remove(stale);
            if(history.Count>=48)history.Clear();
        }
        history[window]=new Saved{process=DesktopWindow.ProcessId(window),placement=previous};
        return true;
    }

    internal bool CanUndo(IntPtr window){
        Saved saved;
        return history.TryGetValue(window,out saved) && saved.process==DesktopWindow.ProcessId(window);
    }
    internal bool Undo(IntPtr window){
        if(!CanUndo(window))return false;
        var placement=history[window].placement;
        if(!SetWindowPlacement(window,ref placement))return false;
        history.Remove(window);
        return true;
    }
}

internal sealed class LayoutPanel : DesktopPanel {
    readonly TextBlock feedback=Caption("",12,Muted);
    readonly IntPtr target;
    readonly WindowLayoutHistory history;

    internal LayoutPanel(IntPtr target,WindowLayoutHistory history):base("Harbor Window Layouts",
        Math.Min(650,SystemParameters.WorkArea.Width-24),Math.Min(365,SystemParameters.WorkArea.Height-24)){
        this.target=target;this.history=history;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var layout=new DockPanel();
        var header=new DockPanel{Margin=new Thickness(4,0,4,12)};
        var undo=ToolButton("Undo last move",()=>Apply(()=>history.Undo(target)));
        undo.IsEnabled=history.CanUndo(target);
        DockPanel.SetDock(undo,System.Windows.Controls.Dock.Right);
        header.Children.Add(undo);
        var label=Caption("Window Layouts",23,Ink);
        label.FontWeight=FontWeights.SemiBold;
        header.Children.Add(label);
        DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
        layout.Children.Add(header);
        bool usable=history.CanArrange(target);
        feedback.Text=usable?"Choose a position for the active window.":"Open a resizable app window and try again.";
        feedback.Margin=new Thickness(4,10,0,0);
        DockPanel.SetDock(feedback,System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(feedback);
        var grid=new UniformGrid{Columns=4,IsEnabled=usable};
        grid.Children.Add(Tile("Left",new Rect(0,0,.5,1)));
        grid.Children.Add(Tile("Right",new Rect(.5,0,.5,1)));
        grid.Children.Add(Tile("Center",new Rect(.15,.1,.7,.8)));
        grid.Children.Add(Tile("Fill",new Rect(0,0,1,1)));
        grid.Children.Add(Tile("Top left",new Rect(0,0,.5,.5)));
        grid.Children.Add(Tile("Top right",new Rect(.5,0,.5,.5)));
        grid.Children.Add(Tile("Bottom left",new Rect(0,.5,.5,.5)));
        grid.Children.Add(Tile("Bottom right",new Rect(.5,.5,.5,.5)));
        layout.Children.Add(grid);
        var frame=Frame(layout);
        frame.Margin=new Thickness(4,4,4,12);
        Content=frame;
        Loaded+=delegate{
            if(AnimationsEnabled){
                Reveal(header,-7);
                for(int i=0;i<grid.Children.Count;i++)Reveal(grid.Children[i],8,i*13);
            }
            if(usable)grid.Children[0].Focus();
        };
    }

    Button Tile(string name,Rect fraction){
        const double width=66,height=36;
        var map=new Canvas{Width=width,Height=height,Margin=new Thickness(0,0,0,5),
            Background=new SolidColorBrush(Color.FromRgb(17,30,41))};
        var region=new Rectangle{RadiusX=3,RadiusY=3,Fill=Accent,
            Width=width*fraction.Width-4,Height=height*fraction.Height-4};
        Canvas.SetLeft(region,width*fraction.X+2);
        Canvas.SetTop(region,height*fraction.Y+2);
        map.Children.Add(region);
        var body=new StackPanel();
        body.Children.Add(map);
        var caption=Caption(name,12,Ink);
        caption.HorizontalAlignment=HorizontalAlignment.Center;
        body.Children.Add(caption);
        var button=ToolButton(body,()=>Apply(()=>history.Arrange(target,fraction)));
        button.Margin=new Thickness(3);
        System.Windows.Automation.AutomationProperties.SetName(button,name);
        return button;
    }

    void Apply(Func<bool> action){
        if(action())Dismiss();
        else feedback.Text="Windows could not move that window.";
    }
}

internal sealed class FocusShade : IDisposable {
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
    Window shade;
    Path mask;
    IntPtr foreground,handle;
    Drawing.Rectangle lastMonitor,lastCutout;
    bool shown;
    internal bool Enabled {get;private set;}

    internal FocusShade(){timer.Tick+=delegate {Update();};}

    internal void Toggle(){
        Enabled=!Enabled;
        if(Enabled){timer.Start();Update();}
        else {timer.Stop();Hide(true);}
    }

    void EnsureWindow(){
        if(shade!=null)return;
        mask=new Path{Fill=Brushes.Black};
        shade=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,ShowActivated=false,ShowInTaskbar=false,Focusable=false,Opacity=0,
            Content=new Canvas{Children={mask}},Width=1,Height=1};
        shade.SourceInitialized+=delegate {
            handle=new WindowInteropHelper(shade).Handle;
            Shell.MakeToolWindow(handle,true);
            const int exStyle=-20,clickThrough=0x20;
            DesktopWindow.SetWindowLong(handle,exStyle,DesktopWindow.GetWindowLong(handle,exStyle)|clickThrough);
        };
        shade.Closed+=delegate {shade=null;handle=IntPtr.Zero;shown=false;};
        shade.Show();
    }

    void Update(){
        IntPtr active=Shell.GetForegroundWindow();
        Shell.Rect bounds;
        if(!DesktopWindow.IsApp(active) || !Shell.GetWindowRect(active,out bounds)){Hide(false);return;}
        var area=Forms.Screen.FromHandle(active).WorkingArea;
        Shell.Rect visual;
        if(DesktopWindow.DwmGetWindowAttribute(active,9,out visual,Marshal.SizeOf(typeof(Shell.Rect)))==0)bounds=visual;
        var cutout=Drawing.Rectangle.Intersect(area,Drawing.Rectangle.FromLTRB(bounds.left,bounds.top,bounds.right,bounds.bottom));
        if(cutout.Width<=0 || cutout.Height<=0 || cutout==area){Hide(false);return;}
        EnsureWindow();
        var scale=PresentationSource.FromVisual(shade).CompositionTarget.TransformFromDevice;
        var size=scale.Transform(new Vector(area.Width,area.Height));
        if(shade.Width!=size.X || shade.Height!=size.Y){
            shade.Width=size.X;
            shade.Height=size.Y;
        }
        if(!shown || foreground!=active || lastMonitor!=area){
            // Keep the dimming layer above ordinary windows and below topmost tools.
            const uint noActivate=0x10,noOwnerZOrder=0x200;
            Shell.SetWindowPos(handle,IntPtr.Zero,area.Left,area.Top,area.Width,area.Height,noActivate|noOwnerZOrder);
        }
        if(!shown || lastMonitor!=area || lastCutout!=cutout){
            var topLeft=scale.Transform(new Vector(cutout.Left-area.Left,cutout.Top-area.Top));
            var bottomRight=scale.Transform(new Vector(cutout.Right-area.Left,cutout.Bottom-area.Top));
            mask.Data=new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0,0,size.X,size.Y)),
                new RectangleGeometry(new Rect(new Point(topLeft.X,topLeft.Y),new Point(bottomRight.X,bottomRight.Y))));
        }
        foreground=active;
        lastMonitor=area;
        lastCutout=cutout;
        if(!shown){
            Fade(.44,true);
            shown=true;
        }
    }

    void Hide(bool animate){
        if(!shown)return;
        shown=false;
        Fade(0,animate);
    }

    void Fade(double opacity,bool animate){
        if(animate && DesktopPanel.AnimationsEnabled)
            shade.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(opacity,TimeSpan.FromMilliseconds(165)));
        else{
            shade.BeginAnimation(UIElement.OpacityProperty,null);
            shade.Opacity=opacity;
        }
    }

    public void Dispose(){timer.Stop();if(shade!=null)shade.Close();}
}

