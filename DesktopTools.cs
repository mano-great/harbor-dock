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
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal sealed class DesktopTools : IDisposable {
    enum Tool { Search=1, Overview, QuickLook, Layouts, Focus, Hub, Color }
    const int HotkeyMessage=0x0312;
    const uint CtrlAltNoRepeat=0x4003;
    readonly HwndSource source;
    readonly HashSet<Tool> registered=new HashSet<Tool>();
    readonly FocusShade focus=new FocusShade();
    readonly WindowLayoutHistory layouts=new WindowLayoutHistory();
    Window active;
    Tool activeTool;
    IntPtr target;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);

    internal DesktopTools() {
        source=new HwndSource(new HwndSourceParameters("Harbor Desktop Shortcuts"){WindowStyle=unchecked((int)0x80000000)});
        source.AddHook(OnMessage);
        Bind(Tool.Search,0x20);
        Bind(Tool.Overview,'O');
        Bind(Tool.QuickLook,'P');
        Bind(Tool.Layouts,'L');
        Bind(Tool.Focus,'F');
        Bind(Tool.Hub,'H');
        Bind(Tool.Color,'C');
    }

    void Bind(Tool tool,uint key){
        if(RegisterHotKey(source.Handle,(int)tool,CtrlAltNoRepeat,key))registered.Add(tool);
        else Trace.TraceWarning("Harbor Desktop shortcut for {0} could not be registered.",tool);
    }

    IntPtr OnMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled) {
        if(message!=HotkeyMessage)return IntPtr.Zero;
        var tool=(Tool)wParam.ToInt32();
        if(!registered.Contains(tool))return IntPtr.Zero;
        handled=true;
        if(active==null)target=Shell.GetForegroundWindow();
        if(active!=null && tool==activeTool){active.Close();return IntPtr.Zero;}
        Open(tool);
        return IntPtr.Zero;
    }

    string Shortcut(Tool tool,string key){
        return registered.Contains(tool)?"Ctrl + Alt + "+key:"Shortcut unavailable";
    }

    void Open(Tool tool,string previewPath=null){
        if(active!=null)active.Close();
        if(tool==Tool.Focus){focus.Toggle();return;}

        Window window;
        switch(tool){
            case Tool.Search: window=new HarborSearch(path=>Open(Tool.QuickLook,path));break;
            case Tool.Overview: window=new WindowOverview();break;
            case Tool.QuickLook: window=new QuickLookPanel(previewPath??ExplorerSelection.Read(target));break;
            case Tool.Layouts: window=new LayoutPanel(target,layouts);break;
            case Tool.Color: window=new ColorMeter();break;
            default:
                window=new DesktopHub(new[]{
                    new HubAction("Search","Find apps and files",Shortcut(Tool.Search,"Space"),()=>Open(Tool.Search)),
                    new HubAction("Window Overview","Switch using live previews",Shortcut(Tool.Overview,"O"),()=>Open(Tool.Overview)),
                    new HubAction("Quick Look","Preview the selected file",Shortcut(Tool.QuickLook,"P"),()=>Open(Tool.QuickLook)),
                    new HubAction("Window Layouts","Arrange the active window",Shortcut(Tool.Layouts,"L"),()=>Open(Tool.Layouts)),
                    new HubAction("Focus Mode",focus.Enabled?"Turn off dimming":"Dim around the active window",Shortcut(Tool.Focus,"F"),()=>Open(Tool.Focus)),
                    new HubAction("Color Meter","Sample any pixel on screen",Shortcut(Tool.Color,"C"),()=>Open(Tool.Color))
                });break;
        }
        active=window;
        activeTool=tool;
        window.Closed+=delegate {if(active==window)active=null;};
        window.Show();
        window.Activate();
    }

    public void Dispose() {
        if(active!=null)active.Close();
        focus.Dispose();
        foreach(var tool in registered)UnregisterHotKey(source.Handle,(int)tool);
        source.Dispose();
    }
}

internal abstract class DesktopPanel : Window {
    const string Preferences=@"Software\HarborDock\DesktopTools";
    bool closing;
    protected static readonly Brush Ink=new SolidColorBrush(Color.FromRgb(238,244,248));
    protected static readonly Brush Muted=new SolidColorBrush(Color.FromRgb(164,184,199));
    protected static readonly Brush Accent=new SolidColorBrush(Color.FromRgb(147,240,208));
    protected static readonly Brush Surface=new SolidColorBrush(Color.FromRgb(22,32,44));
    protected static readonly Brush Selected=new SolidColorBrush(Color.FromRgb(38,65,73));

    protected DesktopPanel(string title,double width,double height) {
        Title=title;
        Width=width;
        Height=height;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        Topmost=true;
        Background=Surface;
        Foreground=Ink;
        FontFamily=new FontFamily("Segoe UI");
        Closing+=delegate {closing=true;};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;Dismiss();}
        };
        Deactivated+=delegate {if(IsLoaded && IsVisible)Dismiss();};
    }

    protected void Dismiss(){if(!closing)Close();}

    protected static TextBlock Caption(string value,double size,Brush color) {
        return new TextBlock{Text=value,FontSize=size,Foreground=color,TextTrimming=TextTrimming.CharacterEllipsis};
    }

    protected static Border Frame(UIElement content) {
        return new Border {
            Background=Surface,BorderBrush=new SolidColorBrush(Color.FromRgb(72,96,112)),
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(18),Child=content
        };
    }

    protected static Button ToolButton(object content,Action action) {
        var button=new Button {
            Content=content,Foreground=Ink,Background=Selected,BorderBrush=Brushes.Transparent,
            Padding=new Thickness(11,6,11,6),Cursor=Cursors.Hand
        };
        button.Click+=delegate {action();};
        return button;
    }

    internal static bool AnimationsEnabled {
        get {
            using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Preferences))
                return key==null || !Equals(key.GetValue("Animations"),0);
        }
    }

    protected static CheckBox AnimationOption() {
        var option=new CheckBox{Content="Animations",IsChecked=AnimationsEnabled,Foreground=Muted,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,10,0)};
        option.Click+=delegate{
            using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Preferences))
                key.SetValue("Animations",option.IsChecked==true?1:0,Microsoft.Win32.RegistryValueKind.DWord);
        };
        return option;
    }

    protected static void Reveal(UIElement element,double offset,int delay=0) {
        var duration=TimeSpan.FromMilliseconds(170);
        var easing=new CubicEase{EasingMode=EasingMode.EaseOut};
        var start=TimeSpan.FromMilliseconds(delay);
        var move=new TranslateTransform();
        element.RenderTransform=move;
        move.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(offset,0,duration){BeginTime=start,EasingFunction=easing});
        element.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,duration){BeginTime=start,EasingFunction=easing});
    }
}

internal sealed class HarborSearch : DesktopPanel {
    readonly Action<string> preview;
    readonly TextBox input;
    readonly ListBox results;
    readonly TextBlock status;
    readonly CancellationTokenSource cancel=new CancellationTokenSource();
    List<SearchItem> index=new List<SearchItem>();
    bool reading=true, indexFailed;

    internal HarborSearch(Action<string> preview) : base("Harbor Search",Math.Min(660,SystemParameters.WorkArea.Width-24),390) {
        this.preview=preview;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var layout=new DockPanel();
        var heading=new DockPanel();
        var preference=AnimationOption();
        DockPanel.SetDock(preference,System.Windows.Controls.Dock.Right);
        heading.Children.Add(preference);
        var title=Caption("Harbor Search",15,Accent);
        title.FontWeight=FontWeights.SemiBold;
        heading.Children.Add(title);
        DockPanel.SetDock(heading,System.Windows.Controls.Dock.Top);
        layout.Children.Add(heading);
        input=new TextBox{
            FontSize=23,Foreground=Ink,Background=new SolidColorBrush(Color.FromRgb(12,21,31)),
            BorderBrush=new SolidColorBrush(Color.FromRgb(87,126,140)),BorderThickness=new Thickness(1),
            CaretBrush=Ink,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,10,0,8)
        };
        System.Windows.Automation.AutomationProperties.SetName(input,"Search apps and files");
        DockPanel.SetDock(input,System.Windows.Controls.Dock.Top);
        layout.Children.Add(input);
        status=Caption("Finding apps and files…",12,Muted);
        status.Margin=new Thickness(2,9,0,0);
        DockPanel.SetDock(status,System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(status);
        results=new ListBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),ItemTemplate=ResultTemplate()};
        results.ItemContainerStyle=ResultStyle();
        layout.Children.Add(results);
        var frame=Frame(layout);
        frame.Margin=new Thickness(4,4,4,12);
        Content=frame;
        input.TextChanged+=delegate {RefreshResults();};
        PreviewKeyDown+=OnSearchKey;
        results.PreviewMouseDoubleClick+=delegate(object sender,MouseButtonEventArgs e){
            if(ItemsControl.ContainerFromElement(results,e.OriginalSource as DependencyObject)!=null)OpenSelection();
        };
        Loaded+=delegate {if(AnimationsEnabled)Reveal(frame,-8);input.Focus();LoadIndex();};
        Closed+=delegate {if(reading)cancel.Cancel();};
    }

    async void LoadIndex() {
        var token=cancel.Token;
        try {
            var found=await Task.Run(()=>SearchItem.Read(token),token);
            if(token.IsCancellationRequested)return;
            index=found;
        }catch(OperationCanceledException){return;}
        catch(IOException){indexFailed=true;}
        catch(UnauthorizedAccessException){indexFailed=true;}
        catch(System.Security.SecurityException){indexFailed=true;}
        finally{reading=false;cancel.Dispose();}
        if(token.IsCancellationRequested)return;
        RefreshResults();
    }

    void RefreshResults() {
        string query=input.Text.Trim();
        string[] terms=query.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        var matches=index.Where(item=>terms.All(term=>item.Name.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0))
            .OrderBy(item=>item.Name.Equals(query,StringComparison.CurrentCultureIgnoreCase)?0:
                item.Name.StartsWith(query,StringComparison.CurrentCultureIgnoreCase)?1:2)
            .ThenBy(item=>item.Kind=="APP"?0:item.Kind=="FOLDER"?1:2)
            .ThenBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).Take(18).ToList();
        results.ItemsSource=matches;
        if(matches.Count>0)results.SelectedIndex=0;
        status.Text=reading?"Finding apps and files…":indexFailed?"Couldn’t read the search folders.":
            matches.Count==0?"No matches. Try another name.":"↑ ↓ Select     Enter Open     Ctrl + Space Preview";
    }

    void OnSearchKey(object sender,KeyEventArgs e) {
        if(e.Key==Key.Space && Keyboard.Modifiers==ModifierKeys.Control){
            var entry=results.SelectedItem as SearchItem;
            if(entry!=null){e.Handled=true;preview(entry.Path);}
            return;
        }
        if(e.Key==Key.Enter){e.Handled=true;OpenSelection();return;}
        if((e.Key!=Key.Down && e.Key!=Key.Up) || results.Items.Count==0)return;
        int next=results.SelectedIndex+(e.Key==Key.Down?1:-1);
        results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,next));
        results.ScrollIntoView(results.SelectedItem);
        e.Handled=true;
    }

    void OpenSelection() {
        var entry=results.SelectedItem as SearchItem;
        if(entry==null)return;
        try{
            Process.Start(new ProcessStartInfo(entry.Path){UseShellExecute=true});
            Dismiss();
        }catch(System.ComponentModel.Win32Exception){
            status.Text="Couldn’t open "+entry.Name+".";
        }
    }

    static DataTemplate ResultTemplate() {
        var row=new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(FrameworkElement.MarginProperty,new Thickness(10,5,10,5));
        var kind=new FrameworkElementFactory(typeof(TextBlock));
        kind.SetBinding(TextBlock.TextProperty,new Binding("Kind"));
        kind.SetValue(FrameworkElement.WidthProperty,66.0);
        kind.SetValue(TextBlock.ForegroundProperty,Accent);
        kind.SetValue(TextBlock.FontSizeProperty,10.0);
        kind.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        row.AppendChild(kind);
        var name=new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty,new Binding("Name"));
        name.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Path"));
        name.SetValue(TextBlock.ForegroundProperty,Ink);
        name.SetValue(TextBlock.FontSizeProperty,14.0);
        name.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
        row.AppendChild(name);
        return new DataTemplate{VisualTree=row};
    }

    static Style ResultStyle() {
        var style=new Style(typeof(ListBoxItem));
        var tile=new FrameworkElementFactory(typeof(Border));
        tile.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
        tile.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        tile.Name="Row";
        tile.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template=new ControlTemplate(typeof(ListBoxItem)){VisualTree=tile};
        var selection=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};
        selection.Setters.Add(new Setter(Border.BackgroundProperty,Selected,"Row"));
        template.Triggers.Add(selection);
        style.Setters.Add(new Setter(TemplateProperty,template));
        return style;
    }
}

internal sealed class SearchItem {
    public string Name {get;private set;}
    public string Kind {get;private set;}
    public string Path {get;private set;}

    internal static List<SearchItem> Read(CancellationToken stop) {
        var items=new List<SearchItem>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms})
            ReadFolder(Environment.GetFolderPath(folder),true,5,2000,items,seen,stop);
        foreach(var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            KnownDownloads()})
            ReadFolder(root,false,3,2500,items,seen,stop);
        return items;
    }

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id,uint flags,IntPtr token,out IntPtr path);
    static string KnownDownloads(){
        var id=new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr path;
        int result=SHGetKnownFolderPath(ref id,0x4000,IntPtr.Zero,out path);
        try{return result==0?Marshal.PtrToStringUni(path):null;}
        finally{if(path!=IntPtr.Zero)Marshal.FreeCoTaskMem(path);}
    }

    static void ReadFolder(string root,bool apps,int maxDepth,int budget,List<SearchItem> results,HashSet<string> seen,CancellationToken stop) {
        if(String.IsNullOrEmpty(root))return;
        var folders=new Queue<Tuple<string,int>>();
        folders.Enqueue(Tuple.Create(root,0));
        while(folders.Count>0 && budget>0){
            var folder=folders.Dequeue();
            try{
                foreach(var file in new DirectoryInfo(folder.Item1).EnumerateFileSystemInfos()){
                    stop.ThrowIfCancellationRequested();
                    if(--budget<0)break;
                    var flags=file.Attributes;
                    if((flags&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                    bool directory=(flags&FileAttributes.Directory)!=0;
                    if(directory && folder.Item2<maxDepth && (flags&FileAttributes.ReparsePoint)==0)
                        folders.Enqueue(Tuple.Create(file.FullName,folder.Item2+1));
                    bool shortcut=file.Extension.Equals(".lnk",StringComparison.OrdinalIgnoreCase) ||
                        file.Extension.Equals(".url",StringComparison.OrdinalIgnoreCase) ||
                        file.Extension.Equals(".appref-ms",StringComparison.OrdinalIgnoreCase);
                    if(apps && (directory || !shortcut))continue;
                    if(!seen.Add(file.FullName))continue;
                    results.Add(new SearchItem{Path=file.FullName,Name=shortcut?System.IO.Path.GetFileNameWithoutExtension(file.Name):file.Name,
                        Kind=apps || shortcut?"APP":directory?"FOLDER":"FILE"});
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        }
    }
}

internal sealed class WindowOverview : DesktopPanel {
    sealed class Card {
        internal AppWindow App;
        internal Button Button;
        internal Border Preview;
        internal IntPtr Thumbnail;
    }
    readonly List<AppWindow> windows;
    readonly List<Card> visible=new List<Card>();
    readonly UniformGrid grid;
    readonly TextBlock pageLabel;
    readonly Button previous,next;
    readonly Stopwatch transition=new Stopwatch();
    readonly int pageSize,columns;
    int page;

    internal WindowOverview() : base("Harbor Window Overview",
        Math.Min(1110,SystemParameters.WorkArea.Width-28),Math.Min(710,SystemParameters.WorkArea.Height-28)) {
        windows=AppWindow.Read(null);
        columns=Width>=850?3:Width>=500?2:1;
        pageSize=columns*(Height>=620?3:Height>=390?2:1);
        var layout=new DockPanel();
        var heading=new DockPanel{Margin=new Thickness(3,0,3,14)};
        var close=Action("Close",Dismiss);
        DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);
        heading.Children.Add(close);
        var preference=AnimationOption();
        DockPanel.SetDock(preference,System.Windows.Controls.Dock.Right);
        heading.Children.Add(preference);
        var title=Caption("Window Overview",25,Ink);
        title.FontWeight=FontWeights.SemiBold;
        heading.Children.Add(title);
        DockPanel.SetDock(heading,System.Windows.Controls.Dock.Top);
        layout.Children.Add(heading);

        var footer=new DockPanel{Margin=new Thickness(3,12,3,0)};
        next=Action("Next ›",()=>ChangePage(1));
        previous=Action("‹ Previous",()=>ChangePage(-1));
        foreach(var button in new[]{next,previous}){
            DockPanel.SetDock(button,System.Windows.Controls.Dock.Right);
            footer.Children.Add(button);
        }
        pageLabel=Caption("",13,Muted);
        pageLabel.VerticalAlignment=VerticalAlignment.Center;
        footer.Children.Add(pageLabel);
        DockPanel.SetDock(footer,System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(footer);

        grid=new UniformGrid{Columns=columns};
        KeyboardNavigation.SetDirectionalNavigation(grid,KeyboardNavigationMode.Contained);
        layout.Children.Add(grid);
        Content=Frame(layout);
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.PageUp || e.Key==Key.PageDown){
                e.Handled=true;
                ChangePage(e.Key==Key.PageUp?-1:1);
            }
        };
        ContentRendered+=delegate {if(grid.Children.Count==0)BuildPage();};
        Closed+=delegate {ClearPreviews();};
    }

    static Button Action(string label,Action command){
        var button=new Button{Content=label,Foreground=Ink,Background=Selected,BorderBrush=Brushes.Transparent,
            Padding=new Thickness(11,4,11,4),Margin=new Thickness(4,0,0,0)};
        button.Click+=delegate{command();};
        return button;
    }

    void ChangePage(int direction){
        int last=Math.Max(0,(windows.Count-1)/pageSize);
        int updated=Math.Max(0,Math.Min(last,page+direction));
        if(updated==page)return;
        page=updated;
        BuildPage();
    }

    void BuildPage(){
        ClearPreviews();
        grid.Children.Clear();
        previous.IsEnabled=page>0;
        next.IsEnabled=(page+1)*pageSize<windows.Count;
        previous.Visibility=next.Visibility=windows.Count>pageSize?Visibility.Visible:Visibility.Collapsed;
        pageLabel.Text=windows.Count>pageSize?String.Format("Page {0} of {1}   ·   Page Up / Page Down",page+1,(windows.Count-1)/pageSize+1):
            "Select a window to switch to it";
        if(windows.Count==0){
            grid.Children.Add(Caption("No open windows on this desktop.",17,Muted));
            return;
        }
        foreach(var app in windows.Skip(page*pageSize).Take(pageSize)){
            var card=new Card{App=app};
            var stack=new DockPanel();
            var name=Caption(app.Title,13,Ink);
            name.Margin=new Thickness(3,0,3,6);
            DockPanel.SetDock(name,System.Windows.Controls.Dock.Top);
            stack.Children.Add(name);
            card.Preview=new Border{Background=new SolidColorBrush(Color.FromRgb(14,23,32))};
            stack.Children.Add(card.Preview);
            card.Button=new Button{Content=stack,ToolTip=app.Title,Margin=new Thickness(4),Padding=new Thickness(8),
                Background=Selected,BorderBrush=Brushes.Transparent,Cursor=Cursors.Hand,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            System.Windows.Automation.AutomationProperties.SetName(card.Button,app.Title);
            card.Button.Click+=delegate {card.App.Activate();Dismiss();};
            grid.Children.Add(card.Button);
            visible.Add(card);
        }
        UpdateLayout();
        bool animated=AnimationsEnabled;
        for(int i=0;i<visible.Count;i++){
            var card=visible[i];
            card.Thumbnail=WindowPreview.RegisterThumbnail(this,card.App.Handle);
            if(card.Thumbnail==IntPtr.Zero){
                var unavailable=Caption("Preview unavailable",12,Muted);
                unavailable.HorizontalAlignment=HorizontalAlignment.Center;
                unavailable.VerticalAlignment=VerticalAlignment.Center;
                card.Preview.Child=unavailable;
            }
            if(animated)Reveal(card.Button,8,i*15);
        }
        visible[0].Button.Focus();
        transition.Restart();
        DrawPreviews(this,EventArgs.Empty);
        if(animated)CompositionTarget.Rendering+=DrawPreviews;
    }

    void DrawPreviews(object sender,EventArgs args){
        foreach(var card in visible)
            if(card.Thumbnail!=IntPtr.Zero)
                WindowPreview.PositionThumbnail(this,card.Thumbnail,card.Preview,(byte)(255*card.Button.Opacity));
        if(transition.ElapsedMilliseconds>=320)CompositionTarget.Rendering-=DrawPreviews;
    }

    void ClearPreviews(){
        CompositionTarget.Rendering-=DrawPreviews;
        foreach(var card in visible)
            if(card.Thumbnail!=IntPtr.Zero)WindowPreview.ReleaseThumbnail(card.Thumbnail);
        visible.Clear();
    }
}

