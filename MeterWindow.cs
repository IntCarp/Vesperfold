using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Bounds=System.Drawing.Rectangle;

// A desktop tool window, deliberately separate from the file/folder destinations.
internal sealed class MeterWindow : Window {
    readonly bool preview;
    readonly Grid host=new Grid(), ink=new Grid(), header=Art.GridOf(24,-1,0,0,0);
    readonly Border plate=new Border{Margin=new Thickness(2),CornerRadius=new CornerRadius(7)};
    readonly Border grip=new Border{Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Right,
        VerticalAlignment=VerticalAlignment.Bottom,Cursor=Cursors.SizeNWSE,ToolTip="拖动调整大小，右键可恢复自动尺寸"};
    readonly System.Windows.Shapes.Path hatch=new System.Windows.Shapes.Path{
        Data=Geometry.Parse("M9,21 L21,9 M15,21 L21,15"),StrokeThickness=1.45,
        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,IsHitTestVisible=false};
    MonitorView view;
    ScrollViewer overflow;
    TextBlock interval;
    Button fold;
    MonitorOptions settings;
    bool dragging,moved,resizing;
    Point? lockedTap;
    bool LayoutLocked {get{return Desk.Data.Locked||settings.Locked;}}
    System.Drawing.Point from;
    Bounds origin,work,pending;
    DispatcherTimer redraw,rescue;
    double natural;
    public IntPtr Hwnd {get{return new WindowInteropHelper(this).Handle;}}
    public Bounds Position {get{return new Bounds(Desk.PX(Left),Desk.PX(Top),Desk.PX(Width),Desk.PX(Height));}}
    // Locking an automatically placed widget must pin the original location,
    // even if a drag has already previewed another location on the screen.
    internal Bounds LockAnchor {get{return dragging?origin:Position;}}
    public MeterWindow(bool test){
        preview=test;
        Title="VesperfoldMonitor";WindowStyle=WindowStyle.None;AllowsTransparency=true;
        Background=Brushes.Transparent;ShowActivated=false;ShowInTaskbar=false;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.Manual;
        UseLayoutRounding=true;FontFamily=Art.Face;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        Content=host;host.Children.Add(plate);host.Children.Add(ink);ink.Children.Add(header);
        grip.Child=hatch;host.Children.Add(grip);
        System.Windows.Automation.AutomationProperties.SetName(grip,"调整系统监控大小");
        BuildHeader();
        LostMouseCapture+=delegate{if(!IsMouseCaptured)EndDrag(false);};
        IsVisibleChanged+=delegate{if(!IsVisible)EndDrag(false);};
        Closed+=delegate{EndDrag(false);};
        if(preview)return;
        SourceInitialized+=delegate{NativeLayer.Prepare(this);UpdateInput();};
        header.MouseLeftButtonDown+=(s,e)=>Start(e,false);
        header.MouseLeave+=delegate{lockedTap=null;};
        grip.MouseLeftButtonDown+=(s,e)=>Start(e,true);
        MouseMove+=Track;MouseLeftButtonUp+=Finish;
        MouseRightButtonUp+=(s,e)=>{if(!dragging){ShowMenu();e.Handled=true;}};
    }
    void BuildHeader(){
        header.Children.Clear();
        // An all-zero alpha pixel would pass through a layered HWND. Keep
        // the very corner draggable even on a completely clear background.
        grip.Background=Art.Tint(Art.Ink,1);
        hatch.Stroke=Art.Tint(Art.Ink,147);
        interval=Lab.Mono("",11,Art.Mint,true);
        header.Background=Art.Tint(Art.Bg,1);
        header.VerticalAlignment=VerticalAlignment.Top;
        var logo=Art.Put(header,Art.Icon(32,Art.Mint,16),0);
        logo.HorizontalAlignment=HorizontalAlignment.Left;
        Art.Put(header,Art.Text("系统监控",12.5,Art.Ink,true),1);
        Art.Put(header,interval,2).Margin=new Thickness(0,0,8,0);
        Art.Put(header,Art.Flat(23,"监控设置",()=>Desk.Guard(MeterPanel.Open),Art.Ink,22),3);
        fold=Art.Put(header,Art.Flat(13,"收起并暂停采集",Toggle,Art.Ink,22),4);
    }
    public void Restyle(){
        // The sampler, the desktop window and its click-through state stay untouched.
        BuildHeader();
        RemoveBody();
        if(settings!=null)Apply(settings);
    }
    public void UpdateInput(){
        if(!preview&&Hwnd!=IntPtr.Zero&&settings!=null)NativeLayer.ClickThrough(this,settings.ClickThrough);
    }
    public void Apply(MonitorOptions m){
        ApplyBounds(m,MeterPlacement.Resolve(m));
    }
    void RemoveBody(){
        if(overflow!=null){
            PreviewMouseWheel-=ScrollBody;
            ink.Children.Remove(overflow);overflow=null;
        }else if(view!=null)ink.Children.Remove(view);
        view=null;
    }
    void ScrollBody(object sender,MouseWheelEventArgs e){
        if(overflow==null||settings.ClickThrough||dragging||e.Delta==0)return;
        double step=MonitorView.BodyHeight(1,settings.Compact);
        overflow.ScrollToVerticalOffset(overflow.VerticalOffset-step*e.Delta/120.0);
        e.Handled=true;
    }
    void ApplyBounds(MonitorOptions m,Bounds r){
        // A settings update supersedes any uncommitted mouse preview.
        lockedTap=null;
        if(dragging)StopDrag();
        settings=m;
        Left=preview?-16000:Desk.Dip(r.X);Top=preview?-16000:Desk.Dip(r.Y);
        Width=Desk.Dip(r.Width);Height=Desk.Dip(r.Height);
        bool canResize=!LayoutLocked&&!m.Fold&&!m.ClickThrough;
        grip.IsEnabled=grip.IsHitTestVisible=canResize;
        grip.Visibility=canResize?Visibility.Visible:Visibility.Collapsed;
        header.Height=m.Fold?29:m.Compact?24:33;
        header.Margin=new Thickness(11,2,7,0);
        header.Cursor=LayoutLocked?Cursors.Hand:Cursors.SizeAll;
        interval.Text=m.Fold?"已暂停":m.Period+" S";
        fold.Content=Art.Icon(m.Fold?12:13,Art.Ink,15);
        fold.ToolTip=m.Fold?"展开并恢复采集":"收起并暂停采集";
        System.Windows.Automation.AutomationProperties.SetName(fold,(string)fold.ToolTip);
        LayoutBody(m,r.Height,true);
    }
    void LayoutBody(MonitorOptions m,int pixels,bool refresh){
        if(refresh)natural=m.NaturalHeight;
        bool clipped=!m.Fold&&pixels<Desk.PX(natural);
        header.ToolTip=m.Fold?"点击展开并恢复采集":clipped?"滚轮查看更多指标，右键管理":
            LayoutLocked?"已锁定位置和大小，点击收起，右键管理":"点击收起，拖动标题移动，右键管理";
        if(m.Fold||clipped!=(overflow!=null))RemoveBody();
        if(!m.Fold){
            if(view==null){
                refresh=true;
                view=new MonitorView{VerticalAlignment=VerticalAlignment.Top};
                if(clipped){
                    overflow=new ScrollViewer{Content=view,Focusable=false,CanContentScroll=false,
                        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                    var scrollStyle=new Style(typeof(ScrollBar),(Style)Art.Theme[typeof(ScrollBar)]);
                    scrollStyle.Setters.Add(new Setter(MarginProperty,new Thickness(0,0,0,19)));
                    overflow.Resources[typeof(ScrollBar)]=scrollStyle;
                    ink.Children.Insert(0,overflow);
                    PreviewMouseWheel+=ScrollBody;
                }else ink.Children.Insert(0,view);
            }
            if(clipped)overflow.Margin=new Thickness(10,m.Compact?26:35,3,5);
            else view.Margin=new Thickness(10,m.Compact?26:35,10,0);
        }
        if(refresh){PaintSurface();RenderValues();}
        if(view!=null){
            double height=Math.Max(natural,Desk.Dip(pixels))-(m.Compact?31:45);
            if(refresh)m.FitRows(view,height);else view.Height=height;
        }
    }
    public void PaintSurface(){
        if(settings!=null)MonitorView.PaintSurface(settings,plate,ink,header,view);
    }
    public void RenderValues(){
        if(view!=null&&settings!=null&&!settings.Fold)view.Render(Desk.MeterSamples,settings.Mask,settings.Compact,settings.Drives);
    }
    void Toggle(){if(!preview)Desk.Guard(()=>Desk.ModifyMonitor(v=>v.Fold=!v.Fold));}
    bool CanDrag(bool resize){
        return !Desk.Closing&&Object.ReferenceEquals(settings,Desk.Data.Monitor)&&!settings.ClickThrough&&
            !LayoutLocked&&(!resize||!settings.Fold);
    }
    void Start(MouseButtonEventArgs e,bool resize){
        lockedTap=null;
        if(dragging||Desk.Busy||Desk.Closing||settings.ClickThrough||(resize&&settings.Fold))return;
        if(LayoutLocked){
            // A deliberate header click can still fold the widget. Do not
            // capture the mouse or start a desktop drag while locked.
            if(!resize){lockedTap=e.GetPosition(header);e.Handled=true;}
            return;
        }
        if(!CanDrag(resize))return;
        var start=Position;
        var area=Forms.Screen.FromRectangle(start).WorkingArea;
        var pointer=Forms.Cursor.Position;
        if(!CaptureMouse())return;
        BeginDrag(resize,pointer,start,area);e.Handled=true;
        if(!dragging){ReleaseMouseCapture();return;}
        if(rescue==null){
            rescue=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
            rescue.Tick+=delegate{if(!CanDrag(resizing)||!IsMouseCaptured||Mouse.LeftButton!=MouseButtonState.Pressed)EndDrag(false);};
        }
        rescue.Start();
    }
    void BeginDrag(bool resize,System.Drawing.Point pointer,Bounds start,Bounds area){
        if(dragging||Desk.Busy||!CanDrag(resize))return;
        resizing=resize;from=pointer;origin=pending=start;work=area;
        moved=false;dragging=Desk.Busy=true;
    }
    bool StillTap(MouseEventArgs e){
        if(!lockedTap.HasValue)return false;
        var delta=e.GetPosition(header)-lockedTap.Value;
        return Math.Abs(delta.X)+Math.Abs(delta.Y)<3;
    }
    void Track(object s,MouseEventArgs e){
        if(lockedTap.HasValue&&(e.LeftButton!=MouseButtonState.Pressed||!StillTap(e)))lockedTap=null;
        if(!dragging)return;
        if(e.LeftButton!=MouseButtonState.Pressed){EndDrag(false);return;}
        Follow(Forms.Cursor.Position);
    }
    void Follow(System.Drawing.Point pt){
        if(!dragging)return;
        if(!CanDrag(resizing)){EndDrag(false);return;}
        int dx=pt.X-from.X,dy=pt.Y-from.Y;
        if(!moved&&Math.Abs(dx)+Math.Abs(dy)<(resizing?1:Desk.PX(3)))return;
        moved=true;
        if(resizing){
            pending=MeterPlacement.Resize(work,origin,dx,dy,settings);
            if(redraw==null){
                redraw=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
                redraw.Tick+=delegate{
                    redraw.Stop();
                    if(!dragging||!resizing)return;
                    if(CanDrag(true))FlushSize();else EndDrag(false);
                };
            }
            if(!redraw.IsEnabled)redraw.Start();
            return;
        }
        var a=preview?work:Forms.Screen.FromPoint(pt).WorkingArea;
        pending=MeterPlacement.Fit(a,origin.X+dx,origin.Y+dy,Desk.PX(Width),Desk.PX(Height));
        if(!preview){Left=Desk.Dip(pending.X);Top=Desk.Dip(pending.Y);}
    }
    void FlushSize(){
        if(Desk.PX(Width)!=pending.Width)Width=Desk.Dip(pending.Width);
        if(Desk.PX(Height)==pending.Height)return;
        Height=Desk.Dip(pending.Height);
        LayoutBody(settings,pending.Height,false);
    }
    void Finish(object s,MouseButtonEventArgs e){
        if(lockedTap.HasValue){
            bool click=StillTap(e)&&LayoutLocked&&header.IsMouseOver&&!Desk.Busy&&!Desk.Closing;
            lockedTap=null;e.Handled=true;
            if(click)Toggle();
            return;
        }
        if(!dragging)return;
        e.Handled=true;
        Follow(Forms.Cursor.Position);
        EndDrag(true);
    }
    void StopDrag(){
        if(redraw!=null)redraw.Stop();
        if(rescue!=null)rescue.Stop();
        dragging=Desk.Busy=false;
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
    void EndDrag(bool click){
        lockedTap=null;
        if(!dragging)return;
        StopDrag();
        if(Desk.Closing||!IsVisible)return;
        if(!CanDrag(resizing)){
            // A lock change can precede ApplyBounds or the queued render.
            // Discard both the last rendered preview and any pending delta.
            if(Object.ReferenceEquals(settings,Desk.Data.Monitor))ApplyBounds(settings,origin);
            else Apply(Desk.Data.Monitor);
            return;
        }
        if(resizing){
            if(!moved||settings.Fold||settings.ClickThrough)return;
            FlushSize();
            if(pending.Size==origin.Size)return;
            var saved=pending;
            // One transaction for undo, persistence and desktop icon reflow.
            Desk.Guard(()=>Desk.ModifyMonitor(m=>{
                m.Pin(saved);
                m.Width=(int)Math.Round(Desk.Dip(saved.Width));
                if(saved.Height!=origin.Height||Desk.PX(m.Height)!=origin.Height)
                    m.CustomHeight=(int)Math.Round(Desk.Dip(saved.Height));
            }));
            return;
        }
        if(!moved){if(click)Toggle();return;}
        var r=preview?pending:Position;
        if(r.X==origin.X&&r.Y==origin.Y)return;
        Desk.Guard(()=>Desk.ModifyMonitor(m=>m.Pin(r)));
    }
    internal ContextMenu Menu(){
        var menu=new ContextMenu();Art.AddMenuStyles(menu);
        var m=settings;
        Art.Command(menu,"监控设置…",()=>Desk.Guard(MeterPanel.Open),23);
        Art.Command(menu,m.Fold?"展开并恢复采集":"收起并暂停采集",Toggle,m.Fold?12:13);
        Art.Command(menu,"紧凑显示",()=>Desk.ModifyMonitor(v=>v.Compact=!v.Compact),-1,m.Compact);
        Art.Rule(menu);
        Art.Command(menu,"无边框",()=>Desk.ModifyMonitor(v=>v.Borderless=!v.Borderless),-1,m.Borderless);
        Art.Command(menu,"全透明背景",()=>Desk.ModifyMonitor(v=>v.ClearPanel=!v.ClearPanel),-1,m.ClearPanel);
        Art.Command(menu,"边框跟随 Windows 强调色",()=>Desk.ModifyMonitor(v=>v.UseAccent=!v.UseAccent),-1,m.UseAccent);
        Art.Rule(menu);
        Art.Command(menu,"锁定位置和大小",()=>{if(!Desk.Data.Locked)Desk.ModifyMonitor(v=>v.Locked=!v.Locked);},-1,LayoutLocked).IsEnabled=!Desk.Data.Locked;
        Art.Command(menu,"恢复自动位置",()=>Desk.ModifyMonitor(v=>v.Positioned=false),29).IsEnabled=m.Positioned&&!Desk.Data.Locked&&!m.Locked;
        Art.Command(menu,"恢复自动尺寸",()=>Desk.ModifyMonitor(v=>v.ResetSize()),29).IsEnabled=
            m.Width!=MonitorOptions.DefaultWidth||m.CustomHeight!=0;
        Art.Command(menu,"鼠标穿透",()=>{Desk.ModifyMonitor(v=>v.ClickThrough=true);
            Desk.Notify("已开启监控鼠标穿透。右键托盘图标，选择“系统监控”可恢复鼠标操作。");},27);
        Art.Rule(menu);
        Art.Command(menu,"关闭监控并停止采集",()=>Desk.ModifyMonitor(v=>v.Enabled=false),16);
        return menu;
    }
    void ShowMenu(){
        var menu=Menu();menu.Placement=PlacementMode.MousePoint;
        Desk.Guard(()=>MenuDismiss.Show(this,menu));
    }
}
