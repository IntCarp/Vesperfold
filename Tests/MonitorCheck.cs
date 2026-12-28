using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RectPx=System.Drawing.Rectangle;
using PosPx=System.Drawing.Point;

// Independently compiled test assembly. This entry point never executes the
// tray, the shell icon takeover, startup registration or desktop positioning.
internal static partial class Desk {
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr handle,int index);
    static int tested;
    static void Verify(bool ok,string name){
        if(!ok)throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);tested++;
    }
    static void Flush(){ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));}
    static bool Until(Func<bool> test,int timeout){
        var timer=Stopwatch.StartNew();
        do{Flush();if(test())return true;Thread.Sleep(12);}while(timer.ElapsedMilliseconds<timeout);
        Flush();return test();
    }
    static void Readings(string reason){
        SyncSampling();
        Verify(Until(()=>samples.Count!=0,8000)&&samplingMask==Data.Monitor.Mask,reason+" starts one visible feed");
    }
    static void Halt(string reason){
        SyncSampling();
        Verify(samplingMask==0&&samples.Count==0&&(pump==null||pump.WaitIdle(3500)),reason+" clears readings and releases worker");
        Flush();Verify(samples.Count==0,reason+" rejects pending sample");
    }
    static void MeasureInterval(string tag,int milliseconds){
        var p=Process.GetCurrentProcess();p.Refresh();
        double consumed=p.TotalProcessorTime.TotalMilliseconds;
        var clock=Stopwatch.StartNew();
        // Use the WPF message loop. No polling loop during resource measurement.
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
        p.Refresh();double elapsed=clock.Elapsed.TotalMilliseconds;
        consumed=p.TotalProcessorTime.TotalMilliseconds-consumed;
        Console.WriteLine("MEASURE {0} elapsed={1:0}ms CPU={2:0.00}ms allCPUs={3:0.0000}% threads={4} WS={5:0.00}MiB private={6:0.00}MiB handles={7} samples={8} workerIdle={9}",
            tag,elapsed,consumed,100*consumed/elapsed/Environment.ProcessorCount,p.Threads.Count,p.WorkingSet64/1048576d,p.PrivateMemorySize64/1048576d,
            p.HandleCount,samples.Count,pump==null||pump.WaitIdle(0));
        p.Dispose();
    }
    static void Race(){
        using(var ready=new AutoResetEvent(false)){
            int callbacks=0;
            Action delayed=null;
            using(var queue=new MeterPump(a=>{delayed=a;ready.Set();},v=>callbacks++)){
                queue.Configure(2,5);
                Verify(ready.WaitOne(6000),"sample queued for main thread");
                queue.Configure(0,5);
                Verify(queue.WaitIdle(1500),"stopping interrupts five-second wait");
                delayed();Verify(callbacks==0,"queued dispatch invalidated by stop");
                for(int i=0;i<30;i++){queue.Configure(2,5);queue.Configure(0,5);}
                Verify(queue.WaitIdle(3500),"rapid toggle settles without worker");
                if(delayed!=null)delayed();
                Verify(callbacks==0,"no delivery after rapid disable");
            }
        }
    }
    static void DragStep(MeterWindow window,string name,params object[] args){
        typeof(MeterWindow).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(window,args);
    }
    static void ResizeCheck(){
        // Drive the real resize state machine after the capture boundary.
        // No system input, capture, disk writes or native positioning here.
        Testing=true;Data=new Layout{Managed=false,Locked=true};
        var w=new MeterWindow(true);
        try {
            var old=Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<Layout><Monitor Width=\"310\" Mask=\"511\" /></Layout>"))).Monitor;
            Verify(old.Width==310&&old.CustomHeight==0&&old.Height==old.NaturalHeight,"legacy monitor has automatic height");
            Verify(!System.Text.Encoding.UTF8.GetString(Encode(Data)).Contains("CustomHeight"),"automatic height omitted in XML");
            var config=new MonitorOptions{Width=1090,CustomHeight=-4};
            config.Normalize();
            Verify(config.Width==1090&&config.CustomHeight==0,"wide monitor supported and malformed height normalized");
            var scale=Scale;
            try{
                foreach(double zoom in new[]{1d,1.25,1.5,1.75,2.0}){
                    Scale=zoom;
                    var work=new RectPx(-2560,-410,1999,1451);
                    var first=new RectPx(-2351,-383,PX(261),PX(240));
                    var max=MeterPlacement.Resize(work,first,9000,9000,config);
                    var min=MeterPlacement.Resize(work,first,-9000,-9000,config);
                    Verify(max.Location==first.Location&&work.Contains(max)&&work.Right-max.Right<=2&&work.Bottom-max.Bottom<=2&&
                        PX(Math.Round(Dip(max.Width)))==max.Width&&PX(Math.Round(Dip(max.Height)))==max.Height,
                        "anchored work area and exact DIP round-trip "+zoom);
                    Verify(min.Location==first.Location&&min.Width==PX(MonitorOptions.MinWidth)&&min.Height==PX(config.MinHeight),
                        "size floor on negative monitor "+zoom);
                }
            }finally{Scale=scale;}
            var m=Data.Monitor;
            m.Enabled=true;m.Mask=511;m.Locked=true;m.ClearPanel=true;m.Drives="CF";
            w.Apply(m);w.Show();Flush();
            var grip=Children<Border>(w).Single(b=>b.Cursor==Cursors.SizeNWSE);
            Func<double,bool> hit=d=>ReferenceEquals(w.InputHitTest(new Point(w.ActualWidth-d,w.ActualHeight-d)),grip);
            var area=new RectPx(-PX(1450),-PX(190),PX(1320),PX(990));
            var start=new RectPx(area.X+PX(22),area.Y+PX(31),PX(w.Width),PX(w.Height));
            var pointer=new PosPx(start.Right-4,start.Bottom-6);
            var delta=new PosPx(pointer.X+PX(40),pointer.Y+PX(20));
            foreach(int locks in new[]{3,2,1}){
                Data.Locked=(locks&2)!=0;m.Locked=(locks&1)!=0;
                w.Apply(m);Flush();
                Verify(!grip.IsVisible&&!grip.IsHitTestVisible&&!grip.IsEnabled&&!hit(1)&&!hit(20),
                    "layout lock removes and disables grip "+locks);
                var action=w.Menu().Items.OfType<MenuItem>().Single(i=>(string)i.Header=="锁定位置和大小");
                Verify(action.IsChecked&&action.IsEnabled==!Data.Locked,"individual lock obeys global override "+locks);
                foreach(bool resize in new[]{false,true}){
                    DragStep(w,"BeginDrag",resize,pointer,start,area);
                    Verify(!Busy,"locked gesture refused before capture "+resize+" "+locks);
                    DragStep(w,"Follow",delta);DragStep(w,"EndDrag",true);Flush();
                    Verify(!Busy&&!HasUndo&&!dirty&&!m.Positioned&&!m.Fold&&w.Position.Size==start.Size,
                        "rejected gesture never moves, resizes, folds, or saves "+resize+" "+locks);
                }
            }
            Data.Locked=m.Locked=false;w.Apply(m);Flush();
            Verify(hit(.25)&&hit(21.9)&&grip.ActualWidth>=22&&grip.ActualHeight>=22&&
                grip.IsEnabled&&grip.IsHitTestVisible&&((SolidColorBrush)grip.Background).Color.A>0,
                "unlock restores both outside edges of the clear grip");
            var hatch=(System.Windows.Shapes.Path)grip.Child;
            Verify(hatch.Data!=null&&((SolidColorBrush)hatch.Stroke).Color.A>0&&((SolidColorBrush)hatch.Stroke).Color.A<255,"visible translucent resize lines");
            m.Fold=true;w.Apply(m);Flush();
            Verify(!grip.IsVisible&&!hit(1)&&m.Height==33,"folded grip removed");
            m.Fold=false;m.ClickThrough=true;w.Apply(m);Flush();
            Verify(!grip.IsVisible&&!hit(1),"mouse pass-through removes sizing affordance");
            m.ClickThrough=false;w.Apply(m);Flush();
            DragStep(w,"BeginDrag",false,pointer,start,area);
            DragStep(w,"Follow",delta);
            Verify(Busy&&w.LockAnchor==start,"locking during a move uses the pre-drag anchor");
            Data.Locked=true;w.Apply(m);DragStep(w,"EndDrag",true);Flush();
            Verify(!Busy&&!HasUndo&&!dirty&&!m.Positioned&&!m.Fold&&!grip.IsVisible,
                "global lock during move cancels capture without pinning the transient location");
            Data.Locked=false;w.Apply(m);Flush();
            DragStep(w,"BeginDrag",true,pointer,start,area);
            DragStep(w,"Follow",delta);
            Verify(Until(()=>w.Position.Size!=start.Size,1000),"resize preview applied before locking");
            DragStep(w,"Follow",new PosPx(delta.X+PX(22),delta.Y+PX(10)));
            m.Locked=true;
            w.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.LostMouseCaptureEvent});
            Flush();
            Verify(!Busy&&!HasUndo&&!dirty&&!m.Positioned&&!m.Fold&&w.Position.Size==start.Size&&!grip.IsVisible,
                "individual lock at capture loss reverts rendered size and discards queued deltas");
            m.Locked=false;w.Apply(m);Flush();
            DragStep(w,"BeginDrag",true,pointer,start,area);
            DragStep(w,"Follow",delta);Data.Locked=true;
            Verify(Until(()=>!Busy,1000)&&!HasUndo&&!dirty&&w.Position.Size==start.Size&&!grip.IsVisible,
                "queued resize cannot reapply after global lock");
            Data.Locked=false;w.Apply(m);Flush();
            DragStep(w,"BeginDrag",true,pointer,start,area);
            DragStep(w,"EndDrag",true);
            Verify(!Busy&&!HasUndo&&!m.Fold&&!m.Positioned,"clicking grip alone does not fold or pin");
            DragStep(w,"BeginDrag",true,pointer,start,area);
            for(int i=0;i<40;i++)DragStep(w,"Follow",new PosPx(pointer.X+i,pointer.Y+i));
            DragStep(w,"Follow",new PosPx(pointer.X+PX(820)-start.Width,pointer.Y+PX(119)-start.Height));
            Verify(Until(()=>Math.Abs(w.Width-820)<1&&Math.Abs(w.Height-119)<1,1000)&&Busy&&pump==null&&
                !HasUndo&&!dirty&&!m.Positioned&&m.CustomHeight==0,"live preview coalesces changes without sampling or saving");
            Verify(Children<ScrollViewer>(w).Single().ScrollableHeight>0&&hit(.25),"smaller monitor scrolls and still exposes the grip");
            // Capture loss must flush an outstanding (not yet rendered) update.
            DragStep(w,"Follow",new PosPx(pointer.X+PX(832)-start.Width,pointer.Y+PX(124)-start.Height));
            w.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.LostMouseCaptureEvent});
            Flush();var saved=Data.Monitor;
            Verify(!Busy&&undo.Count==1&&dirty&&saved.Width==832&&saved.CustomHeight==124&&!saved.Locked&&
                saved.Positioned&&saved.X==start.X&&saved.Y==start.Y,"loss of capture commits once and pins the same top-left");
            var restored=Read(new MemoryStream(Encode(Data))).Monitor;
            Verify(restored.Width==832&&restored.CustomHeight==124&&restored.Mask==511&&restored.Drives=="CF","saved size and EC mask survive XML round-trip");
            w.Apply(saved);Flush();
            var next=new RectPx(start.X,start.Y,PX(saved.Width),PX(saved.Height));
            DragStep(w,"BeginDrag",true,pointer,next,area);
            DragStep(w,"Follow",new PosPx(pointer.X,pointer.Y+PX(510)-next.Height));
            DragStep(w,"EndDrag",true);Flush();
            var rows=Children<MonitorView>(w).Single().RowDefinitions.Cast<RowDefinition>().Where(r=>r.Height.Value>0).ToArray();
            Verify(Data.Monitor.CustomHeight==510&&!Children<ScrollViewer>(w).Any()&&rows.Length==11&&rows.All(r=>r.ActualHeight>24)&&
                !Busy&&undo.Count==2,"enlarging fills selected rows while keeping one undo per gesture");
            Data.Monitor.Locked=true;w.Apply(Data.Monitor);Flush();
            var reset=w.Menu().Items.OfType<MenuItem>().Single(i=>(string)i.Header=="恢复自动尺寸");
            Verify(reset.IsEnabled&&!grip.IsVisible,"explicit size reset remains available when locked");
            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,reset));
            Verify(Data.Monitor.CustomHeight==0&&Data.Monitor.Width==MonitorOptions.DefaultWidth&&Data.Monitor.Positioned&&
                Data.Monitor.Locked&&Data.Monitor.X==start.X&&Data.Monitor.Y==start.Y&&undo.Count==3,"context menu reset keeps locked anchor");
            Undo();Verify(Data.Monitor.CustomHeight==510&&Data.Monitor.Width==832,"undo restores custom dimensions");
            Undo();Undo();Verify(!HasUndo&&Data.Monitor.CustomHeight==0&&!Data.Monitor.Positioned,"undo returns to automatic placement and height");
            Verify(!w.IsActive&&w.Left<-12000&&w.Top<-12000&&pump==null&&!Directory.Exists(Home),"resize test was isolated");
        }finally{w.Close();undo.Clear();Testing=dirty=Busy=false;}
    }
    static void LiveTest(bool measure){
        Data=new Layout{Managed=false};SetRendering(Data.Lightweight);var opt=Data.Monitor;
        var testHome=Home;
        SyncSampling();Verify(pump==null,"disabled on first use creates no sampler");
        var settings=MeterPanel.Preview();
        settings.Left=settings.Top=-16000;settings.ShowActivated=false;settings.Show();Flush();
        Verify(!settings.IsActive&&pump==null&&MeterSamples.Count==0,"settings alone do not sample");
        settings.Close();
        opt.Enabled=true;opt.Fold=true;
        meter=new MeterWindow(true);
        meter.Apply(opt);meter.Show();Flush();SyncSampling();
        Verify(meter.IsVisible&&!meter.IsActive&&meter.Left<-12000&&meter.Top<-12000,"offscreen window is isolated");
        Verify(pump==null,"folded startup has no sampler");
        var window=meter.Hwnd;
        SetDay(true);Flush();SyncSampling();
        Verify(meter.Hwnd==window&&pump==null&&samplingMask==0&&samples.Count==0,"day appearance keeps the folded component asleep");
        SetDay(false);Flush();SyncSampling();dirty=false;
        Verify(meter.Hwnd==window&&pump==null&&samplingMask==0&&samples.Count==0,"night appearance keeps the folded component asleep");
        NativeLayer.Prepare(meter);
        var before=GetWindowLongW(meter.Hwnd,-20);
        NativeLayer.ClickThrough(meter,true);
        Verify(GetWindowLongW(meter.Hwnd,-20)==(before|0x20),"WS_EX_TRANSPARENT preserves other bits");
        NativeLayer.ClickThrough(meter,false);
        Verify(GetWindowLongW(meter.Hwnd,-20)==before&&(before&0x08080080)==0x08080080,"click-through is reversible, tool window, no activate");
        opt.Fold=false;opt.Mask=63;opt.Period=measure?2:1;meter.Apply(opt);
        Readings("expanded");
        Verify(Until(()=>samples.Count>=2,9000),"second sample arrives");
        var latest=samples[samples.Count-1];
        Verify(latest.Memory>0&&latest.Memory<=100&&latest.Cpu>=0&&latest.Cpu<=100,"real memory and CPU aggregate are in range");
        var running=pump;var first=samples[0];
        var grip=Children<Border>(meter).Single(b=>b.Cursor==Cursors.SizeNWSE);
        opt.Positioned=true;
        foreach(bool locked in new[]{true,false}){
            Data.Locked=locked;ApplyMeter();Flush();
            Verify(meter.Hwnd==window&&grip.IsVisible==!locked&&grip.IsEnabled==!locked&&
                ReferenceEquals(running,pump)&&!HasUndo&&!dirty,"global lock refreshes existing widget without restarting it "+locked);
        }
        NativeLayer.ClickThrough(meter,true);
        foreach(bool day in new[]{true,false}){
            SetDay(day);Flush();SyncSampling();
            Verify(Art.Day==day&&meter.Hwnd==window&&ReferenceEquals(running,pump)&&samplingMask==opt.Mask&&samples.Count>=2&&samples[0].At==first.At,
                "appearance keeps live monitor handle, worker and history "+day);
            Verify((GetWindowLongW(meter.Hwnd,-20)&0x20)==0x20&&meter.Left<-12000&&meter.Top<-12000,"appearance preserves native click-through and placement "+day);
        }
        NativeLayer.ClickThrough(meter,false);dirty=false;
        if(measure)MeasureInterval("expanded",15000);
        opt.Fold=true;meter.Apply(opt);Halt("fold");
        if(measure)MeasureInterval("folded",15000);
        opt.Fold=false;opt.Mask=2;opt.Period=5;meter.Apply(opt);Readings("resume");
        Verify(!Double.IsNaN(samples[0].Memory)&&Double.IsNaN(samples[0].Gpu)&&Double.IsNaN(samples[0].DiskTotal)&&Double.IsNaN(samples[0].Down),"RAM-only mask has no other data");
        Hidden=true;meter.Hide();Halt("hidden or wallpaper only");
        Hidden=false;meter.Show();Readings("reveal");
        lockedSession=true;Halt("session lock");
        lockedSession=false;Readings("session unlock");
        sleeping=true;Halt("suspend");
        sleeping=false;Readings("resume after suspend");
        meter.Hide();Halt("window invisibility");meter.Show();Readings("visible again");
        // Exercise actual setting application for an existing window. As this is
        // a preview, Apply never moves the window into the user's work area.
        opt.Enabled=false;ApplyMeter();
        Verify(meter==null,"disable closes the WPF component");
        Halt("disable");
        SetDay(true);Flush();SyncSampling();SetDay(false);Flush();SyncSampling();dirty=false;
        Verify(meter==null&&samplingMask==0&&samples.Count==0&&pump.WaitIdle(500),"no new component or worker when changing theme while disabled");
        if(measure)MeasureInterval("disabled",15000);
        Verify(!dirty&&!Directory.Exists(testHome),"sampling has no disk side effects");
        Race();
    }
    static IEnumerable<T> Children<T>(DependencyObject item) where T:DependencyObject{
        if(item is T)yield return (T)item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)
            foreach(var child in Children<T>(VisualTreeHelper.GetChild(item,i)))yield return child;
    }
    static void Icons(){
        Data=new Layout{Managed=false};
        var group=new Box{W=PX(256),H=PX(214),Glyph=5,Tint=1,Name="Test"};
        // Multiple synthetic paths are intentional. They do not need to exist.
        for(int i=0;i<75;i++)group.Items.Add(Path.Combine(Home,"sample-"+i+".txt"));
        Data.Boxes.Add(group);
        var frame=new Frame(group);frame.Build();frame.Left=frame.Top=-16000;frame.Show();Flush();
        var pictures=new List<Image>(Children<Image>(frame));var viewer=new List<ScrollViewer>(Children<ScrollViewer>(frame))[0];
        Verify(pictures.Count==75&&viewer.ScrollableHeight>0,"large frame fixture can scroll");
        Verify(Until(()=>pictures[0].Source!=null,7000)&&pictures[74].Source==null,"first viewport decoded before invisible rows");
        viewer.ScrollToEnd();Flush();
        Verify(Until(()=>pictures[74].Source!=null,7000),"scroll loads last viewport");
        Verify(Until(()=>FrameIconIdle(),4500),"icon STA exits on idle");
        frame.Close();
    }
    static bool FrameIconIdle(){
        var field=typeof(Frame).GetField("workerAlive",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        return !(bool)field.GetValue(null);
    }
    internal static void RunIsolated(bool measure){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};ui=app.Dispatcher;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.MeterCheck."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desk"),Path.Combine(Home,"Common")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96d;
        try{ResizeCheck();LiveTest(measure);Icons();Console.WriteLine("COMPLETE "+tested);}
        finally{
            Closing=true;if(meter!=null)meter.Close();
            if(pump!=null)pump.Dispose();Activity.Shutdown();app.Shutdown();
        }
    }
}
internal static class MonitorCheck {
    [STAThread] public static int Main(string[] args){
        try{Desk.RunIsolated(Array.IndexOf(args,"--measure")>=0);return 0;}
        catch(Exception error){Console.Error.WriteLine("FAIL "+error);return 1;}
    }
}
