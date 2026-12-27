using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

// A short-lived, non-activating destination for one internal drag. The owner
// closes the strip after DoDragDrop returns, then invokes Pending outside OLE.
internal sealed class QuickDrop : Window
{
    enum Target { Desktop, Create, Pin }
    readonly string[] paths;
    readonly string format, payload;
    readonly bool canReturn, preview;
    readonly Box pinnedBox;
    bool executed;
    public Action Pending { get; private set; }
    public IntPtr Hwnd { get { return new WindowInteropHelper(this).Handle; } }

    public QuickDrop(string[] paths, string format, bool canReturn, bool canPin, bool preview=false)
    {
        this.paths = paths == null ? new string[0] : (string[])paths.Clone();
        this.format = format;
        this.canReturn = canReturn;
        this.preview = preview;
        payload = String.Join("\n", this.paths);
        if (canPin && Desk.Data != null)
            pinnedBox = Desk.Data.Boxes.FirstOrDefault(b => b.Frequent);

        Title = "Vesperfold · 拖放整理";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        ShowActivated = ShowInTaskbar = Topmost = Focusable = false;
        Background = Brushes.Transparent;
        FontFamily = Art.Face;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        if (!preview) SourceInitialized += delegate { NativeLayer.Prepare(this); };

        var row = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(8,7,8,7) };
        var badge = new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(6,0,10,0), IsHitTestVisible=false };
        for (int i=0; i<3; i++)
            badge.Children.Add(new Border { Width=2.6, Height=12, Margin=new Thickness(0,0,2,0),
                Background=Art.Solid(i==0 ? Lab.Orange : Art.Muted), RenderTransform=new SkewTransform(-18,0) });
        var count = Lab.Mono(this.paths.Length.ToString("00"),17,Art.Mint,true);
        count.Margin = new Thickness(6,0,4,0);
        badge.Children.Add(count);
        badge.Children.Add(Art.Text("项",12,Art.Muted));
        row.Children.Add(badge);
        row.Children.Add(new Border { Width=1, Margin=new Thickness(0,5,2,5), Background=Art.Solid(Art.Line) });
        if (canReturn) row.Children.Add(Tile(Target.Desktop,24,"放回桌面"));
        row.Children.Add(Tile(Target.Create,17,"新建整理框"));
        if (pinnedBox != null) row.Children.Add(Tile(Target.Pin,7,"固定到常用"));

        var body = new Border { Child=row, Margin=new Thickness(1), Background=Art.Tint(Art.Bg,246) };
        var shell = new Border { Child=body, Background=Art.Tint(Art.Muted,204) };
        Lab.Bevel(shell,10); Lab.Bevel(body,9);
        shell.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        Width = Math.Ceiling(shell.DesiredSize.Width);
        Height = Math.Ceiling(shell.DesiredSize.Height);
        Content = shell;
        if (preview) { Left = Top = -16000; }
        else
        {
            var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            double free = Desk.Dip(area.Width)-16;
            if (Width > free && free > 0)
            {
                Height = Math.Ceiling(Height*free/Width);
                Width = free;
                Content = null;
                Content = new Viewbox { Child=shell, Stretch=Stretch.Uniform };
            }
            Left = Desk.Dip(area.Left+(area.Width-Desk.PX(Width))/2);
            Top = Desk.Dip(Math.Max(area.Top,area.Bottom-Desk.PX(Height+20)));
        }
        AllowDrop = !preview;
        DragEnter += Reject;
        DragOver += Reject;
        Drop += Reject;
    }

    static void Reject(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    bool Available(Target target)
    {
        if (target == Target.Desktop) return canReturn;
        if (target == Target.Pin)
            return pinnedBox != null && pinnedBox.Frequent && Desk.Data != null && Desk.Data.Boxes.Contains(pinnedBox);
        return target == Target.Create;
    }

    DragDropEffects Match(Target target, IDataObject data, DragDropEffects allowed)
    {
        if (preview || !Desk.Busy || Desk.Closing || Pending != null || !Available(target)
            || paths.Length == 0 || String.IsNullOrEmpty(format) || data == null) return DragDropEffects.None;
        var effect = (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
        if (effect == DragDropEffects.None) return effect;
        try
        {
            if (data.GetDataPresent(format,false) &&
                String.Equals(payload,data.GetData(format,false) as string,StringComparison.Ordinal)) return effect;
        }
        catch (Exception) { } // The source can cancel before the data is available.
        return DragDropEffects.None;
    }

    void Defer(Target target)
    {
        Pending = delegate {
            if (executed || Desk.Closing) return;
            executed = true;
            if (!Available(target)) return;
            if (target == Target.Create) Desk.AddWith(paths);
            else Desk.Place(paths,target == Target.Pin ? pinnedBox : null);
        };
    }

    Border Tile(Target target,int glyph,string title)
    {
        var tile = new Border { Height=40, Width=120, Margin=new Thickness(5,0,0,0),
            BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(3), AllowDrop=!preview };
        System.Windows.Automation.AutomationProperties.SetName(tile,title);
        var content = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false };
        var icon = new Grid { Width=17, Height=17 };
        icon.Children.Add(Art.Icon(glyph,Art.Mint,17));
        icon.Children.Add(Art.Icon(glyph,Art.OnMint,17));
        content.Children.Add(icon);
        var text = Art.Text(title,13,Art.Ink,true);
        text.Margin = new Thickness(7,0,0,0);
        content.Children.Add(text);
        tile.Child = content;
        bool hot = true;
        Action<bool> paint = on => {
            if (hot == on) return;
            hot = on;
            tile.Background = Art.Solid(on ? Art.Mint : Art.Surface);
            tile.BorderBrush = Art.Solid(on ? Art.Mint : Art.Line);
            text.Foreground = Art.Solid(on ? Art.OnMint : Art.Ink);
            icon.Children[0].Opacity = on ? 0 : 1;
            icon.Children[1].Opacity = on ? 1 : 0;
        };
        paint(false);
        DragEventHandler over = delegate(object sender,DragEventArgs e) {
            e.Effects = Match(target,e.Data,e.AllowedEffects);
            e.Handled = true;
            paint(e.Effects != DragDropEffects.None);
        };
        tile.DragEnter += over;
        tile.DragOver += over;
        tile.DragLeave += delegate { paint(false); };
        tile.Drop += delegate(object sender,DragEventArgs e) {
            e.Effects = Match(target,e.Data,e.AllowedEffects);
            e.Handled = true;
            if (e.Effects != DragDropEffects.None) Defer(target);
            paint(false);
        };
        return tile;
    }
}
