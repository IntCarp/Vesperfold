using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading;
using System.Windows.Media.Animation;

internal sealed partial class Frame:Window {
    public readonly Box Model;
    bool Loose {get{return Model==null;}}
    bool transient;
    internal bool BodyVisible {get{return !Folded;}}
    bool Folded {get{return !Loose&&Model.Fold&&!transient;}}
    bool Locked {get{return !Loose&&Model.ActiveLock;}}
    bool ListMode {get{return !Loose&&Model.List;}}
    bool ClearPanel {get{return !Loose&&Model.NoFill;}}
    bool Borderless {get{return !Loose&&Model.NoEdge;}}
    string Rim {get{return !Loose&&Model.SystemBorder?SystemAccent.Current:Accent;}}
    bool LightGlass {get{return Art.Day&&!Loose&&!ClearPanel;}}
    string LabelColor {get{return LightGlass?"#142B29":"#F7FBFA";}}
    string Accent {get{
        if(Loose)return "#B8EAD8";
        if(!LightGlass&&Model.Tint>=0&&Model.Tint<Art.BrightColors.Length)return Art.BrightColors[Model.Tint];
        return Art.ColorOf(Model);
    }}
    int IconScale {get{return Loose?Desk.Data.DesktopSize:Model.Size;}}
    static readonly double[] DesktopIconSize={30,39,48},BoxIconSize={29,40,51},GridRowHeight={73,89,103};
    double Picture {get{return ListMode?17:Loose?DesktopIconSize[IconScale]:BoxIconSize[IconScale];}}
    static readonly double[] LooseRows={73,84,97},LooseCols={68,76,82.67},GridCols={56,76,94};
    public static double LeftWidth(double height){
        var d=Desk.Data;int scale=Math.Max(0,Math.Min(2,d.DesktopSize));
        double rows=Math.Max(1,Math.Floor((height-6)/LooseRows[scale]));
        double cols=Math.Max(1,Math.Ceiling(d.Loose.Count/rows));
        return Math.Ceiling(Math.Min(4,cols)*LooseCols[scale])+1;
    }
    double MinimumHeight {get{return 54+(ListMode?27:Picture+35)+(Model.Paths.Count>PageSize?24:0);}}
    double Row {get{
        if(Loose)return LooseRows[IconScale];
        double nominal=ListMode?28:GridRowHeight[IconScale];
        if(Model.Dates||Folded)return nominal;
        double free=Height-Bar-4-(pager!=null&&pager.Visibility==Visibility.Visible?35:11)-1;
        double min=ListMode?26.5:Picture+35;
        int count=Math.Max(1,(int)Math.Floor(free/min));
        double row=Math.Min(free/count,ListMode?34:nominal*1.5);
        return Math.Max(min,Math.Floor(row*Desk.Scale)/Desk.Scale);
    }}
    double Column {get{return Loose?LooseCols[IconScale]:GridCols[IconScale];}}
    double Bar {get{return Loose?0:Folded?36:38;}}
    const string DragKey="Vesperfold.LocalItems.3";
    const int PageSize=96;
    readonly Border plate=new Border(),divider=new Border(),grip=new Border();
    readonly System.Windows.Shapes.Path edge=new System.Windows.Shapes.Path{IsHitTestVisible=false,StrokeLineJoin=PenLineJoin.Bevel};
    readonly Border indexMark=new Border{IsHitTestVisible=false,Height=13,Width=2,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    readonly Grid root=new Grid(),header=new Grid();
    readonly ScrollViewer viewer=new ScrollViewer();
    readonly WrapPanel tiles=new WrapPanel();
    readonly Canvas rail=new Canvas();
    readonly Thumb handle=new Thumb();
    readonly DispatcherTimer delay=new DispatcherTimer(),closing=new DispatcherTimer();
    readonly HashSet<string> selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    List<string> visible=new List<string>();
    StackPanel pager;
    Button chevron,extras,search,emblem;
    TextBlock title,badge;
    Border counter;
    Point initial;
    bool tracking,resizing,moved,dropHighlight;
    DispatcherTimer resizeTimer,rescue;
    double desiredWidth,desiredHeight;
    int page;
    string anchor;
    double left0,top0,width0,height0;
    public IntPtr Hwnd {get{return new WindowInteropHelper(this).Handle;}}
    static SolidColorBrush Tone(int alpha,bool white=false){return (SolidColorBrush)Art.Tint(white?"#FFFFFF":"#000000",alpha);}
    // Both themes need legible text even when the wallpaper is the opposite brightness.
    static DropShadowEffect Halo(Color color,double blur,double depth,double opacity){
        var effect=new DropShadowEffect{BlurRadius=blur,ShadowDepth=depth,Direction=270,Color=color,Opacity=opacity};
        effect.Freeze();return effect;
    }
    static readonly DropShadowEffect lightEdge=Halo(Colors.White,2.8,.12,1),darkEdge=Halo(Colors.Black,2.9,.28,1);
    static readonly DropShadowEffect lightShadow=Halo(Colors.White,3.5,.55,.84),darkShadow=Halo(Colors.Black,3.5,.65,.87);
    DropShadowEffect LabelShadow {
        get{return Loose||ClearPanel||Model.Alpha<134?(LightGlass?lightEdge:darkEdge):(LightGlass?lightShadow:darkShadow);}
    }
    TextBlock Text(string s,double size,bool shadow=false){
        var t=Art.Text(s,size,LabelColor);t.TextAlignment=TextAlignment.Center;
        if(shadow)t.Effect=LabelShadow;
        return t;
    }
    static void Fade(UIElement element,double value){
        if(Desk.Testing||!SystemParameters.ClientAreaAnimation){element.Opacity=value;return;}
        element.BeginAnimation(OpacityProperty,new DoubleAnimation(value,TimeSpan.FromMilliseconds(125)));
    }
    public Frame(Box b){
        Model=b;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
        ShowActivated=false;ShowInTaskbar=false;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.Manual;FontFamily=Art.Face;
        SourceInitialized+=delegate{NativeLayer.Prepare(this);};
        UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        Resources.MergedDictionaries.Add(Art.Theme);Content=root;
        if(!Loose){
            root.Children.Add(plate);root.Children.Add(edge);root.Children.Add(indexMark);
            plate.SizeChanged+=delegate{Cut();};
            CreateHeader();
            delay.Interval=TimeSpan.FromMilliseconds(310);
            delay.Tick+=delegate{delay.Stop();if(Desk.Data.Hover&&IsMouseOver&&Folded&&!Desk.Busy&&!HeaderPending){transient=true;Build();}};
            closing.Interval=TimeSpan.FromMilliseconds(420);
            closing.Tick+=delegate{if(!transient||IsMouseOver){closing.Stop();return;}if(!Desk.Busy){closing.Stop();transient=false;Build();}};
            MouseEnter+=delegate{closing.Stop();if(Folded&&Desk.Data.Hover&&!HeaderPending)delay.Start();Fade(grip,.9);};
            MouseLeave+=delegate{delay.Stop();if(transient)closing.Start();Fade(grip,ClearPanel ? .44 : 0);};
            Closed+=delegate{closing.Stop();delay.Stop();if(resizeTimer!=null)resizeTimer.Stop();if(rescue!=null)rescue.Stop();};
        }
        viewer.Content=tiles;viewer.VerticalScrollBarVisibility=ScrollBarVisibility.Hidden;viewer.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        viewer.CanContentScroll=false;viewer.ScrollChanged+=delegate{UpdateThumb();ScheduleImages();};
        viewer.IsVisibleChanged+=delegate{ScheduleImages();};viewer.SizeChanged+=delegate{ScheduleImages();};
        Closed+=delegate{iconEpoch++;pendingImages.Clear();};
        viewer.PreviewMouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==tiles||e.OriginalSource==viewer){selected.Clear();PaintSelection();}};
        root.Children.Add(viewer);
        rail.Width=9;rail.HorizontalAlignment=HorizontalAlignment.Right;
        root.Children.Add(rail);rail.Children.Add(handle);
        var skin=new FrameworkElementFactory(typeof(Border));skin.SetValue(Border.CornerRadiusProperty,new CornerRadius(2));
        skin.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        handle.Template=new ControlTemplate(typeof(Thumb)){VisualTree=skin};
        handle.Width=3;Canvas.SetLeft(handle,3);
        handle.Background=Tone(86,!LightGlass);handle.MouseEnter+=delegate{handle.Background=Art.Solid(Accent);};
        handle.MouseLeave+=delegate{handle.Background=Tone(86,!LightGlass);};
        handle.DragDelta+=(s,e)=>{double free=rail.ActualHeight-handle.Height;if(free>0)viewer.ScrollToVerticalOffset(viewer.VerticalOffset+e.VerticalChange*viewer.ScrollableHeight/free);};
        rail.SizeChanged+=delegate{UpdateThumb();};
        pager=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,8)};
        root.Children.Add(pager);
        if(!Loose){
            grip.Width=19;grip.Height=17;grip.HorizontalAlignment=HorizontalAlignment.Right;grip.VerticalAlignment=VerticalAlignment.Bottom;
            grip.Margin=new Thickness(0,0,5,5);grip.Background=Brushes.Transparent;grip.Cursor=Cursors.SizeNWSE;
            grip.Child=new System.Windows.Shapes.Path{Data=Geometry.Parse("M2,10 L10,2 M7,10 L10,7"),Stroke=Tone(168,true),StrokeThickness=1.2,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            grip.MouseLeftButtonDown+=(s,e)=>{if(!Folded)Start(e,true);e.Handled=true;};
            root.Children.Add(grip);grip.Opacity=0;
        }
        PreviewMouseWheel+=(s,e)=>{
            var next=viewer.VerticalOffset-Math.Sign(e.Delta)*Row*(ListMode?2:1);
            viewer.ScrollToVerticalOffset(next);e.Handled=true;
        };
        MouseRightButtonUp+=(s,e)=>{if(!e.Handled)ShowMenu(null);e.Handled=true;};
        WatchGestures();
        MouseMove+=Track;MouseLeftButtonUp+=Finish;LostMouseCapture+=delegate{if(tracking)AbortTracking();};
        AllowDrop=true;DragOver+=Over;Drop+=Dropped;
        DragLeave+=delegate{DropFeedback(false);};
    }
    void CreateHeader(){
        header.VerticalAlignment=VerticalAlignment.Top;header.Background=Brushes.Transparent;
        foreach(double n in new[]{30.0,-1.0,0,0,0,0})header.ColumnDefinitions.Add(new ColumnDefinition{Width=n==0?GridLength.Auto:n<0?new GridLength(1,GridUnitType.Star):new GridLength(n)});
        emblem=Art.Put(header,Art.Flat(0,"编辑名称和外观",()=>Desk.Guard(()=>Editor.Show(Model)),Accent,28),0);
        title=Art.Put(header,Art.Text("",13.5,Art.Ink,true),1);title.Margin=new Thickness(4,0,4,0);
        counter=Art.Put(header,new Border{CornerRadius=new CornerRadius(6),Padding=new Thickness(6,1,6,1),VerticalAlignment=VerticalAlignment.Center,MinWidth=23,Height=19,Margin=new Thickness(3,0,5,0)},2);
        badge=Text("",11.5);badge.FontFamily=new FontFamily("Segoe UI");badge.FontWeight=FontWeights.SemiBold;counter.Child=badge;
        search=Art.Put(header,Art.Flat(15,"搜索桌面和本机",()=>Desk.Guard(Desk.Search),Art.Ink,24),3);
        extras=Art.Put(header,Art.Flat(14,"整理框菜单",()=>ShowMenu(null),Art.Ink,24),4);
        chevron=Art.Put(header,Art.Flat(12,"展开",Toggle,Art.Ink,24),5);
        header.MouseLeftButtonDown+=(s,e)=>{Start(e,false);e.Handled=true;};
        header.MouseEnter+=delegate{Fade(extras,1);};
        header.MouseLeave+=delegate{Fade(extras,.58);};
        extras.Opacity=.58;
        root.Children.Add(header);
        divider.Height=Desk.Dip(1);divider.VerticalAlignment=VerticalAlignment.Top;
        divider.IsHitTestVisible=false;root.Children.Add(divider);
    }
    public void Restyle(){
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(Art.Theme);
        if(!Loose)foreach(var control in new[]{emblem,extras,search,chevron})
            control.Style=(Style)Art.Theme[typeof(Button)];
        Build();
    }
    public void UpdateAccent(){
        if(Loose||Borderless||!Model.SystemBorder)return;
        PaintRim();Cut();
    }
    void PaintRim(){
        if(Borderless){plate.BorderBrush=divider.Background=null;return;}
        string color=Rim;
        bool system=Model.SystemBorder;
        plate.BorderBrush=system?(Brush)Art.Solid(color):new LinearGradientBrush(Art.ColorAt(color,82),Art.ColorAt(LightGlass?"#304840":"#F9FAFF",38),47);
        divider.Background=new LinearGradientBrush(Art.ColorAt(color,system?206:84),Art.ColorAt(system?color:LightGlass?"#29463E":"#F8FCFF",system?84:22),0);
    }
    void Plate(){
        int a=Model.Alpha;
        // Concentrate the tint behind the header and keep the rest of the plate translucent.
        double fade=Math.Min(.7,48/Height);
        var bg=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        bg.GradientStops.Add(new GradientStop(Art.ColorAt(LightGlass?"#FAFDFC":"#162225",Math.Min(246,a+(int)((255-a)*(LightGlass ? .64 : .52)))),0));
        if(!Folded)bg.GradientStops.Add(new GradientStop(Art.ColorAt(LightGlass?"#F4FAF8":"#141C1E",a),fade));
        bg.GradientStops.Add(new GradientStop(Art.ColorAt(LightGlass?"#F2F7F6":"#10181A",Folded?a+Math.Min(76,(255-a)/2):Math.Min(239,a+18)),1));
        plate.Background=ClearPanel?null:bg;
        PaintRim();
        plate.BorderThickness=new Thickness(Borderless?0:Desk.Dip(1));plate.Margin=Folded?new Thickness(3,3,3,1):new Thickness(2.5);
        plate.CornerRadius=Borderless?new CornerRadius(Folded?10:8):Folded?new CornerRadius(16):new CornerRadius(16,16,16,7);
        Cut();
    }
    void Cut(){
        bool flat=Desk.Data.SimpleFrames||Borderless;
        edge.Visibility=indexMark.Visibility=flat?Visibility.Collapsed:Visibility.Visible;
        if(flat){plate.Clip=null;return;}
        plate.CornerRadius=new CornerRadius(1.5);
        indexMark.Margin=new Thickness(4,Folded?12:14,0,0);
        indexMark.Background=Art.Solid(Model.ActiveLock?Lab.Orange:Rim);
        double w=plate.ActualWidth,h=plate.ActualHeight,s=Folded?8:11;
        if(w<60||h<20)return;
        var cut=new StreamGeometry();
        using(var c=cut.Open()){
            c.BeginFigure(new Point(0,0),true,true);
            c.PolyLineTo(new Point[]{new Point(w-s,0),new Point(w,s),new Point(w,h),new Point(s,h),new Point(0,h-s)},true,false);
        }
        cut.Freeze();plate.Clip=cut;
        edge.Margin=plate.Margin;edge.StrokeThickness=Desk.Dip(Model.SystemBorder?2:1);edge.Stroke=Art.Tint(Rim,Model.SystemBorder?255:141);
        var mark=new StreamGeometry();
        using(var c=mark.Open()){
            c.BeginFigure(new Point(w-s-14,.5),false,false);
            c.PolyLineTo(new[]{new Point(w-s,.5),new Point(w-.5,s),new Point(w-.5,s+2)},true,false);
            c.BeginFigure(new Point(.5,h-s-1),false,false);
            c.PolyLineTo(new[]{new Point(.5,h-s),new Point(s,h-.5),new Point(s+13,h-.5)},true,false);
        }
        mark.Freeze();edge.Data=mark;
    }
    void Header(){
        Plate();
        // Alpha zero on the open body lets the shell receive input. The title is a drag target.
        title.Foreground=Art.Solid(LabelColor);
        title.Effect=LabelShadow;
        search.Content=Art.Icon(15,LabelColor,16);extras.Content=Art.Icon(14,LabelColor,16);
        handle.Background=Tone(86,!LightGlass);
        ((System.Windows.Shapes.Path)grip.Child).Stroke=Tone(168,!LightGlass);
        dropHighlight=false;header.Background=ClearPanel?Tone(1):Brushes.Transparent;
        header.Effect=ClearPanel?darkEdge:null;
        header.Height=Folded?32:Bar-3;header.Margin=Folded?new Thickness(10,3,10,1):new Thickness(9,3,9,0);
        title.Text=Model.Caption;title.ToolTip=Model.Map?Model.Source:Model.Caption+"  ·  "+Model.Mode+(Model.ActiveLock?"  ·  位置已锁定":"");
        emblem.Content=Art.Icon(Model.Glyph,Accent,18);
        counter.Background=ClearPanel?Brushes.Transparent:Art.Tint(Accent,38);badge.Foreground=Art.Solid(Accent);
        counter.CornerRadius=new CornerRadius(Desk.Data.SimpleFrames?6:2);
        badge.FontFamily=new FontFamily(Desk.Data.SimpleFrames?"Segoe UI":"Consolas");
        badge.Text=Model.Loading?"…":!String.IsNullOrEmpty(Model.Filter)?visible.Count+"/"+Model.Paths.Count:Model.Paths.Count.ToString(Desk.Data.SimpleFrames?"0":"00");
        counter.ToolTip=String.IsNullOrEmpty(Model.Filter)?Model.Paths.Count+" 个项目":"只显示"+Model.Filter+"，右键可取消筛选";
        chevron.Content=Art.Icon(Folded?12:13,LabelColor,15);chevron.ToolTip=Folded?"展开":transient?"固定展开":"收起";
        divider.Margin=new Thickness(14,Bar-1,14,0);
        divider.Visibility=Folded||Borderless?Visibility.Collapsed:Visibility.Visible;
        grip.Visibility=(Folded||Locked)?Visibility.Collapsed:Visibility.Visible;
        grip.BeginAnimation(OpacityProperty,null);grip.Opacity=IsMouseOver?.9:ClearPanel ? .44 : 0;
        grip.Background=ClearPanel?Tone(5):Brushes.Transparent;
        Responsive();
    }
    void Responsive(){
        if(Loose)return;
        search.Visibility=Desk.Data.SearchButton&&Width>=221?Visibility.Visible:Visibility.Collapsed;
        counter.Visibility=Width>=192?Visibility.Visible:Visibility.Collapsed;
        extras.Visibility=Width>=175?Visibility.Visible:Visibility.Collapsed;
    }
    void UpdateThumb(){
        if(viewer.ScrollableHeight<1||rail.ActualHeight<1){handle.Visibility=Visibility.Hidden;return;}
        handle.Visibility=Visibility.Visible;
        handle.Height=Math.Min(rail.ActualHeight,Math.Max(20,Math.Min(55,rail.ActualHeight*viewer.ViewportHeight/Math.Max(1,viewer.ExtentHeight))));
        Canvas.SetTop(handle,(rail.ActualHeight-handle.Height)*viewer.VerticalOffset/viewer.ScrollableHeight);
    }
    public void Toggle(){
        if(Loose)return;
        Desk.Snapshot();transient=false;Model.Fold=!Model.Fold;Build();Desk.Changed();
    }
    void Fit(){
        var area=SystemParameters.WorkArea;
        if(Loose){
            Left=area.Left+8;Top=area.Top+6;
            double rows=Math.Max(1,Math.Floor((area.Height-6)/Row));
            Width=Math.Min(area.Width-8,LeftWidth(area.Height));
            Height=Math.Min(area.Height-6,rows*Row);
            return;
        }
        var screen=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(Model.X+Model.W/2,Model.Y+27)).WorkingArea;
        Width=Math.Max(146,Math.Min(Desk.Dip(screen.Width),Desk.Dip(Model.W)));
        Height=Folded?Bar:Math.Max(MinimumHeight,Math.Min(Desk.Dip(screen.Height),Desk.Dip(Model.H)));
        Left=Math.Max(Desk.Dip(screen.Left),Math.Min(Desk.Dip(screen.Right)-Width,Desk.Dip(Model.X)));
        Top=Math.Max(Desk.Dip(screen.Top),Math.Min(Desk.Dip(screen.Bottom)-Height,Desk.Dip(Model.Y)));
    }
    void LayoutItems(){
        if(Loose){
            int rows=(int)Math.Floor(Height/Row);
            var numCols=Math.Max(1,(int)Math.Round(Width/Column));
            int totalRows=Math.Max(rows,(int)Math.Ceiling(Desk.Data.Loose.Count/(double)numCols));
            tiles.Orientation=Orientation.Vertical;tiles.Height=totalRows*Row;tiles.Width=Width;
            tiles.ItemWidth=Column;tiles.ItemHeight=Row;tiles.HorizontalAlignment=HorizontalAlignment.Left;
            viewer.Margin=new Thickness(0);
        }else{
            int end=pager.Visibility==Visibility.Visible?35:11;
            viewer.Margin=new Thickness(ListMode?13:10,Bar+4,13,end);rail.Margin=new Thickness(0,Bar+6,4,end+5);
            tiles.Orientation=Orientation.Horizontal;
            var available=Math.Max(1,Width-viewer.Margin.Left-viewer.Margin.Right-1.5);
            int count=ListMode?1:Math.Max(1,(int)Math.Floor((available+2)/Column));
            double cell=available/count;
            tiles.ItemWidth=Double.NaN;tiles.ItemHeight=Double.NaN;
            double height=Row;
            double top=ListMode?0:Math.Max(0,(height-Picture-35)*.43);
            foreach(FrameworkElement item in tiles.Children){
                var file=item.Tag as string;
                item.Width=file==null?available:cell;
                if(file!=null){
                    item.Height=height;
                    if(!ListMode)((Border)item).Padding=new Thickness(1,top,1,0);
                }
            }
        }
    }
    void Paging(){
        int last=Math.Max(0,(visible.Count-1)/PageSize);
        pager.Children.Clear();pager.Visibility=Visibility.Collapsed;
        if(Loose||last==0){page=0;return;}
        page=Math.Min(last,page);pager.Visibility=Visibility.Visible;
        var prev=Art.Flat(21,"上一页",()=>{page--;Build();viewer.ScrollToTop();},Accent,23);prev.IsEnabled=page>0;
        prev.RenderTransformOrigin=new Point(.5,.5);prev.RenderTransform=new ScaleTransform(-1,1);
        var next=Art.Flat(21,"下一页",()=>{page++;Build();viewer.ScrollToTop();},Accent,23);next.IsEnabled=page<last;
        var label=Text((page+1)+" / "+(last+1),11.5,true);label.Margin=new Thickness(9,0,9,0);
        pager.Children.Add(prev);pager.Children.Add(label);pager.Children.Add(next);
    }
    public void Build(){
        if(!Loose&&!Desk.Data.Hover)transient=false;
        if(!Loose&&!Desk.Testing){
            if(Model.Recent)Activity.Tick();
            if(Model.Map&&!Folded&&(Model.Rev==0||Model.Reload!=DateTime.MaxValue))Desk.Soon();
        }
        Fit();if(Desk.Testing){Left=-16000;Top=-16000;}Title=Loose?"VesperfoldIcons":"Vesperfold · "+Model.Caption;
        visible=Loose?Catalog.OrderedLoose():Folded&&String.IsNullOrEmpty(Model.Filter)?Model.Paths.ToList():Catalog.Ordered(Model,Model.Paths);
        selected.IntersectWith(visible);
        if(!Loose)Header();
        viewer.Visibility=rail.Visibility=Folded?Visibility.Collapsed:Visibility.Visible;
        pager.Visibility=Visibility.Collapsed;
        iconEpoch++;pendingImages.Clear();tiles.Children.Clear();if(Folded)return;
        Paging();
        var shown=Loose?visible:visible.Skip(page*PageSize).Take(PageSize);
        string last=null;
        foreach(var p in shown){
            if(!Loose&&Model.Dates){
                string when=Catalog.Period(Catalog.Time(Model,p));
                if(when!=last){
                    var t=Art.Text(when,11,Accent,true);t.Margin=new Thickness(5,3,0,2);
                    t.Effect=LabelShadow;
                    tiles.Children.Add(new Border{Height=24,Child=t});last=when;
                }
            }
            tiles.Children.Add(Tile(p));
        }
        if(visible.Count==0&&!Loose){
            string msg=Model.Loading?"正在读取…":Model.Error.Length>0?Model.Error:!String.IsNullOrEmpty(Model.Filter)?"没有匹配项，点此清除筛选":
                Model.Map?"文件夹为空":Model.Recent?"暂无最近文档":ClearPanel?"拖到标题栏添加":Model.Frequent?"拖入项目或从 Vesperfold 打开应用":"拖入文件或快捷方式";
            var hint=Text(msg,11.5,true);hint.Opacity=.94;hint.Height=38;
            if(Model.Error.Length>0||Model.Filter.Length>0){
                hint.Cursor=Cursors.Hand;hint.MouseLeftButtonUp+=delegate{if(Model.Error.Length>0)Desk.MapFolder(null,Model);else Change(()=>Model.Filter="");};
            }
            tiles.Children.Add(hint);
        }
        LayoutItems();ScheduleImages();
    }
    void PaintTile(Border b){
        var file=b.Tag as string;if(file==null)return;
        bool marked=selected.Contains(file);
        b.Background=marked?Art.Tint(Accent,70):b.IsMouseOver?Tone(LightGlass?18:34,!LightGlass):ClearPanel?Brushes.Transparent:Tone(1);
        b.BorderBrush=marked?Art.Tint(Accent,175):b.IsMouseOver&&!Borderless?Tone(45,!LightGlass):Brushes.Transparent;
    }
    void PaintSelection(){foreach(var t in tiles.Children.OfType<Border>())PaintTile(t);}
    string[] Selection(string p){return visible.Where(x=>selected.Contains(x)||Desk.Eq(p,x)).ToArray();}
    void Select(string p,ModifierKeys mods){
        if((mods&ModifierKeys.Shift)!=0&&anchor!=null&&visible.Contains(anchor)){
            int a=visible.IndexOf(anchor),z=visible.IndexOf(p);
            if((mods&ModifierKeys.Control)==0)selected.Clear();
            if(z>=0)foreach(var file in visible.Skip(Math.Min(a,z)).Take(Math.Abs(z-a)+1))selected.Add(file);
        }else{
            if((mods&ModifierKeys.Control)!=0){if(!selected.Remove(p))selected.Add(p);}
            else{selected.Clear();selected.Add(p);}
            anchor=p;
        }
        PaintSelection();
    }
    Border Tile(string p){
        bool list=ListMode;
        var tile=new Border{Tag=p,CornerRadius=new CornerRadius(list?7:10),BorderThickness=new Thickness(Desk.Dip(1)),
            Padding=list?new Thickness(4,0,4,0):new Thickness(1,0,1,0)};
        PaintTile(tile);
        var content=new Grid();tile.Child=content;
        double side=Picture;
        var icon=new Grid{Width=side,Height=side,HorizontalAlignment=list?HorizontalAlignment.Left:HorizontalAlignment.Center,
            VerticalAlignment=list?VerticalAlignment.Center:VerticalAlignment.Top,Margin=new Thickness(0,list?0:Loose?2:2.5,0,0)};
        var img=new Image{Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
        ImageFor(icon,img,p,Desk.PX(side));icon.Children.Add(img);
        if(Desk.Data.Arrows&&!Desk.Special(p)&&(p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".url",StringComparison.OrdinalIgnoreCase))){
            double s=list?7:11;
            var arrow=new Border{Width=s,Height=s,Background=Art.Solid("#F2F6FF"),CornerRadius=new CornerRadius(2.5),
                VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,Child=Art.Icon(30,"#244876",s-1)};
            icon.Children.Add(arrow);
        }
        content.Children.Add(icon);
        bool pin=!Loose&&Model.Frequent&&Activity.Pinned(p);
        var txt=Text(Desk.Display(p),list?12.3:Loose?12.2:11.6,true);
        // Software rendering is inexpensive when static. Cache glyphs and their
        // shadow together so scrolling can reuse the rasterized labels.
        if(Desk.Data.Lightweight&&!list)txt.CacheMode=new BitmapCache{SnapsToDevicePixels=true};
        if(list){
            txt.TextAlignment=TextAlignment.Left;txt.Margin=new Thickness(24,0,pin?18:2,0);
        }else{
            txt.TextWrapping=TextWrapping.Wrap;txt.VerticalAlignment=VerticalAlignment.Top;
            txt.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;txt.LineHeight=Loose?14.6:13.5;
            txt.MaxHeight=Loose?30:28;txt.Margin=new Thickness(1,side+(Loose?6:5),1,0);
        }
        if(pin){
            var star=Art.Icon(7,Accent,13);star.HorizontalAlignment=HorizontalAlignment.Right;content.Children.Add(star);
        }
        if(ClearPanel){icon.Background=Tone(1);txt.Background=Tone(1);}
        content.Children.Add(txt);
        tile.ToolTip=Desk.Special(p)?Desk.Label(p):p;
        ToolTipService.SetInitialShowDelay(tile,750);
        tile.MouseEnter+=delegate{PaintTile(tile);};
        tile.MouseLeave+=delegate{PaintTile(tile);};
        Point start=new Point();bool canDrag=false,collapseOnClick=false;int firstPress=0;
        tile.MouseLeftButtonDown+=(sender,e)=>{
            e.Handled=true;start=e.GetPosition(this);
            var mods=Keyboard.Modifiers;collapseOnClick=mods==ModifierKeys.None&&selected.Contains(p)&&selected.Count>1;
            if(!collapseOnClick)Select(p,mods);
            bool open=mods==ModifierKeys.None&&SameFile(p,e.ClickCount,e.Timestamp);
            lastFile=null;firstPress=e.Timestamp;
            if(open){canDrag=false;selected.Clear();PaintSelection();Desk.Open(p);return;}
            canDrag=selected.Contains(p)&&tile.CaptureMouse();
        };
        tile.MouseLeftButtonUp+=(sender,e)=>{
            if(canDrag&&Keyboard.Modifiers==ModifierKeys.None&&new Rect(tile.RenderSize).Contains(e.GetPosition(tile))){
                lastFile=p;lastFileTime=firstPress;
            }
            if(canDrag&&collapseOnClick)Select(p,ModifierKeys.None);
            canDrag=false;tile.ReleaseMouseCapture();e.Handled=true;
        };
        tile.LostMouseCapture+=delegate{canDrag=false;};
        tile.MouseMove+=(sender,e)=>{
            if(canDrag&&e.LeftButton==MouseButtonState.Pressed&&(e.GetPosition(this)-start).Length>6){
                canDrag=false;tile.ReleaseMouseCapture();
                var files=Selection(p);var payload=new DataObject();
                payload.SetData(DragKey,String.Join("\n",files));
                var native=files.Where(Desk.Local).ToArray();
                if(native.Length>0)payload.SetFileDropList(ToFileDrop(native));
                try{Desk.Guard(()=>Desk.Drag(tile,payload,DragKey,files,Model));}
                finally{selected.Clear();PaintSelection();}
            }
        };
        tile.MouseRightButtonUp+=(sender,e)=>{e.Handled=true;if(!selected.Contains(p))Select(p,ModifierKeys.None);ShowMenu(p);};
        return tile;
    }
    static System.Collections.Specialized.StringCollection ToFileDrop(string[] paths){
        var set=new System.Collections.Specialized.StringCollection();set.AddRange(paths);return set;
    }
    void AbortTracking(){
        if(rescue!=null)rescue.Stop();
        tracking=Desk.Busy=false;CancelGesture();
        if(IsMouseCaptured)ReleaseMouseCapture();
        if(moved)SaveBounds();
    }
    void Start(MouseButtonEventArgs e,bool resize){
        if(Locked&&resize)return;
        var pt=System.Windows.Forms.Cursor.Position;
        initial=new Point(pt.X,pt.Y);left0=Left;top0=Top;width0=Width;height0=Height;
        moved=false;resizing=resize;
        desiredWidth=width0;desiredHeight=height0;
        tracking=Desk.Busy=CaptureMouse();
        if(tracking){
            if(rescue==null){
                rescue=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(310)};
                rescue.Tick+=delegate{
                    if(!tracking)rescue.Stop();
                    else if(Mouse.LeftButton==MouseButtonState.Released)AbortTracking();
                };
            }
            rescue.Start();
        }
    }
    void Attract(ref double x,ref double y){
        if(!Desk.Data.Snap||(Keyboard.Modifiers&ModifierKeys.Alt)!=0)return;
        double minX=8,minY=8,targetX=x,targetY=y;
        foreach(var b in Desk.Data.Boxes.Where(b=>b!=Model)){
            double l=Desk.Dip(b.X),t=Desk.Dip(b.Y),r=l+Desk.Dip(b.W),bottom=t+(b.Fold?36:Desk.Dip(b.H));
            if(y<bottom+8&&y+Height>t-8)foreach(double option in new[]{l,r,l-Width,r-Width})
                if(Math.Abs(x-option)<minX){minX=Math.Abs(x-option);targetX=option;}
            if(x<r+8&&x+Width>l-8)foreach(double option in new[]{t,bottom,t-Height,bottom-Height})
                if(Math.Abs(y-option)<minY){minY=Math.Abs(y-option);targetY=option;}
        }
        x=targetX;y=targetY;
    }
    void ApplySize(){
        if(resizeTimer!=null)resizeTimer.Stop();
        if(!resizing||!moved||Locked)return;
        if(Math.Abs(Width-desiredWidth)<.001&&Math.Abs(Height-desiredHeight)<.001)return;
        Width=desiredWidth;Height=desiredHeight;
        Responsive();LayoutItems();ScheduleImages();
    }
    void RequestSize(double width,double height){
        desiredWidth=width;desiredHeight=height;
        if(!Desk.Data.Lightweight){ApplySize();return;}
        // Merge bursts of raw pointer movement. A final synchronous flush in
        // SaveBounds keeps the saved size identical to the release position.
        if(resizeTimer==null){
            resizeTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
            resizeTimer.Tick+=delegate{ApplySize();};
        }
        if(!resizeTimer.IsEnabled)resizeTimer.Start();
    }
    void Track(object s,MouseEventArgs e){
        if(!tracking||e.LeftButton!=MouseButtonState.Pressed)return;
        var pt=System.Windows.Forms.Cursor.Position;
        double dx=(pt.X-initial.X)/Desk.Scale,dy=(pt.Y-initial.Y)/Desk.Scale;
        if(Math.Abs(dx)+Math.Abs(dy)<3&&!moved)return;
        if(!moved&&!Locked)Desk.Snapshot();
        if(!moved)CancelGesture();
        moved=true;if(Locked)return;
        if(resizing){
            var a=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(Desk.PX(Left),Desk.PX(Top))).WorkingArea;
            RequestSize(Math.Max(146,Math.Min(Desk.Dip(a.Right)-Left,width0+dx)),
                Math.Max(MinimumHeight,Math.Min(Desk.Dip(a.Bottom)-Top,height0+dy)));
        }else{
            var a=System.Windows.Forms.Screen.FromPoint(pt).WorkingArea;
            double x=left0+dx,y=top0+dy;
            Attract(ref x,ref y);
            if(Math.Abs(x-Desk.Dip(a.Left))<7)x=Desk.Dip(a.Left);
            if(Math.Abs(x+Width-Desk.Dip(a.Right))<7)x=Desk.Dip(a.Right)-Width;
            if(Math.Abs(y-Desk.Dip(a.Top))<7)y=Desk.Dip(a.Top);
            if(Math.Abs(y+Height-Desk.Dip(a.Bottom))<7)y=Desk.Dip(a.Bottom)-Height;
            Left=x;Top=y;
        }
    }
    void Finish(object s,MouseButtonEventArgs e){
        if(!tracking)return;
        var at=e.GetPosition(this);
        if(rescue!=null)rescue.Stop();
        tracking=Desk.Busy=false;ReleaseMouseCapture();
        if(moved){CancelGesture();SaveBounds();}
        else if(!resizing)EndGesture(at,e.Timestamp,Keyboard.Modifiers==ModifierKeys.None,true);
        else CancelGesture();
        e.Handled=true;
    }
    void SaveBounds(){
        if(resizing){ApplySize();resizing=false;}
        if(Loose||Locked)return;
        Model.X=Desk.PX(Left);Model.Y=Desk.PX(Top);Model.W=Desk.PX(Width);
        if(!Folded)Model.H=Desk.PX(Height);
        Fit();Model.X=Desk.PX(Left);Model.Y=Desk.PX(Top);Model.W=Desk.PX(Width);if(!Folded)Model.H=Desk.PX(Height);
        Plate();LayoutItems();Desk.Changed();
    }
    internal void DropFeedback(bool active){
        if(Loose||dropHighlight==active)return;
        dropHighlight=active;
        if(!active){
            if(ClearPanel)header.Background=Tone(1);
            Plate();return;
        }
        if(!Borderless)plate.BorderBrush=Art.Solid(Rim);
        if(ClearPanel)header.Background=Art.Tint("#254941",218);
        else plate.Background=Art.Tint(LightGlass?"#D5EAE5":"#16363F",Math.Min(226,Model.Alpha+72));
    }
    void Over(object s,DragEventArgs e){
        bool valid=e.Data.GetDataPresent(DragKey)||e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects=!valid||(!Loose&&Model.Recent)?DragDropEffects.None:e.AllowedEffects&(DragDropEffects.Link|DragDropEffects.Copy);
        if((e.Effects&DragDropEffects.Link)!=0&&(Loose||!Model.Map))e.Effects=DragDropEffects.Link;
        else if((e.Effects&DragDropEffects.Copy)!=0)e.Effects=DragDropEffects.Copy;
        DropFeedback(e.Effects!=DragDropEffects.None);
        if(e.GetPosition(this).Y>ActualHeight-22)viewer.ScrollToVerticalOffset(viewer.VerticalOffset+10);
        if(e.GetPosition(this).Y<Bar+8)viewer.ScrollToVerticalOffset(viewer.VerticalOffset-10);
        e.Handled=true;
    }
    void Dropped(object s,DragEventArgs e){
        Over(s,e);DropFeedback(false);
        if(e.Effects==DragDropEffects.None)return;
        string hit=null;bool after=false;
        foreach(FrameworkElement t in tiles.Children){
            if(!(t.Tag is string)||!new Rect(t.RenderSize).Contains(e.GetPosition(t)))continue;
            hit=(string)t.Tag;
            var local=e.GetPosition(t);
            after=(Loose||ListMode)?local.Y>t.ActualHeight/2:local.X>t.ActualWidth/2;
            break;
        }
        string[] items=null;
        if(e.Data.GetDataPresent(DragKey)){
            var value=e.Data.GetData(DragKey) as string;
            if(value!=null)items=value.Split('\n').Where(p=>Desk.Searchable().Contains(p,StringComparer.OrdinalIgnoreCase)).ToArray();
        }else if(e.Data.GetDataPresent(DataFormats.FileDrop))items=e.Data.GetData(DataFormats.FileDrop) as string[];
        if(items==null||items.Length==0)return;
        Desk.Guard(()=>Desk.DropAt(items,Model,hit,after));selected.Clear();PaintSelection();
    }
}
