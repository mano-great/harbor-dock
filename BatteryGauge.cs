using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

internal sealed class BatteryGauge : Window {
    readonly System.Windows.Shapes.Path water=new System.Windows.Shapes.Path();
    readonly System.Windows.Shapes.Path surfaceLine=new System.Windows.Shapes.Path{Stroke=new SolidColorBrush(Color.FromArgb(205,154,246,229)),StrokeThickness=.75};
    readonly TextBlock label=new TextBlock();
    readonly IconMotion response=new IconMotion("Battery water");
    const double W=66,H=21;
    int percent=-1;
    double phase,previousLift=-1;
    [StructLayout(LayoutKind.Explicit,Size=76)]
    struct PowerCapabilities {
        [FieldOffset(30)] internal byte SystemBatteriesPresent;
        [FieldOffset(31)] internal byte BatteriesAreShortTerm;
    }
    [DllImport("powrprof.dll")]
    [return:MarshalAs(UnmanagedType.U1)]
    static extern bool GetPwrCapabilities(out PowerCapabilities capabilities);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
    static SolidColorBrush Ink(byte r,byte g,byte b){return new SolidColorBrush(Color.FromRgb(r,g,b));}
    public BatteryGauge(){
        Title="Harbor Battery";Left=16;Top=16;Width=W+6;Height=H;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
        Background=Brushes.Transparent;ShowActivated=false;Focusable=false;ShowInTaskbar=false;Topmost=true;
        SourceInitialized+=delegate{
            var handle=new WindowInteropHelper(this).Handle;
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000020);
        };
        var canvas=new Canvas();
        var terminal=new Border{Width=2,Height=7,CornerRadius=new CornerRadius(2),Background=Ink(99,133,142)};
        Canvas.SetLeft(terminal,W+1);Canvas.SetTop(terminal,7);canvas.Children.Add(terminal);
        var face=new Grid{Width=W,Height=H,Background=Ink(18,27,40),Clip=new RectangleGeometry(new Rect(0,0,W,H),8,8)};
        water.Fill=new LinearGradientBrush(Color.FromRgb(60,183,177),Color.FromRgb(16,69,101),90);
        face.Children.Add(water);
        face.Children.Add(surfaceLine);
        label.HorizontalAlignment=HorizontalAlignment.Center;label.VerticalAlignment=VerticalAlignment.Center;
        label.FontFamily=new FontFamily("Segoe UI");label.FontWeight=FontWeights.SemiBold;label.FontSize=12;label.Foreground=Brushes.White;
        label.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,BlurRadius=2,ShadowDepth=.5,Opacity=.9};
        face.Children.Add(label);
        face.Children.Add(new Border{CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Ink(107,145,155)});
        canvas.Children.Add(face);Content=canvas;
    }
    internal static int ReadCharge(){
        PowerCapabilities caps;
        if(!GetPwrCapabilities(out caps) || caps.SystemBatteriesPresent==0 || caps.BatteriesAreShortTerm!=0)return -1;
        var power=Forms.SystemInformation.PowerStatus;
        return BatteryPercent(power.BatteryLifePercent,power.BatteryChargeStatus);
    }
    internal static int BatteryPercent(float fraction,Forms.BatteryChargeStatus status){
        return (status&Forms.BatteryChargeStatus.NoSystemBattery)==0 && fraction>=0 && fraction<=1
            ?(int)Math.Round(fraction*100):-1;
    }
    internal void SetCharge(int charge){
        if(charge==percent)return;
        percent=charge;
        label.Text=percent.ToString(CultureInfo.InvariantCulture)+"%";
        previousLift=-1;
    }
    internal void Update(double dt,double bass){
        double lift=response.Advance(bass,dt,false);
        if(lift<.02 && previousLift==0)return;
        previousLift=lift<.02?0:lift;
        phase=(phase+dt*(4+lift*.22))%(2*Math.PI);
        double fractionFilled=Math.Max(0,percent)/100.0;
        double surface=H*(1-fractionFilled);
        double amplitude=Math.Min(5,previousLift*.18);
        var shape=new StreamGeometry();
        var line=new StreamGeometry();
        using(var edge=line.Open())
        using(var g=shape.Open()){
            g.BeginFigure(new Point(0,H),true,true);
            for(int x=0;x<=W;x+=2){
                double angle=x/W*2*Math.PI;
                double wave=.73*Math.Sin(angle+phase)+.27*Math.Sin(2*angle-phase);
                var point=new Point(x,surface+amplitude*wave);
                g.LineTo(point,true,false);
                if(x==0)edge.BeginFigure(point,false,false);else edge.LineTo(point,true,false);
            }
            g.LineTo(new Point(W,H),true,false);
        }
        shape.Freeze();water.Data=shape;line.Freeze();surfaceLine.Data=line;
    }
}


