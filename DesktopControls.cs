using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

internal sealed class EdgeSlide {
    readonly FrameworkElement content;
    readonly TranslateTransform offset;
    readonly double travel;
    double progress;

    internal EdgeSlide(FrameworkElement content, double travel) {
        this.content = content;
        this.travel = travel;
        content.RenderTransform = offset = new TranslateTransform(0, travel);
        content.IsHitTestVisible = false;
        content.Visibility = Visibility.Hidden;
    }

    internal bool Interactive { get { return content.IsHitTestVisible; } }
    internal bool Visible { get { return progress > 0; } }

    internal void Update(bool show, bool hideImmediately, double dt) {
        double previous = progress;
        progress = hideImmediately ? 0 : show ? Math.Min(1, progress + dt / .13) : Math.Max(0, progress - dt / .18);
        if (progress == previous) return;

        // Ease both directions. Reversing starts from the current position.
        double eased = progress * progress * (3 - 2 * progress);
        offset.Y = travel * (1 - eased);
        content.Visibility = progress > 0 ? Visibility.Visible : Visibility.Hidden;
        content.IsHitTestVisible = progress >= .7;
    }
}

internal sealed class DesktopControls : Window {
    const double PanelWidth = 188;
    const double TopMargin = 9;
    readonly EdgeSlide slide;
    readonly bool traySide;
    bool pointerHeld;
    bool waitForExit;

    internal DesktopControls(Action<Shell.Point> openTray = null) {
        traySide = openTray != null;
        Title = traySide ? "Harbor System Tray" : "Harbor Desktops";
        Width = traySide ? PanelWidth : 270;
        Height = 52;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        SourceInitialized += delegate { Shell.MakeToolWindow(new WindowInteropHelper(this).Handle, true); };

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (traySide) {
            row.Children.Add(ActionButton("⌃", "Show hidden system tray icons", 34, 19, () => {
                var anchor = PointToScreen(new Point(0, Height));
                openTray(new Shell.Point { x = (int)anchor.X, y = (int)anchor.Y });
            }));
            row.Children.Add(ActionButton("Quick Settings  ↗", "Open Windows Quick Settings (Windows + A)", 118, 13, Shell.OpenQuickSettings));
        } else {
            row.Children.Add(ActionButton("Show desktop", "Show desktop or restore windows (Windows + D)", 90, 12, Shell.ShowDesktop));
            row.Children.Add(ActionButton("▣  Desktops", "Open Task View (Windows + Tab)", 111, 13, () => Shell.OpenDesktops(false)));
            row.Children.Add(ActionButton("+", "New desktop (Windows + Ctrl + D)", 42, 19, () => Shell.OpenDesktops(true)));
        }
        var pill = new Border {
            Margin = new Thickness(0, TopMargin, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(5, 4, 5, 4),
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(135, 213, 228, 246)),
            Background = new LinearGradientBrush(Color.FromArgb(238, 60, 69, 85), Color.FromArgb(249, 29, 34, 45), 90),
            Child = row
        };
        var layout = new Grid { ClipToBounds = true };
        layout.Children.Add(pill);
        Content = layout;
        slide = new EdgeSlide(pill, -Height);
    }

    Button ActionButton(string text, string label, double width, double fontSize, Action action) {
        var button = new Button {
            Content = text, ToolTip = label, Width = width, Height = 30, Margin = new Thickness(2, 0, 2, 0),
            Foreground = Brushes.White, FontSize = fontSize, Focusable = false,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        var bubble = new FrameworkElementFactory(typeof(Border));
        bubble.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bubble.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        bubble.Name = "Bubble";
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bubble.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = bubble };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)), "Bubble"));
        template.Triggers.Add(hover);
        button.Template = template;
        AutomationProperties.SetName(button, label);
        button.Click += delegate {
            waitForExit = true;
            pointerHeld = false;
            slide.Update(false, true, 0);
            action();
        };
        return button;
    }

    internal void Place(bool hasBattery = false) {
        double left = traySide ? (hasBattery ? 98 : 12) : SystemParameters.PrimaryScreenWidth - Width - 12;
        if (Left != left) Left = left;
        if (Top != 0) Top = 0;
    }

    internal void TrackPointer(Shell.Point cursor, System.Drawing.Rectangle screen, bool fullscreen) {
        Point local = PointFromScreen(new Point(cursor.x, cursor.y));
        bool insideRow = traySide ? cursor.x >= screen.Left && local.X <= Width + 5 : local.X >= -5 && cursor.x < screen.Right;
        bool nearPanel = insideRow && local.Y >= 0 && local.Y < Height + 6;
        if (!nearPanel) waitForExit = false;
        bool atEdge = nearPanel && cursor.y <= screen.Top + 2;
        pointerHeld = !fullscreen && !waitForExit && (atEdge || (pointerHeld && nearPanel));
    }

    internal void Update(bool fullscreen, double dt) {
        if (fullscreen) pointerHeld = false;
        slide.Update(pointerHeld, fullscreen, dt);
    }
}

