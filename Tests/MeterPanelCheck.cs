using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

// Test the real WPF controls and view models without invoking the desktop host,
// enumerating disks, creating a NotifyIcon or starting a sampling thread.
internal static partial class Desk {
    internal static bool PanelIsolated {get{return Testing&&pump==null&&meter==null&&samplingMask==0&&tray==null;}}
    internal static void PanelTrayClick(){
        if(!Testing||Hub.Visible)throw new InvalidOperationException("tray preview must be a first open");
        ui=Dispatcher.CurrentDispatcher;
        TrayDoubleClick(null,new Forms.MouseEventArgs(Forms.MouseButtons.Left,2,0,0,0));
    }
}

internal static class MeterPanelCheck {
    static int checks;
    static void Check(bool ok,string text){
        if(!ok)throw new InvalidOperationException(text);
        Console.WriteLine("PASS "+text);checks++;
    }
    static void Pump(Window w){
        w.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        w.UpdateLayout();
        if(w.IsVisible&&(w.IsActive||w.Left>=-10000||w.Top>=-10000))
            throw new InvalidOperationException("preview is not isolated");
    }
    static void Display(Window w){
        Check(!w.ShowActivated&&!w.ShowInTaskbar&&w.Left< -10000&&w.Top< -10000,"offscreen "+w.Title);
        w.Show();Pump(w);
    }
    static IEnumerable<T> Nodes<T>(DependencyObject parent) where T:DependencyObject {
        if(parent is T)yield return (T)parent;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(T leaf in Nodes<T>(VisualTreeHelper.GetChild(parent,i)))yield return leaf;
    }
    static bool Shows(DependencyObject d,string text){
        return Nodes<TextBlock>(d).Any(t=>t.IsVisible&&t.Text.Contains(text));
    }
    static bool Reached(Window w,FrameworkElement e){
        var point=e.TranslatePoint(new Point(e.ActualWidth/2,e.ActualHeight/2),w);
        var hit=w.InputHitTest(point) as DependencyObject;
        return e.IsVisible&&e.IsEnabled&&hit!=null&&(hit==e||e.IsAncestorOf(hit));
    }
    static void FocusArea(Window w,FrameworkElement element){
        var scroll=Nodes<ScrollViewer>(w).FirstOrDefault(s=>s.IsAncestorOf(element)&&s.ScrollableHeight>0);
        if(scroll==null)return;
        var y=element.TranslatePoint(new Point(),(UIElement)scroll.Content).Y;
        scroll.ScrollToVerticalOffset(Math.Max(0,y-scroll.ViewportHeight/2));Pump(w);
    }
    sealed class Panel:IDisposable {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        readonly MeterPanel parent;
        public readonly Window W;
        public readonly MonitorOptions D;
        public readonly MonitorView View;
        public Panel(int width,int height,MonitorOptions options){
            Desk.Data.Monitor=options;
            parent=(MeterPanel)Activator.CreateInstance(typeof(MeterPanel),Private,null,new object[]{true,(double)width,(double)height},null);
            W=Field<Window>("window");D=Field<MonitorOptions>("draft");View=Field<MonitorView>("view");
            Display(W);
            Check(!ReferenceEquals(options,D)&&Desk.PanelIsolated,"editing an independent monitor draft");
        }
        public T Field<T>(string name){return (T)typeof(MeterPanel).GetField(name,Private).GetValue(parent);}
        public ButtonBase Find(string name){
            return Nodes<ButtonBase>(W).Single(b=>{
                var label=AutomationProperties.GetName(b);
                return label==name||label==name+" 已选"||label==name+" 未选"||(b.Content as string)==name;
            });
        }
        public void Click(string name){
            var b=Find(name);FocusArea(W,b);
            if(!Reached(W,b))throw new InvalidOperationException("button unreachable: "+name);
            // Invoke ToggleButton.OnClick as well as the routed Click callback.
            typeof(ButtonBase).GetMethod("OnClick",Private).Invoke(b,null);
            Pump(W);
        }
        public bool On(string name){return AutomationProperties.GetName(Find(name))==name+" 已选";}
        public int Effective {get{return Desk.LiveMask(D,true,true);}}
        public int Rows {get{return View.Children.OfType<FrameworkElement>().Count(c=>c.IsVisible);}}
        public void Dispose(){if(W.IsVisible)W.Close();}
    }
    static void Selections(){
        var original=new MonitorOptions{Mask=1};
        using(var p=new Panel(900,616,original)){
            Check(!p.D.Enabled&&p.On("关闭磁盘")&&!p.On("CPU 温度")&&!p.On("GPU 温度"),"no implicit optional metrics");
            p.Click("显示系统监控");p.Click("C:");p.Click("F:");
            Check(p.D.Drives=="CF"&&p.On("C:")&&p.On("F:")&&!p.On("总览")&&p.Rows==5,"two drives selected and reflected in preview");
            p.Click("磁盘读写");
            Check(p.Effective==33&&!p.On("磁盘读写")&&p.On("可用空间")&&p.Rows==3,"capacity only for both disks");
            p.Click("磁盘读写");p.Click("可用空间");
            Check(p.Effective==17&&p.On("磁盘读写")&&!p.On("可用空间")&&p.Rows==3,"read/write only for both disks");
            p.Click("关闭磁盘");
            Check(p.Effective==1&&p.On("关闭磁盘")&&!p.On("C:")&&p.D.Drives=="CF"&&p.Rows==1,"turn off disk activity while retaining letters");
            p.Click("磁盘读写");
            Check(p.On("C:")&&p.On("F:")&&p.Effective==17,"metric switch restores selected drives independently");
            p.Click("C:");p.Click("F:");
            Check(p.On("关闭磁盘")&&p.Effective==1,"deselecting final drive stops both disk services");
            p.Click("总览");
            Check(p.On("总览")&&p.D.Drives==""&&p.Rows==2&&p.Effective==17,"aggregate mode remembers I/O without capacity");
            p.Click("关闭磁盘");p.Click("CPU 温度");p.Click("CPU");
            Check(p.Effective==64&&p.Rows==1&&p.On("CPU 温度")&&!p.On("GPU 温度"),"CPU temperature without utilization");
            p.Click("GPU 温度");p.Click("CPU 温度");
            Check(p.Effective==128&&p.Rows==1&&!p.On("CPU 温度")&&p.On("GPU 温度"),"GPU temperature without CPU sensors");
            p.Click("CPU 温度");p.Click("收起并暂停采集");
            Check(p.D.Fold&&p.D.Mask==192&&p.Effective==0&&!p.View.IsVisible,"fold pauses both temperatures");
            p.Click("展开并恢复采集");p.Click("5 秒");
            Check(!p.D.Fold&&p.Effective==192&&p.D.Period==5&&p.Rows==2,"unfold keeps exact thermal selection");
            p.Click("显示系统监控");
            Check(!p.D.Enabled&&p.Effective==0&&p.D.Mask==192&&Desk.PanelIsolated,"master switch stops all sources");
            p.Click("取消");
            Check(!p.W.IsVisible&&Desk.Data.Monitor==original&&!original.Enabled&&original.Mask==1&&original.Drives=="","cancel never commits changes");
        }
    }
    static void DiskOnly(){
        using(var p=new Panel(680,480,new MonitorOptions{Enabled=true,Mask=48,Drives="CFZ"})){
            Check(p.On("Z: 离线")&&p.Rows==6,"offline drive can be explicitly removed");
            p.Click("Z: 离线");p.Click("关闭磁盘");
            Check(p.Effective==0&&p.D.Drives=="CF"&&p.D.Mask==48&&p.Field<CheckBox>("display").IsChecked==false,
                "disabling the only disk metrics turns off the widget without silently starting CPU");
            p.Click("CPU");
            Check(!p.D.Enabled&&p.D.Mask==49&&!p.Field<TextBlock>("diskHint").Text.Contains("只有磁盘"),
                "hidden widget leaves disk-only notice when another metric is selected");
            p.Click("CPU");
            Check(p.Field<TextBlock>("diskHint").Text.Contains("只有磁盘"),"hidden disk-only notice returns after deselecting CPU");
            p.Click("显示系统监控");
            Check(p.Effective==48&&p.Rows==4&&p.On("C:")&&p.On("F:"),"restore disk-only selection with master switch");
            Check(!p.Field<TextBlock>("diskHint").Text.Contains("已关闭整个组件"),"restored widget clears the disk-only shutdown notice");
        }
    }
    static void FitLabel(TextBlock t,FrameworkElement container){
        var probe=new TextBlock{Text=t.Text,FontFamily=t.FontFamily,FontSize=t.FontSize,FontStyle=t.FontStyle,FontWeight=t.FontWeight};
        TextOptions.SetTextFormattingMode(probe,TextOptions.GetTextFormattingMode(t));
        probe.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        var bounds=t.TransformToAncestor(container).TransformBounds(new Rect(t.RenderSize));
        if(t.ActualWidth+1.5<probe.DesiredSize.Width||bounds.Left< -1||bounds.Top< -1||
            bounds.Right>container.ActualWidth+1||bounds.Bottom>container.ActualHeight+1)
            throw new InvalidOperationException("clipped "+t.Text+" at "+bounds+" in "+container.RenderSize+" (needs "+probe.DesiredSize+")");
    }
    static void SmallPanel(int width,int height){
        using(var p=new Panel(width,height,new MonitorOptions{Enabled=true,Mask=255,Drives="CDEF",Compact=false})){
            var metrics=p.Field<Button[]>("metrics");
            FocusArea(p.W,metrics[0]);
            foreach(var b in metrics){
                if(!Reached(p.W,b))throw new InvalidOperationException("unreachable "+AutomationProperties.GetName(b));
                FitLabel(Nodes<TextBlock>(b).Single(),b);
            }
            Check(metrics.Length==8,"all metric controls fit "+width+" x "+height);
            p.Click("紧凑");
            var slider=Nodes<Slider>(p.W).Single(s=>AutomationProperties.GetName(s)=="面板宽度");
            FocusArea(p.W,slider);slider.Value=slider.Minimum;Pump(p.W);
            Check(Reached(p.W,slider)&&p.D.Width==230&&p.D.Compact&&p.Rows==14,"minimum compact preview with all four disks");
            p.Click("全透明背景");
            Check(p.D.ClearPanel&&!p.Field<Slider>("opacity").IsEnabled&&p.Field<TextBlock>("alphaText").Text=="0 %","clear background suppresses opacity control");
            p.Click("鼠标穿透");
            Check(p.D.ClickThrough&&Reached(p.W,Nodes<Button>(p.W).Single(b=>b.IsDefault))&&Reached(p.W,p.Find("取消")),
                "footer stays operable after scrolling and enabling wallpaper input");
            p.Click("取消");
        }
    }
    static void WorkArea(MeterWindow w,MonitorOptions options,int height){
        // Exercise the real fitted bounds without changing the monitor or DPI.
        var work=new System.Drawing.Rectangle(-1300,0,1200,Desk.PX(height));
        var bounds=MeterPlacement.Fit(work,-1250,0,Desk.PX(options.Width),Desk.PX(options.Height));
        typeof(MeterWindow).GetMethod("ApplyBounds",BindingFlags.NonPublic|BindingFlags.Instance)
            .Invoke(w,new object[]{options,bounds});
        Pump(w);
    }
    static void Wheel(Window w,UIElement at,int delta){
        // Raise only this preview's managed event, never OS mouse input.
        var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=UIElement.PreviewMouseWheelEvent};
        at.RaiseEvent(e);Pump(w);
        if(!e.Handled)throw new InvalidOperationException("overflow wheel was ignored");
    }
    static void Overflow(MeterWindow w,MonitorOptions initial){
        foreach(bool compact in new[]{true,false}){
            var options=initial.Copy();options.Compact=compact;options.ClearPanel=compact;
            int available=compact?172:575;
            WorkArea(w,options,available);
            var scroll=Nodes<ScrollViewer>(w).Single();
            var view=Nodes<MonitorView>(w).Single();
            var last=Nodes<TextBlock>(view).Single(t=>t.IsVisible&&t.Text.Contains("95.3"));
            var fold=Nodes<Button>(w).Single(b=>b.ToolTip as string=="收起并暂停采集");
            var titleAt=fold.TranslatePoint(new Point(),w);
            var lastAt=last.TranslatePoint(new Point(),w);
            Check(scroll.ScrollableHeight>0&&scroll.VerticalOffset==0&&lastAt.Y>w.ActualHeight&&Reached(w,fold),
                "only the body overflows "+available+" DIP work area");
            Check(Nodes<ScrollBar>(scroll).Any(bar=>bar.Orientation==Orientation.Vertical&&bar.IsVisible&&bar.ActualWidth>0),
                "overflow has a visible scroll indicator");
            foreach(var text in Nodes<TextBlock>(view).Where(t=>t.IsVisible&&t.Text.Length>0))FitLabel(text,view);
            Wheel(w,fold,-120);
            double offset=scroll.VerticalOffset;
            Check(Math.Abs(offset-(compact?24:42))<1,"one wheel notch moves one row");
            w.RenderValues();Pump(w);
            Check(Math.Abs(scroll.VerticalOffset-offset)<1,"refresh retains current scroll offset");
            Wheel(w,scroll,-2400);
            var bottom=last.TranslatePoint(new Point(0,last.ActualHeight),w);
            Check(bottom.Y<=w.ActualHeight+1&&bottom.Y>titleAt.Y+fold.ActualHeight&&
                fold.TranslatePoint(new Point(),w)==titleAt&&Reached(w,fold),"last temperature fits while title stays fixed");
            Wheel(w,scroll,2400);
            Check(scroll.VerticalOffset==0,"wheel returns to first metric");
            options.Fold=true;WorkArea(w,options,available);
            Check(!Nodes<ScrollViewer>(w).Any()&&!Nodes<MonitorView>(w).Any(),"fold removes the overflow subtree");
            options.Fold=false;WorkArea(w,options,available);
            Check(Nodes<ScrollViewer>(w).Single().ScrollableHeight>0,"unfold restores a working viewport");
            WorkArea(w,initial,600);
            Check(!Nodes<ScrollViewer>(w).Any()&&Nodes<MonitorView>(w).Single().ActualWidth>=209,
                "return to ordinary height restores full width and removes scrolling");
        }
    }
    static void Widget(){
        const double mb=1048576;
        var sample=new MachineSample{Cpu=99.9,Memory=99.9,Gpu=98.3,CpuTemperature=106.5,GpuTemperature=95.3,Up=9.87*mb,Down=1023*mb};
        foreach(char letter in "CDEF")sample.Volumes.Add(letter+":",new VolumeSample{
            ReadRate=1023*mb,WriteRate=9.87*mb,DiskTotal=1024*1024*mb,DiskFree=1023*1024*mb});
        Desk.MeterSamples.Add(sample);
        var m=new MonitorOptions{Width=230,Compact=true,Enabled=true,Mask=255,Drives="CDEF"};
        var w=new MeterWindow(true);
        // The preview deliberately disables the fold command. Exercise that
        // command on a separate unshown host which never acquires an HWND.
        var commands=new MeterWindow(false);
        try{
            Desk.Data.Monitor=m;w.Apply(m);Display(w);
            var view=Nodes<MonitorView>(w).Single();
            foreach(var t in Nodes<TextBlock>(view).Where(t=>t.IsVisible&&t.Text.Length>0))FitLabel(t,view);
            Check(Math.Abs(w.ActualWidth-230)<1&&Shows(view,"106.5")&&Shows(view,"95.3")&&
                view.TranslatePoint(new Point(0,view.ActualHeight),w).Y<=w.ActualHeight+1,"minimum compact card fits disk rates, capacities and temperatures");
            Overflow(w,m);
            foreach(string name in new[]{"收起并暂停采集","展开并恢复采集","关闭监控并停止采集"}){
                commands.Apply(Desk.Data.Monitor);
                var choice=commands.Menu().Items.OfType<MenuItem>().Single(c=>(string)c.Header==name);
                choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,choice));
                var next=Desk.Data.Monitor;
                bool shown=name=="展开并恢复采集";
                Check((Desk.LiveMask(next,true,true)!=0)==shown&&next.Enabled==(name!="关闭监控并停止采集")&&Desk.PanelIsolated,
                    "widget context command "+name);
                if(next.Enabled){w.Apply(next);Pump(w);}
            }
            Check(!commands.IsVisible&&commands.Hwnd==IntPtr.Zero,"command owner never acquired a native window");
        }finally{commands.Close();w.Close();Desk.MeterSamples.Clear();}
    }
    static void Tray(){
        Desk.Hidden=true;
        Desk.PanelTrayClick();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        var hub=Application.Current.Windows.OfType<Window>().Single(w=>w.Title.Contains("整理中心"));
        try{
            Pump(hub);
            Check(Hub.Visible&&hub.IsVisible&&Shows(hub,"我的桌面")&&Shows(hub,"新建整理框")&&Shows(hub,"未分组")&&
                Desk.Hidden&&Desk.PanelIsolated,"left tray double click opens an offscreen home page without revealing the desktop");
        }finally{hub.Close();Desk.Hidden=false;}
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        Desk.Home=Path.Combine(Path.GetTempPath(),"Vesperfold.Panel."+Guid.NewGuid().ToString("N"));
        Desk.Dirs=new[]{Path.Combine(Desk.Home,"Desktop"),Path.Combine(Desk.Home,"Public")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        Desk.Data=new Layout();Desk.Normalize();Desk.SetRendering(true);
        try{
            Selections();
            SmallPanel(760,490);SmallPanel(680,480);
            Art.SetDay(true);SmallPanel(386,460);Widget();Tray();DiskOnly();
            Check(Desk.PanelIsolated&&Desk.MeterSamples.Count==0&&!Hub.Visible,"no live worker or tray remained");
            Console.WriteLine("COMPLETE "+checks);return 0;
        }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}
