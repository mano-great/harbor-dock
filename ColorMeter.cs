using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed class ColorMeter : DesktopPanel {
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
    readonly SolidColorBrush color=new SolidColorBrush(Colors.Transparent);
    readonly TextBlock hex=Caption("—",30,Ink);
    readonly TextBlock rgb=Caption("",13,Muted);
    readonly TextBlock status=Caption("Move the pointer. Space freezes the sample.",12,Muted);
    readonly CheckBox hold=new CheckBox{Content="Freeze",Foreground=Ink,VerticalAlignment=VerticalAlignment.Center};
    readonly Button copy;
    uint sample=uint.MaxValue;

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);

    internal ColorMeter():base("Harbor Color Meter",386,258){
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var content=new StackPanel();
        var title=Caption("Color Meter",21,Ink);
        title.FontWeight=FontWeights.SemiBold;
        content.Children.Add(title);
        var value=new DockPanel{Margin=new Thickness(0,13,0,14)};
        var swatch=new Border{Width=82,Height=76,Background=color,CornerRadius=new CornerRadius(10),
            BorderThickness=new Thickness(1),BorderBrush=Muted,Margin=new Thickness(0,0,16,0)};
        value.Children.Add(swatch);
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(hex);
        label.Children.Add(rgb);
        value.Children.Add(label);
        content.Children.Add(value);
        var actions=new DockPanel();
        copy=ToolButton("Copy hex",Copy);
        copy.IsEnabled=false;
        DockPanel.SetDock(copy,System.Windows.Controls.Dock.Right);
        actions.Children.Add(copy);
        actions.Children.Add(hold);
        content.Children.Add(actions);
        status.Margin=new Thickness(0,12,0,0);
        content.Children.Add(status);
        var frame=Frame(content);
        frame.Margin=new Thickness(4,4,4,10);
        Content=frame;

        hold.Checked+=delegate {status.Text="Sample frozen. Space resumes sampling.";};
        hold.Unchecked+=delegate {status.Text="Move the pointer. Space freezes the sample.";};
        timer.Tick+=delegate {ReadColor();};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Space){hold.IsChecked=hold.IsChecked!=true;e.Handled=true;}
            if(e.Key==Key.Enter){Copy();e.Handled=true;}
        };
        Loaded+=delegate{if(AnimationsEnabled)Reveal(frame,10);ReadColor();timer.Start();};
        Closed+=delegate{timer.Stop();};
    }

    void ReadColor(){
        if(hold.IsChecked==true)return;
        Shell.Point p;
        if(!Shell.GetCursorPos(out p))return;
        var local=PointFromScreen(new Point(p.x,p.y));
        if(new Rect(0,0,ActualWidth,ActualHeight).Contains(local))return;
        IntPtr dc=GetDC(IntPtr.Zero);
        if(dc==IntPtr.Zero)return;
        uint result;
        try{result=GetPixel(dc,p.x,p.y);}
        finally{ReleaseDC(IntPtr.Zero,dc);}
        if(result==uint.MaxValue || result==sample)return;
        sample=result;
        byte r=(byte)sample,g=(byte)(sample>>8),b=(byte)(sample>>16);
        color.Color=Color.FromRgb(r,g,b);
        hex.Text=String.Format("#{0:X2}{1:X2}{2:X2}",r,g,b);
        rgb.Text=String.Format("RGB  {0}, {1}, {2}",r,g,b);
        copy.IsEnabled=true;
    }

    void Copy(){
        if(sample==uint.MaxValue)return;
        try{Clipboard.SetText(hex.Text);status.Text="Copied "+hex.Text;}
        catch(ExternalException){status.Text="Clipboard is busy. Try again.";}
    }
}

