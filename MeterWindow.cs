using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using Bounds=System.Drawing.Rectangle;

// A desktop tool window, deliberately separate from the file/folder destinations.
internal sealed class MeterWindow : Window {
    readonly bool preview;
    readonly Grid host=new Grid(), ink=new Grid(), header=Art.GridOf(24,-1,0,0,0);
    readonly Border plate=new Border{Margin=new Thickness(2),CornerRadius=new CornerRadius(7)};
    MonitorView view;
    ScrollViewer overflow;
    TextBlock interval;
    Button fold;
    MonitorOptions settings;
    bool dragging,moved;
    System.Drawing.Point from;
    int x,y;
    public IntPtr Hwnd {get{return new WindowInteropHelper(this).Handle;}}
    public Bounds Position {get{return new Bounds(Desk.PX(Left),Desk.PX(Top),Desk.PX(Width),Desk.PX(Height));}}
    public MeterWindow(bool test){
        preview=test;
        Title="VesperfoldMonitor";WindowStyle=WindowStyle.None;AllowsTransparency=true;
        Background=Brushes.Transparent;ShowActivated=false;ShowInTaskbar=false;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.Manual;
        UseLayoutRounding=true;FontFamily=Art.Face;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        Content=host;host.Children.Add(plate);host.Children.Add(ink);ink.Children.Add(header);
        BuildHeader();
        if(preview)return;
        SourceInitialized+=delegate{NativeLayer.Prepare(this);UpdateInput();};
        header.MouseLeftButtonDown+=Start;
        MouseMove+=Track;MouseLeftButtonUp+=Finish;
        LostMouseCapture+=delegate{EndDrag(false);};
        MouseRightButtonUp+=(s,e)=>{if(!dragging){ShowMenu();e.Handled=true;}};
        Closed+=delegate{EndDrag(false);};
    }
    void BuildHeader(){
        header.Children.Clear();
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
        settings=m;
        Left=preview?-16000:Desk.Dip(r.X);Top=preview?-16000:Desk.Dip(r.Y);
        Width=Desk.Dip(r.Width);Height=Desk.Dip(r.Height);
        bool clipped=!m.Fold&&r.Height<Desk.PX(m.Height);
        header.Height=m.Fold?29:m.Compact?24:33;
        header.Margin=new Thickness(11,2,7,0);
        header.Cursor=Desk.Data.Locked||m.Locked?Cursors.Hand:Cursors.SizeAll;
        header.ToolTip=m.Fold?"点击展开并恢复采集":clipped?"滚轮查看更多指标，拖动标题移动，右键管理":"点击收起，拖动标题移动，右键管理";
        interval.Text=m.Fold?"已暂停":m.Period+" S";
        fold.Content=Art.Icon(m.Fold?12:13,Art.Ink,15);
        fold.ToolTip=m.Fold?"展开并恢复采集":"收起并暂停采集";
        System.Windows.Automation.AutomationProperties.SetName(fold,(string)fold.ToolTip);
        if(m.Fold||clipped!=(overflow!=null))RemoveBody();
        if(!m.Fold){
            if(view==null){
                view=new MonitorView{VerticalAlignment=VerticalAlignment.Top};
                // Keep the original, unscaled rows. Only a card taller than its
                // monitor needs a scrolling viewport, separate from the header.
                if(clipped){
                    overflow=new ScrollViewer{Content=view,Focusable=false,CanContentScroll=false,
                        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                        VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                    overflow.Resources[typeof(ScrollBar)]=Art.Theme[typeof(ScrollBar)];
                    ink.Children.Insert(0,overflow);
                    PreviewMouseWheel+=ScrollBody;
                }else ink.Children.Insert(0,view);
            }
            if(clipped)overflow.Margin=new Thickness(10,m.Compact?26:35,3,5);
            else view.Margin=new Thickness(10,m.Compact?26:35,10,0);
            view.Height=MonitorView.BodyHeight(m.Mask,m.Compact,m.Drives);
        }
        PaintSurface();RenderValues();
    }
    public void PaintSurface(){
        if(settings!=null)MonitorView.PaintSurface(settings,plate,ink,header,view);
    }
    public void RenderValues(){
        if(view!=null&&settings!=null&&!settings.Fold)view.Render(Desk.MeterSamples,settings.Mask,settings.Compact,settings.Drives);
    }
    void Toggle(){if(!preview)Desk.Guard(()=>Desk.ModifyMonitor(v=>v.Fold=!v.Fold));}
    void Start(object s,MouseButtonEventArgs e){
        if(dragging||Desk.Busy||Desk.Closing)return;
        from=Forms.Cursor.Position;x=Desk.PX(Left);y=Desk.PX(Top);moved=false;
        dragging=Desk.Busy=CaptureMouse();e.Handled=true;
    }
    void Track(object s,MouseEventArgs e){
        if(!dragging)return;
        if(e.LeftButton!=MouseButtonState.Pressed){EndDrag(false);return;}
        var pt=Forms.Cursor.Position;
        int dx=pt.X-from.X,dy=pt.Y-from.Y;
        if(!moved&&Math.Abs(dx)+Math.Abs(dy)<Desk.PX(3))return;
        moved=true;if(Desk.Data.Locked||settings.Locked)return;
        var a=Forms.Screen.FromPoint(pt).WorkingArea;
        var b=MeterPlacement.Fit(a,x+dx,y+dy,Desk.PX(Width),Desk.PX(Height));
        Left=Desk.Dip(b.X);Top=Desk.Dip(b.Y);
    }
    void Finish(object s,MouseButtonEventArgs e){
        if(!dragging)return;
        e.Handled=true;EndDrag(true);
    }
    void EndDrag(bool click){
        if(!dragging)return;
        dragging=Desk.Busy=false;
        if(IsMouseCaptured)ReleaseMouseCapture();
        if(Desk.Closing||!IsVisible||!Object.ReferenceEquals(settings,Desk.Data.Monitor))return;
        if(!moved){if(click)Toggle();return;}
        if(Desk.Data.Locked||settings.Locked)return;
        var r=Position;
        if(r.X==x&&r.Y==y)return;
        Desk.Guard(()=>Desk.ModifyMonitor(m=>{m.Positioned=true;m.X=r.X;m.Y=r.Y;}));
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
        Art.Command(menu,"锁定位置",()=>Desk.ModifyMonitor(v=>v.Locked=!v.Locked),-1,m.Locked||Desk.Data.Locked).IsEnabled=!Desk.Data.Locked;
        Art.Command(menu,"恢复自动位置",()=>Desk.ModifyMonitor(v=>v.Positioned=false),29).IsEnabled=m.Positioned&&!Desk.Data.Locked&&!m.Locked;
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
