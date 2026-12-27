using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Media;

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
        try{LiveTest(measure);Icons();Console.WriteLine("COMPLETE "+tested);}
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
