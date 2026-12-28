using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using Shape=System.Windows.Shapes.Path;

internal sealed class Hub {
    static Hub current;
    public static bool Visible {get{return current!=null;}}
    public static void Reload(){if(current!=null&&current.w.IsVisible)current.Update();}
    public static void GroupsChanged(){
        if(current!=null&&current.w.IsVisible&&(current.bound!=Desk.Data||current.page<=1))current.Update();
    }
    Layout bound;
    int revision;
    DockPanel workspace;
    FrameworkElement footer;
    readonly Dictionary<Box,TextBlock> counts=new Dictionary<Box,TextBlock>();
    public static void UpdateCount(Box b){
        TextBlock counter;
        if(current!=null&&current.page==0&&current.counts.TryGetValue(b,out counter)){
            counter.Text=b.Loading?"…":b.Paths.Count.ToString("00");
            counter.ToolTip=b.Error.Length>0?b.Error:b.Paths.Count+" 项";
        }
    }
    readonly Window w;
    readonly bool preview,narrow;
    readonly List<Button> nav=new List<Button>();
    readonly StackPanel main=new StackPanel();
    readonly double factor;
    ScrollViewer scroller;
    TextBlock headline;
    Button wallpaperAction;
    static string WallpaperLabel {get{return Desk.WallpaperActive?"恢复桌面图标":"只看壁纸";}}
    public static void DesktopChanged(){
        if(current==null||current.wallpaperAction==null)return;
        var b=current.wallpaperAction;
        b.Content=current.NavContent(WallpaperLabel,27,false);
        b.ToolTip=WallpaperLabel;
        System.Windows.Automation.AutomationProperties.SetName(b,WallpaperLabel);
    }
    int page;
    bool full;
    static readonly string[] pages={"我的桌面","一键整理","布局备份","偏好设置"};
    static readonly int[] marks={38,22,8,23};
    public static void Open(int n){
        if(current!=null){
            if(current.w.WindowState==WindowState.Minimized)current.w.WindowState=WindowState.Normal;
            current.Page(n);
            current.w.Activate();
            return;
        }
        // Preferences are live. Leave frames enabled so users can try a
        // gesture beside the settings window, even with frame-only selected.
        var next=new Hub(n,Desk.Testing);
        current=next;
        next.w.Closed+=delegate{if(current==next)current=null;};
        try{next.w.Show();}
        catch{current=null;throw;}
    }
    public static Window Preview(int n,double width=0,double height=0){return new Hub(n,true,width,height).w;}
    Hub(int initial,bool test,double width=0,double height=0){
        preview=test;
        double limitWidth=width>0?Math.Min(width,SystemParameters.WorkArea.Width):SystemParameters.WorkArea.Width;
        double limitHeight=height>0?Math.Min(height,SystemParameters.WorkArea.Height):SystemParameters.WorkArea.Height;
        double wide=Math.Min(958,limitWidth);
        double high=Math.Min(688,limitHeight);
        narrow=wide<875||high<552;
        factor=Math.Min(1,Math.Min((wide-30)/(narrow?705d:838d),(high-30)/472d));
        w=Art.Dialog("Vesperfold  ·  整理中心",(int)wide,preview);w.SizeToContent=SizeToContent.Manual;
        w.Height=high;
        page=initial;Shell();
        w.PreviewMouseLeftButtonDown+=Drag;
        w.PreviewKeyDown+=(s,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key>=Key.D1&&e.Key<=Key.D4){Page((int)e.Key-(int)Key.D1);e.Handled=true;}
            if(e.Key==Key.F){Do(Desk.Search);e.Handled=true;}
            if(e.Key==Key.N){NewBox();e.Handled=true;}
        };
    }
    void NewBox(){int before=Desk.Data.Boxes.Count;Desk.Guard(Desk.Add);if(Desk.Data.Boxes.Count>before){Page(0);scroller.ScrollToEnd();}}
    void Wallpaper(){w.Close();Desk.WallpaperOnly();}
    // Use one handler for every page. A click may start on a nested text or
    // geometry inside a button, so inspect its parents up to the window.
    internal static bool CanDrag(Window owner,DependencyObject node){
        while(node!=null){
            if(node==owner)return true;
            if(node is ButtonBase||node is TextBoxBase||node is PasswordBox||node is Selector||
                node is ScrollBar||node is Thumb||node is Track||node is RangeBase||node is MenuBase||
                node is MenuItem||node is System.Windows.Documents.Hyperlink)return false;
            var child=node as FrameworkContentElement;
            node=child!=null?child.Parent:node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        }
        return false;
    }
    void Drag(object sender,MouseButtonEventArgs e){
        if(preview||e.Handled||e.ChangedButton!=MouseButton.Left||e.LeftButton!=MouseButtonState.Pressed||
            !CanDrag(w,e.OriginalSource as DependencyObject))return;
        e.Handled=true;
        // WPF delegates window movement to Windows, including cross-monitor DPI.
        if(Mouse.LeftButton==MouseButtonState.Pressed&&w.IsVisible)w.DragMove();
    }
    void Theme(bool light){
        if(Art.Day==light)return;
        var offset=scroller.VerticalOffset;
        Desk.SetDay(light);
        Shell();w.UpdateLayout();scroller.ScrollToVerticalOffset(offset);
    }
    void Shell(){
        if(scroller!=null)scroller.Content=null;
        nav.Clear();w.Content=null;
        w.Resources.MergedDictionaries.Clear();w.Resources.MergedDictionaries.Add(Art.Theme);
        w.Foreground=Art.Solid(Art.Ink);
        var host=Art.GridOf(narrow?64:190,-1);
        if(factor<1)host.LayoutTransform=new ScaleTransform(factor,factor);
        var rail=new DockPanel{Margin=new Thickness(narrow?9:15,20,narrow?9:15,17)};
        Art.Put(host,new Border{Background=Art.Solid(Art.Side),Child=rail,CornerRadius=new CornerRadius(16,0,0,16),
            BorderBrush=Art.Solid(Art.Line),BorderThickness=new Thickness(0,0,1,0)},0);
        var grip=new Border{Height=4,Width=44,Background=Art.Tint(Art.Muted,94),CornerRadius=new CornerRadius(2),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(0,8,0,0),Cursor=Cursors.SizeAll,ToolTip="按住拖动整理中心"};
        grip.MouseEnter+=delegate{grip.Background=Art.Solid(Art.Mint);};
        grip.MouseLeave+=delegate{grip.Background=Art.Tint(Art.Muted,94);};
        Grid.SetColumnSpan(grip,2);Panel.SetZIndex(grip,2);host.Children.Add(grip);
        var brand=Art.GridOf(narrow?-1:41,-1);
        brand.Cursor=Cursors.SizeAll;brand.Height=42;brand.Margin=new Thickness(narrow?0:3,0,0,27);
        var logo=Art.Put(brand,Brand.Mark(34,true),0);
        if(narrow){Grid.SetColumnSpan(logo,2);logo.ToolTip="Vesperfold";}
        else{
            var wordmark=Art.Put(brand,Lab.Type("Vesperfold",19,Art.Ink,true),1);
            wordmark.Margin=new Thickness(3,-1,0,0);
        }
        DockPanel.SetDock(brand,Dock.Top);rail.Children.Add(brand);
        var tools=new StackPanel();
        DockPanel.SetDock(tools,Dock.Bottom);rail.Children.Add(tools);
        tools.Children.Add(NavAction("系统监控",32,()=>Do(MeterPanel.Open)));
        wallpaperAction=NavAction(WallpaperLabel,27,Wallpaper);
        tools.Children.Add(wallpaperAction);
        tools.Children.Add(new Border{Height=1,Background=Art.Solid(Art.Line),Margin=new Thickness(4,12,4,14)});
        if(narrow)tools.Children.Add(NavAction(Art.Day?"切换到黑夜":"切换到白天",Art.Day?35:34,()=>Theme(!Art.Day)));
        else tools.Children.Add(ThemeChoice());
        var navigation=new StackPanel();rail.Children.Add(navigation);
        for(int i=0;i<pages.Length;i++){
            int n=i;var link=NavAction(pages[i],marks[i],()=>Page(n));link.ToolTip=pages[i]+"  Ctrl+"+(i+1);
            navigation.Children.Add(link);nav.Add(link);
        }
        var content=Art.Put(host,new DockPanel{Margin=new Thickness(narrow?17:24,20,narrow?13:20,17)},1);
        workspace=content;footer=null;
        var bar=Art.GridOf(-1,0,0,0);
        bar.Margin=new Thickness(0,0,4,18);bar.Height=42;bar.Background=Brushes.Transparent;
        headline=Art.Put(bar,Art.Text(pages[page],22,Art.Ink,true),0);headline.Cursor=Cursors.SizeAll;
        var search=Art.Put(bar,Art.Button("搜索",()=>Do(Desk.Search),false,15),1);
        search.Background=Art.Solid(Art.Surface);search.Margin=new Thickness(0,0,9,0);search.Height=35;
        search.ToolTip="搜索桌面和本机  Ctrl+F";
        var create=Art.Put(bar,Art.Button("新建整理框",NewBox,true,17),2);create.Height=35;
        create.ToolTip="新建整理框  Ctrl+N";
        Art.Put(bar,Art.Flat(16,"关闭",w.Close,Art.Muted,32),3).Margin=new Thickness(13,0,0,0);
        DockPanel.SetDock(bar,Dock.Top);content.Children.Add(bar);
        scroller=new ScrollViewer{Content=main,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        content.Children.Add(scroller);
        var chrome=Art.Chrome(host,0);chrome.CornerRadius=new CornerRadius(17);
        w.Content=chrome;Page(page);
    }
    Button NavAction(string name,int glyph,Action act){
        var b=Art.Button("",act);
        b.Height=43;b.Margin=new Thickness(0,0,0,5);b.Padding=new Thickness(0);
        b.Background=Brushes.Transparent;b.ToolTip=name;
        b.Content=NavContent(name,glyph,false);
        System.Windows.Automation.AutomationProperties.SetName(b,name);
        return b;
    }
    Grid NavContent(string name,int glyph,bool active){
        var row=Art.GridOf(narrow?-1:32,narrow?0:-1);
        row.Width=narrow?33:126;
        var mark=Art.Put(row,Art.Icon(glyph,active?Art.Mint:Art.Muted,18),0);
        if(narrow)Grid.SetColumnSpan(mark,2);
        else{
            mark.HorizontalAlignment=HorizontalAlignment.Left;
            Art.Put(row,Art.Text(name,13.6,active?Art.Mint:Art.Muted,active),1);
        }
        return row;
    }
    Border ThemeChoice(){
        var pair=Art.GridOf(-1,-1);
        for(int i=0;i<2;i++){
            bool light=i==0,active=Art.Day==light;
            string mode=light?"白天":"黑夜";
            var b=Art.Put(pair,Art.Button("",()=>Theme(light)),i);
            b.Background=active?Art.Solid(Art.Surface):Brushes.Transparent;
            b.ToolTip="切换到"+mode;b.Padding=new Thickness(0);b.Height=32;
            b.BorderThickness=new Thickness(active?.7:0);b.BorderBrush=Art.Solid(Art.Line);
            var content=new StackPanel{Orientation=Orientation.Horizontal};
            content.Children.Add(Art.Icon(light?34:35,active?Art.Mint:Art.Muted,15));
            var t=Art.Text(mode,12.2,active?Art.Ink:Art.Muted,active);t.Margin=new Thickness(5,0,0,0);content.Children.Add(t);
            b.Content=content;
            System.Windows.Automation.AutomationProperties.SetName(b,mode+(active?"，已选":""));
        }
        return new Border{Width=158,Background=Art.Solid(Art.Soft),CornerRadius=new CornerRadius(11),Padding=new Thickness(3),Child=pair};
    }
    void Page(int n){
        page=n;
        headline.Text=pages[n];
        for(int i=0;i<nav.Count;i++){
            nav[i].Content=NavContent(pages[i],marks[i],i==page);
            nav[i].Background=i==page?Art.Solid(Art.Selected):Brushes.Transparent;
        }
        scroller.ScrollToTop();Update();
    }
    void Do(Action change){
        int version=revision;Desk.Guard(change);
        if(w.IsVisible&&version==revision)Update();
    }
    void Update(){
        if(footer!=null){workspace.Children.Remove(footer);footer=null;}
        revision++;bound=Desk.Data;main.Children.Clear();counts.Clear();
        switch(page){case 0:Overview();break;case 1:Organize();break;case 2:Backups();break;case 3:Settings();break;}
    }
    StackPanel Section(string title=null,string sub=null){
        var body=new StackPanel();
        var card=Art.Card(body,14);card.Margin=new Thickness(0,0,5,11);
        if(title!=null)body.Children.Add(Art.Text(title,14,Art.Ink,true));
        if(sub!=null)body.Children.Add(Note(sub));
        main.Children.Add(card);return body;
    }
    static TextBlock Note(string s){
        var t=Art.Text(s,12,Art.Muted);
        t.TextWrapping=TextWrapping.Wrap;t.Margin=new Thickness(0,5,0,7);return t;
    }
    static StackPanel Buttons(params Button[] actions){
        var p=new WrapPanel();
        foreach(var a in actions){a.Margin=new Thickness(0,3,8,1);p.Children.Add(a);}
        var host=new StackPanel();host.Children.Add(p);return host;
    }
    Button Btn(string title,Action act,bool primary=false,int icon=-1){return Art.Button(title,()=>Do(act),primary,icon);}
    CheckBox Switch(bool value,Action<bool> run){
        var check=new CheckBox{IsChecked=value,VerticalAlignment=VerticalAlignment.Center};
        check.Click+=delegate{
            var v=check.IsChecked==true;int version=revision;
            try{run(v);}catch(Exception e){check.IsChecked=!v;Desk.Warn(e.Message);}
            if(version==revision)Update();
        };return check;
    }
    static StackPanel Metric(string label,int value,string color){
        var group=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(21,-2,0,0)};
        group.Children.Add(Lab.Type(value.ToString("00"),23,color,true));
        group.Children.Add(Art.Text(label,12,Art.Muted));
        return group;
    }
    // A small static landscape. The desktop stays clear for the user's own wallpaper.
    static FrameworkElement Horizon(){
        var c=new Canvas{Width=276,Height=74,IsHitTestVisible=false};
        Action<string,Brush> paint=(d,brush)=>c.Children.Add(new Shape{Data=Geometry.Parse(d),Fill=brush});
        var sky=Art.Day?"#3A9C83":"#87E1BD";
        var sun=Art.Day?"#F5AA6C":"#FCE2AB";
        paint("M186,8 A26,26 0 1 0 186.1,8Z",Art.Tint(sun,32));
        paint(Art.Day?"M186,17 A17,17 0 1 0 186.1,17Z":"M187,17 A17,17 0 1 0 202,39 A15,15 0 0 1 187,17Z",Art.Solid(sun));
        paint("M0 74 L48 67 78 55 97 57 131 39 146 41 160 33 195 54 239 24 256 29 276 19 V60 Q276 74 262 74 Z",Art.Tint(sky,42));
        paint("M27 74 L63 65 82 67 116 50 135 56 162 45 193 56 218 47 237 49 276 32 V60 Q276 74 262 74 Z",Art.Tint(sky,62));
        paint("M84 74 L105 68 128 68 169 57 188 62 207 60 240 50 257 54 276 45 V60 Q276 74 262 74 Z",Art.Tint(sky,74));
        paint("M119 74 L162 69 176 70 211 64 227 66 251 59 276 63 Q275 74 262 74 Z",Art.Tint(sky,84));
        paint("M96 21 L97 26 102 27 97 28 96 33 95 28 90 27 95 26 Z M222 12 L223 15 226 16 223 17 222 20 221 17 218 16 221 15 Z",Art.Tint(sky,182));
        paint("M154 18 A1.4,1.4 0 1 0 154.1,18 Z M64 45 A1,1 0 1 0 64.1,45 Z M251 9 A1,1 0 1 0 251.1,9 Z",Art.Solid(sky));
        return new Viewbox{Child=c,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,MaxWidth=276};
    }
    void Overview(){
        var groups=Desk.Data.Boxes;
        var info=Art.GridOf(105,120,105,-1);info.Height=74;
        Art.Put(info,Metric("整理框",groups.Count,Art.Ink),0);
        Art.Put(info,Metric("桌面项目",Desk.All().Count(),Art.Ink),1);
        Art.Put(info,Metric("未分组",Desk.Data.Loose.Count,Lab.Orange),2);
        for(int n=1;n<3;n++)Art.Put(info,new Border{Width=1,Height=28,Background=Art.Tint(Art.Muted,48),HorizontalAlignment=HorizontalAlignment.Left},n);
        Art.Put(info,Horizon(),3);
        main.Children.Add(new Border{Background=new LinearGradientBrush(Art.Solid(Art.Surface).Color,
            Art.Solid(Art.Day?"#DFF1EB":"#243C3C").Color,0),Child=info,CornerRadius=new CornerRadius(14),Margin=new Thickness(0,0,5,14)});
        var toolbar=Art.GridOf(-1,0,0,0);toolbar.Margin=new Thickness(2,0,5,10);
        Art.Put(toolbar,Art.Text("整理框",15,Art.Ink,true),0);
        Art.Put(toolbar,Btn("映射文件夹",()=>Desk.MapFolder(),false,3),1);
        var freq=Art.Put(toolbar,Btn("常用项目",()=>Desk.ToggleLive(false),false,7),2);
        var recent=Art.Put(toolbar,Btn("最近文档",()=>Desk.ToggleLive(true),false,8),3);
        foreach(var button in toolbar.Children.OfType<Button>()){button.Margin=new Thickness(7,0,0,0);button.Height=32;}
        if(groups.Any(b=>b.Frequent))freq.Background=Art.Solid(Art.Selected);
        if(groups.Any(b=>b.Recent))recent.Background=Art.Solid(Art.Selected);
        main.Children.Add(toolbar);
        var content=new StackPanel();
        var card=Art.Card(content,6);card.Margin=new Thickness(0,0,5,10);main.Children.Add(card);
        var header=Art.GridOf(-1,78,63,144);header.Margin=new Thickness(11,0,7,1);header.Height=26;
        Art.Put(header,Art.Text("名称",11.5,Art.Muted),0).Margin=new Thickness(1,0,0,0);
        Art.Put(header,Art.Text("视图",11.5,Art.Muted),1);
        Art.Put(header,Art.Text("项目",11.5,Art.Muted),2);
        Art.Put(header,Art.Text("操作",11.5,Art.Muted),3).HorizontalAlignment=HorizontalAlignment.Center;
        content.Children.Add(header);
        foreach(Box b in groups.ToArray()){
            var line=Art.GridOf(39,-1,78,63,36,36,36,36);
            line.Height=45;line.Margin=new Thickness(11,0,7,0);
            var mark=Art.Put(line,new Border{Width=30,Height=30,CornerRadius=new CornerRadius(9),Background=Art.Tint(Art.ColorOf(b),Art.Day?24:29),
                Child=Art.Icon(b.Glyph,Art.ColorOf(b),18),HorizontalAlignment=HorizontalAlignment.Left},0);
            mark.ToolTip=b.Map?b.Source:b.Mode;
            var title=Art.Put(line,Art.Button("",()=>Do(()=>Editor.Rename(b))),1);
            title.HorizontalAlignment=HorizontalAlignment.Left;title.Background=Brushes.Transparent;
            title.Padding=new Thickness(4,2,6,2);title.Margin=new Thickness(-4,0,8,0);
            var label=Art.GridOf(-1,23);
            Art.Put(label,Art.Text(b.Caption,13.5,Art.Ink,true),0);
            Art.Put(label,Art.Icon(37,Art.Muted,13),1).HorizontalAlignment=HorizontalAlignment.Right;
            title.Content=label;title.ToolTip="重命名  ·  "+b.Caption+"  F2";
            System.Windows.Automation.AutomationProperties.SetName(title,"重命名 "+b.Caption);
            line.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F2){e.Handled=true;Do(()=>Editor.Rename(b));}};
            string mode=b.Map?"映射":b.Recent?"最近":b.Frequent?"常用":b.List?"列表":"图标";
            Art.Put(line,Art.Text(mode,12.3,Art.Muted),2).ToolTip=b.Map?b.Source:b.Mode;
            counts[b]=Art.Put(line,Lab.Type(b.Loading?"…":b.Paths.Count.ToString("00"),14,Art.Ink,true),3);
            counts[b].ToolTip=b.Error.Length>0?b.Error:b.Paths.Count+" 项";
            Art.Put(line,Art.Flat(b.Fold?12:13,b.Fold?"展开":"收起",()=>Do(()=>{Desk.Snapshot();b.Fold=!b.Fold;Desk.Changed();Desk.Redraw(b);Desk.Reveal();}),Art.Muted,31),4);
            var pin=Art.Put(line,Art.Flat(b.ActiveLock?42:43,Desk.Data.Locked?"已全局锁定":b.Locked?"解锁位置和大小":"锁定位置和大小",
                ()=>Do(()=>{Desk.Snapshot();b.Locked=!b.Locked;Desk.Changed();Desk.Redraw(b);}),b.ActiveLock?Art.Mint:Art.Muted,31),5);
            pin.IsEnabled=!Desk.Data.Locked;
            Art.Put(line,Art.Flat(36,"外观设置",()=>Do(()=>Editor.Show(b)),Art.Muted,31),6);
            var remove=Art.Put(line,Art.Flat(16,"移除整理框",()=>Do(()=>Desk.Remove(b)),Art.Muted,31),7);
            remove.MouseEnter+=delegate{remove.Background=Art.Tint(Art.Warning,42);};
            remove.MouseLeave+=delegate{remove.Background=Brushes.Transparent;};
            var slot=new Border{Background=Brushes.Transparent,CornerRadius=new CornerRadius(9),Child=line};
            slot.MouseEnter+=delegate{slot.Background=Art.Tint(Art.ColorOf(b),Art.Day?14:12);};
            slot.MouseLeave+=delegate{slot.Background=Brushes.Transparent;};
            content.Children.Add(new Border{BorderBrush=Art.Solid(Art.Line),BorderThickness=new Thickness(0,Desk.Dip(1),0,0),Child=slot});
        }
        if(groups.Count==0){
            var first=Btn("新建第一个整理框",NewBox,true,17);
            first.HorizontalAlignment=HorizontalAlignment.Center;first.Margin=new Thickness(12,39,12,44);
            content.Children.Add(first);
        }
        var undo=Btn("撤销布局",Desk.Undo,false,29);undo.IsEnabled=Desk.HasUndo;
        footer=Buttons(Btn("全部收起",()=>Desk.FoldAll(true)),Btn("全部展开",()=>Desk.FoldAll(false)),Btn("自动排布",Desk.Tidy),undo);
        footer.Margin=new Thickness(0,6,0,0);DockPanel.SetDock(footer,Dock.Bottom);
        workspace.Children.Insert(workspace.Children.IndexOf(scroller),footer);
    }
    void Organize(){
        var first=Section("整理桌面","只调整分组，不移动文件。映射目录、此电脑、回收站和外部引用会保留。");
        first.Children.Add(Dialogs.Row("整理范围",Dialogs.Segment(new[]{"仅未分组","整个桌面"},full?1:0,v=>{full=v==1;Update();})));
        var rules=Desk.Data.Regular.ToList();
        Button select=Btn("规则与优先级",RuleList.Open,false,20);
        first.Children.Add(Dialogs.Row("自定义归类规则  ·  "+rules.Count(Rules.Has)+" 个框",select,"先按框的顺序匹配规则，剩余项目按类型整理"));
        first.Children.Add(Dialogs.Row("自动归类新增项目",Switch(Desk.Data.Auto,v=>{Desk.Data.Auto=v;Desk.Changed();}),"只处理之后新放到桌面的项目"));
        var paths=Desk.Candidates(full).ToList();
        var plan=Section("本次将整理 "+paths.Count+" 项",full?"已有的手动分组会变化，整理前将自动备份。":"保留当前整理框里的手动分组，运行前自动保存一份布局。");
        foreach(var category in Desk.Destinations(paths).OrderByDescending(g=>g.Count())){
            var dest=category.Key as Box;
            int icon=dest==null?Catalog.Symbols[Array.IndexOf(Catalog.Categories,(string)category.Key)]:dest.Glyph;
            var line=Art.GridOf(30,129,-1,52);line.Height=34;
            Art.Put(line,Art.Icon(icon,dest==null?Art.Colors[Design.ColorFor(icon)]:Art.ColorOf(dest),17),0).HorizontalAlignment=HorizontalAlignment.Left;
            Art.Put(line,Art.Text(dest==null?"新建 · "+category.Key:dest.Caption),1).ToolTip=dest==null?"新建整理框":Desk.GroupTitle(dest);
            Art.Put(line,Art.Text(String.Join("、",category.Select(Desk.Display).Take(4)),12,Art.Muted),2);
            Art.Put(line,Art.Text(category.Count()+" 项",12,Art.Mint),3).HorizontalAlignment=HorizontalAlignment.Right;
            plan.Children.Add(line);
        }
        if(paths.Count==0)plan.Children.Add(Note("没有需要归类的项目。"));
        var go=Btn("整理这 "+paths.Count+" 项",delegate{
            if(full&&!Desk.Ask("按规则和文件类型重新整理桌面？原先的框会保留，分类前将备份一次。","整理整个桌面","开始整理"))return;
            Desk.Organize(full);Page(0);
        },true,22);
        go.IsEnabled=paths.Count>0;
        main.Children.Add(Buttons(go,Btn("查看备份",()=>Page(2))));
    }
    void Backups(){
        var first=Section("保存布局","记录每个框的位置、样式、分组和引用路径。备份不含原文件，导出时请注意隐私。");
        first.Children.Add(Buttons(Btn("立即备份",()=>Desk.Backup("手动"),true,28),Btn("命名布局…",delegate{
            var label=Dialogs.Ask("给布局命名","我的布局");
            if(label==null)return;
            if(label.Length>42||label.IndexOfAny(Path.GetInvalidFileNameChars())>=0){Desk.Warn("请使用不超过 42 个字的有效文件名。");return;}
            Desk.Backup(label);
        },false,7),Btn("导出…",delegate{
            var picker=new SaveFileDialog{Title="导出 Vesperfold 布局",Filter="Vesperfold 布局|*.xml",FileName="Vesperfold 布局-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".xml"};
            if(picker.ShowDialog(w)==true)Desk.Export(picker.FileName);
        }),Btn("导入…",delegate{
            var picker=new OpenFileDialog{Title="导入 Vesperfold 布局",Filter="Vesperfold 布局|*.xml"};
            if(picker.ShowDialog(w)==true)Desk.Restore(picker.FileName);
        }),Btn("恢复初始布局",()=>Desk.Restore(null))));
        var files=Section("本机备份","还原布局前会先保存当前状态。只导入你信任的布局。");
        var entries=Directory.Exists(Desk.BackupFolder)?new DirectoryInfo(Desk.BackupFolder).GetFiles("*.xml").OrderByDescending(x=>x.LastWriteTime).ToArray():new FileInfo[0];
        if(entries.Length==0)files.Children.Add(Note("还没有备份，点击上方按钮即可保存。"));
        foreach(var f in entries.Take(30)){
            var line=Art.GridOf(28,-1,68);line.Height=42;
            Art.Put(line,Art.Icon(8,Art.Muted,16),0).HorizontalAlignment=HorizontalAlignment.Left;
            Art.Put(line,Art.Text(Path.GetFileNameWithoutExtension(f.Name)),1).ToolTip=f.FullName;
            Art.Put(line,Btn("还原",()=>Desk.Restore(f.FullName)),2).Height=29;files.Children.Add(line);
        }
        if(entries.Length>0)main.Children.Add(Btn("打开备份文件夹",()=>Desk.Open(Desk.BackupFolder),false,3));
    }
    void DesktopGestures(Layout data){
        var section=Section("桌面手势");
        var toggle=Switch(data.Dbl,enabled=>Desk.SetDoubleClick(enabled,data.DblScope));
        toggle.Content=Art.Text(data.Dbl?"已开启":"已关闭",12,data.Dbl?Art.Mint:Art.Muted);
        System.Windows.Automation.AutomationProperties.SetName(toggle,"双击隐藏图标");
        section.Children.Add(Dialogs.Row("双击隐藏图标",toggle,"隐藏后，双击桌面空白处即可恢复。"));

        // Selecting the range while disabled must not turn on desktop input.
        string[] names={"桌面空白处","整理框","两者都可以"};
        string[] hints={"仅双击桌面空白处时隐藏","让桌面空白处的双击留给交互壁纸","双击桌面空白处或整理框均可隐藏"};
        var options=Art.GridOf(119,96,119);
        for(int i=0;i<names.Length;i++){
            int scope=i;
            bool active=scope==data.DblScope;
            var button=Art.Put(options,Btn(names[i],()=>Desk.SetDoubleClick(data.Dbl,scope),active,active?18:-1),i);
            button.Height=32;button.Padding=new Thickness(4,2,4,2);
            if(!active){button.Background=Brushes.Transparent;button.Foreground=Art.Solid(Art.Muted);}
            button.ToolTip=hints[i];
            System.Windows.Automation.AutomationProperties.SetName(button,"双击范围 "+names[i]+(active?"，已选":""));
        }
        var selector=new Border{Background=Art.Solid(Art.Soft),CornerRadius=new CornerRadius(11),
            Padding=new Thickness(3),Child=options};
        section.Children.Add(Dialogs.Row("双击范围",selector));
        var help=Art.Text("选择整理框时，可双击标题栏或框内空白处。双击文件仍会打开文件。",12,Art.Muted);
        help.TextWrapping=TextWrapping.Wrap;help.Margin=new Thickness(0,2,0,0);
        section.Children.Add(help);
    }
    void Settings(){
        var data=Desk.Data;
        Action refresh=()=>{Desk.Changed();Desk.Refresh();};
        DesktopGestures(data);
        var theme=Section("视觉偏好");
        theme.Children.Add(Dialogs.Row("界面模式",ThemeChoice(),"白天和黑夜模式会应用到窗口、整理框和菜单"));
        theme.Children.Add(Dialogs.Row("简洁整理框",Switch(data.SimpleFrames,v=>{data.SimpleFrames=v;refresh();}),"保留透明背景，隐藏切角和状态刻度"));
        theme.Children.Add(Dialogs.Row("无边框",Switch(data.Borderless,v=>{Desk.Snapshot();data.Borderless=v;refresh();}),"隐藏外框、分隔线和刻度，可与全透明叠加"));
        theme.Children.Add(Dialogs.Row("全透明背景",Switch(data.ClearPanel,v=>{Desk.Snapshot();data.ClearPanel=v;refresh();}),"保留标题和图标。关闭时恢复各框原来的不透明度"));
        theme.Children.Add(Dialogs.AccentChoice(Switch(data.UseAccent,v=>{Desk.Snapshot();data.UseAccent=v;refresh();})));
        int overrides=data.Boxes.Count(b=>b.Borderless>=0||b.ClearPanel>=0||b.UseAccent>=0);
        if(overrides!=0)theme.Children.Add(Dialogs.Row(overrides+" 个框有独立设置",Btn("全部跟随全局",()=>{
            Desk.Snapshot();foreach(var b in data.Boxes)b.ClearPanel=b.Borderless=b.UseAccent=-1;refresh();})));
        theme.Children.Add(Dialogs.Row("系统监控",Btn("管理组件",MeterPanel.Open,false,32),data.Monitor.Enabled?(data.Monitor.Fold||Desk.Hidden?"已暂停采集":"按勾选的指标采集，收起即暂停"):"已关闭，不采集数据"));
        theme.Children.Add(Dialogs.Row("轻量渲染",Switch(data.Lightweight,v=>{
            Desk.SetRendering(v);Desk.Changed();
        }),"减少常驻内存。若连续缩放不流畅，可关闭并使用系统默认渲染"));
        var experience=Section("整理框");
        var layoutLock=Switch(data.Locked,v=>{Desk.Snapshot();data.Locked=v;refresh();});
        System.Windows.Automation.AutomationProperties.SetName(layoutLock,"锁定所有整理框和组件");
        experience.Children.Add(Dialogs.Row("锁定所有整理框和组件",layoutLock,"固定位置和大小，仍可展开、收起和拖放图标"));
        experience.Children.Add(Dialogs.Row("靠近其他框时吸附",Switch(data.Snap,v=>{data.Snap=v;Desk.Changed();})));
        experience.Children.Add(Dialogs.Row("悬停展开，移开后收起",Switch(data.Hover,v=>{data.Hover=v;refresh();})));
        experience.Children.Add(Dialogs.Row("在标题栏显示搜索按钮",Switch(data.SearchButton,v=>{data.SearchButton=v;refresh();}),"只在当前整理框中搜索，按 Esc 退出"));
        experience.Children.Add(Dialogs.Row("拖动时显示投放栏",Switch(data.DropBar,v=>{data.DropBar=v;Desk.Changed();}),"可以直接拖到其他框或桌面空白处。按 Esc 取消拖动"));
        var style=Section("桌面图标");
        style.Children.Add(Dialogs.Row("由 Vesperfold 排列桌面图标",Switch(data.Managed,v=>{data.Managed=v;refresh();}),"关闭时显示 Windows 原生图标，整理框仍可使用"));
        style.Children.Add(Dialogs.Row("桌面图标大小",Dialogs.Segment(new[]{"小","中","大"},data.DesktopSize,v=>{data.DesktopSize=v;refresh();})));
        var sort=Art.GridOf(133,10,76);
        Art.Put(sort,Lab.DropChoice(Catalog.SortNames,data.DesktopSort,n=>{
            if(n==data.DesktopSort)return;
            Desk.Snapshot();data.DesktopSort=n;data.DesktopDesc=n>=3;refresh();Update();}),0);
        var direction=Art.Put(sort,Btn(data.DesktopDesc?"降序":"升序",()=>{Desk.Snapshot();data.DesktopDesc=!data.DesktopDesc;refresh();}),2);
        direction.Height=28;direction.IsEnabled=data.DesktopSort!=0;
        style.Children.Add(Dialogs.Row("左侧图标排序",sort,"排序时将系统图标排在前面"));
        if(data.Managed&&(data.Spots.Count>0||data.LeftGaps.Count>0)){
            bool placed=data.Spots.Count>0;
            style.Children.Add(Dialogs.Row(placed?"自由摆放的图标":"左侧空位",Btn(placed?"收回左侧":"排紧图标",Desk.GatherIcons),
                placed?data.Spots.Count+" 个图标按桌面落点摆放。收回后会排紧左侧图标，可撤销。":"移走图标后保留空位。排紧后可撤销。"));
        }
        style.Children.Add(Dialogs.Row("显示快捷方式箭头",Switch(data.Arrows,v=>{data.Arrows=v;refresh();})));
        style.Children.Add(Dialogs.Row("精简快捷方式名称",Switch(data.ShortLabels,v=>{data.ShortLabels=v;refresh();}),"仅改变显示，保留磁盘上的原名"));
        style.Children.Add(Dialogs.Row("收录公共桌面的文件夹",Switch(data.PublicFolders,v=>{data.PublicFolders=v;Desk.Reconcile();refresh();}),"关闭后保留已添加的项目，停止自动收录新文件夹"));
        var access=Section("快捷操作");
        var hk=Art.GridOf(160,72,64);
        var text=Art.Put(hk,new TextBox{Text=String.IsNullOrEmpty(data.Hotkey)?"Ctrl+Alt+Q":data.Hotkey,Height=31,ToolTip="例如 Ctrl+Alt+Q"},0);
        Action<string> bind=value=>{if(Desk.Actions!=null&&!Desk.Actions.SetHotkey(value)){Desk.Warn(Desk.Actions.HotkeyError);return;}data.Hotkey=value;Desk.Changed();};
        Art.Put(hk,Btn("应用",()=>bind(text.Text.Trim())),1).Margin=new Thickness(6,0,0,0);
        Art.Put(hk,Btn("关闭",()=>bind("")),2).Margin=new Thickness(4,0,0,0);
        access.Children.Add(Dialogs.Row("全局搜索快捷键",hk,String.IsNullOrEmpty(data.Hotkey)?"未启用":
            Desk.Actions!=null&&!Desk.Actions.HotkeyActive?"未生效，请检查快捷键冲突":"已设置 "+data.Hotkey));
        access.Children.Add(Dialogs.Row("Windows 桌面右键菜单",Switch(DesktopActions.MenuEnabled,v=>{if(!preview)DesktopActions.SetMenu(v);}),"仅当前用户。Windows 11 可从“显示更多选项”进入"));
        access.Children.Add(Dialogs.Row("资源管理器右键映射文件夹",Switch(MapEntry.Enabled,v=>{if(!preview)Desk.EnableMapping(v);}),"为本地文件夹添加“用 Vesperfold 映射到桌面”，映射前会确认"));
        access.Children.Add(Dialogs.Row("登录时启动 Vesperfold",Switch(Desk.Startup,v=>Desk.Startup=v)));
        main.Children.Add(Note("常用项目和最近文档按需开启。搜索记录可在搜索窗口单独管理。"));
    }
}
