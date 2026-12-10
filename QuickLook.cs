using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class ExplorerSelection {
    internal static string Read(IntPtr target){
        if(target==IntPtr.Zero)return null;
        object shell=null, windows=null;
        try{
            var type=Type.GetTypeFromProgID("Shell.Application");
            if(type==null)return null;
            shell=Activator.CreateInstance(type);
            windows=((dynamic)shell).Windows();
            int count=((dynamic)windows).Count;
            for(int i=0;i<count;i++){
                object window=null, view=null, selected=null, item=null;
                try{
                    window=((dynamic)windows).Item(i);
                    if(window==null || new IntPtr((long)((dynamic)window).HWND)!=target)continue;
                    view=((dynamic)window).Document;
                    selected=((dynamic)view).SelectedItems();
                    if((int)((dynamic)selected).Count==0)return null;
                    item=((dynamic)selected).Item(0);
                    string path=((dynamic)item).Path;
                    return Path.IsPathRooted(path) ? path : null;
                }catch(COMException){}catch(Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
                finally{Release(item);Release(selected);Release(view);Release(window);}
            }
        }catch(COMException){}
        finally{Release(windows);Release(shell);}
        return null;
    }

    static void Release(object value){
        if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value);
    }
}

internal sealed class QuickLookPanel : DesktopPanel {
    readonly ContentControl preview=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch,
        VerticalContentAlignment=VerticalAlignment.Stretch};
    readonly TextBlock info=Caption("",13,Muted);
    readonly string path;
    bool closed;

    internal QuickLookPanel(string path):base("Harbor Quick Look",
        Math.Min(800,SystemParameters.WorkArea.Width-24),Math.Min(590,SystemParameters.WorkArea.Height-24)){
        this.path=path;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var layout=new DockPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,10)};
        var close=ToolButton("Close",Dismiss);
        DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);
        header.Children.Add(close);
        if(path!=null){
            var open=ToolButton("Open",OpenFile);
            open.Margin=new Thickness(0,0,6,0);
            DockPanel.SetDock(open,System.Windows.Controls.Dock.Right);
            header.Children.Add(open);
        }
        var name=path==null?"Quick Look":Path.GetFileName(path);
        var title=Caption(String.IsNullOrEmpty(name)?path:name,21,Ink);
        title.VerticalAlignment=VerticalAlignment.Center;
        header.Children.Add(title);
        DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
        layout.Children.Add(header);
        info.Margin=new Thickness(0,10,0,0);
        DockPanel.SetDock(info,System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(info);
        layout.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(13,22,31)),
            CornerRadius=new CornerRadius(10),Padding=new Thickness(10),Child=preview});
        var frame=Frame(layout);
        frame.Margin=new Thickness(4,4,4,10);
        Content=frame;
        Loaded+=delegate {
            if(AnimationsEnabled)Reveal(frame,10);
            if(path==null){
                preview.Content=Message("Select a file or folder in File Explorer and press Ctrl + Alt + P.");
                info.Text="In Harbor Search, select a result and press Ctrl + Space.";
            }else{
                preview.Content=Message("Loading preview…");
                LoadPreview();
            }
        };
        Closed+=delegate{closed=true;};
    }

    FrameworkElement Message(string message){
        return new TextBlock{Text=message,Foreground=Muted,FontSize=15,TextWrapping=TextWrapping.Wrap,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    }

    async void LoadPreview(){
        PreviewData data;
        try{data=await Task.Run(()=>PreviewData.Read(path));}
        catch(Exception ex){
            if(!closed)preview.Content=Message("Couldn’t read this preview. "+ex.Message);
            return;
        }
        if(closed)return;
        info.Text=data.Details;
        if(data.Image!=null){
            preview.Content=new Image{Source=data.Image,Stretch=Stretch.Uniform,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        }else if(data.Text!=null){
            preview.Content=new TextBox{Text=data.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=Ink,Background=Brushes.Transparent,
                BorderThickness=new Thickness(0),FontFamily=new FontFamily("Consolas"),FontSize=13};
        }else{
            preview.Content=Message("Preview is available for images, text files, and folders.");
        }
    }

    void OpenFile(){
        try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});Dismiss();}
        catch(System.ComponentModel.Win32Exception){info.Text="Couldn’t open the selected item.";}
    }

    sealed class PreviewData {
        static readonly string[] ImageTypes={".png",".jpg",".jpeg",".gif",".bmp",".tiff",".tif",".ico"};
        static readonly string[] TextTypes={".txt",".md",".csv",".tsv",".json",".xml",".log",".ini",".yaml",".yml",".cs",".js",".py",".html",".css"};
        internal BitmapSource Image;
        internal string Text,Details;

        internal static PreviewData Read(string path){
            if(Directory.Exists(path)){
                var items=new DirectoryInfo(path).EnumerateFileSystemInfos().Take(51).ToList();
                var names=items.Take(50).Select(item=>item.Name).ToArray();
                return new PreviewData{Text=names.Length==0?"Empty folder":String.Join(Environment.NewLine,names),
                    Details=items.Count>50?"Folder · first 50 items":"Folder · "+items.Count+" items"};
            }
            var file=new FileInfo(path);
            var data=new PreviewData{Details=String.Format("{0:N0} KB   ·   Modified {1:g}",Math.Max(1,file.Length/1024.0),file.LastWriteTime)};
            var extension=file.Extension.ToLowerInvariant();
            if(ImageTypes.Contains(extension) && file.Length<=32L*1024*1024){
                using(var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    var image=new BitmapImage();
                    image.BeginInit();
                    image.CacheOption=BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth=960;
                    image.StreamSource=stream;
                    image.EndInit();
                    image.Freeze();
                    data.Image=image;
                }
            }else if(TextTypes.Contains(extension)){
                using(var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream)){
                    var buffer=new char[48000];
                    int read=reader.ReadBlock(buffer,0,buffer.Length);
                    data.Text=read==0?"Empty file":new String(buffer,0,read);
                    if(!reader.EndOfStream)data.Text+=Environment.NewLine+"… Preview truncated";
                }
            }
            return data;
        }
    }
}

internal sealed class HubAction {
    internal readonly string Name,Description,Key;
    internal readonly Action Run;
    internal HubAction(string name,string description,string key,Action run){
        Name=name;Description=description;Key=key;Run=run;
    }
}

internal sealed class DesktopHub : DesktopPanel {
    internal DesktopHub(HubAction[] actions):base("Harbor Desktop",Math.Min(660,SystemParameters.WorkArea.Width-24),420){
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var content=new DockPanel();
        var header=new DockPanel{Margin=new Thickness(5,2,5,14)};
        var toggle=AnimationOption();
        DockPanel.SetDock(toggle,System.Windows.Controls.Dock.Right);
        header.Children.Add(toggle);
        var label=Caption("Harbor Desktop",26,Ink);
        label.FontWeight=FontWeights.SemiBold;
        header.Children.Add(label);
        DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
        content.Children.Add(header);
        var cards=new UniformGrid{Columns=2};
        content.Children.Add(cards);
        foreach(var tool in actions){
            var text=new StackPanel();
            var name=Caption(tool.Name,17,Ink);
            name.FontWeight=FontWeights.SemiBold;
            text.Children.Add(name);
            var help=Caption(tool.Description,12,Muted);
            help.Margin=new Thickness(0,2,0,7);
            text.Children.Add(help);
            text.Children.Add(Caption(tool.Key,11,Accent));
            var button=ToolButton(text,tool.Run);
            button.Margin=new Thickness(4);
            button.HorizontalContentAlignment=HorizontalAlignment.Left;
            cards.Children.Add(button);
        }
        var frame=Frame(content);
        frame.Margin=new Thickness(4,4,4,10);
        Content=frame;
        Loaded+=delegate{
            if(AnimationsEnabled){
                for(int i=0;i<cards.Children.Count;i++)Reveal(cards.Children[i],9,i*25);
            }
            if(cards.Children.Count>0)cards.Children[0].Focus();
        };
    }
}

