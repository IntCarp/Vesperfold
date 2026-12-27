using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

// Compiled alongside production sources. All UI instances are isolated and off screen.
internal static partial class Desk {
    static void PumpLifetime(){
        ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
    }
    static IEnumerable<Button> CommandsLifetime(DependencyObject o){
        if(o is Button)yield return (Button)o;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)
            foreach(var b in CommandsLifetime(VisualTreeHelper.GetChild(o,i)))yield return b;
    }
    static void EnsureLifetime(bool ok,string reason){
        if(!ok)throw new InvalidOperationException(reason);
    }
    static readonly List<WeakReference> menusForTest=new List<WeakReference>(), rootsForTest=new List<WeakReference>(),
        dialogsForTest=new List<WeakReference>(),palettesForTest=new List<WeakReference>();
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CycleLifetime(int id){
        var hub=Hub.Preview(id%2==0?0:3,id%3==2?640:958,id%3==2?480:688);
        dialogsForTest.Add(new WeakReference(hub));hub.Show();PumpLifetime();
        EnsureLifetime(hub.Left<-10000&&!hub.IsActive,"offscreen hub");
        var expectedHwnd=meter.Hwnd;
        for(int i=0;i<8;i++){
            bool day=!Art.Day;
            string title=day?"切换到白天":"切换到黑夜";
            var control=CommandsLifetime(hub).First(b=>b.ToolTip as string==title);
            EnsureLifetime(control.IsVisible,"theme button visible");
            rootsForTest.Add(new WeakReference(hub.Content));
            palettesForTest.Add(new WeakReference(Art.Theme));
            var m=windows[(i+id)%7].MenuFor(null);
            m.Measure(new Size(360,750));m.Arrange(new Rect(m.DesiredSize));m.UpdateLayout();
            menusForTest.Add(new WeakReference(m));
            control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,control));PumpLifetime();
            EnsureLifetime(Art.Day==day&&Data.Day==day,"theme persisted in memory");
            EnsureLifetime(windows.All(f=>f.Resources.MergedDictionaries.Contains(Art.Theme)),"all frame resources refreshed");
            EnsureLifetime(meter.Hwnd==expectedHwnd&&pump==null&&samples.Count==0,"paused monitor remains paused");
            EnsureLifetime(windows.All(f=>!f.IsActive&&f.Left<-10000)&&!hub.IsActive,"isolated UI stays off screen");
        }
        hub.Close();PumpLifetime();
    }
    static int Living(List<WeakReference> refs){return refs.Count(r=>r.IsAlive);}
    static void SweepLifetime(){
        for(int n=0;n<3;n++){PumpLifetime();GC.Collect();GC.WaitForPendingFinalizers();PumpLifetime();}
    }
    internal static void TestLifetime(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Testing=true;ui=app.Dispatcher;
        Home=Path.Combine(Path.GetTempPath(),"VF-ThemeTest-"+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desktop"),Path.Combine(Home,"Public")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96d;
        try{
            Data=new Layout{Managed=true,Monitor=new MonitorOptions{Enabled=true,Fold=true}};
            for(int i=0;i<7;i++)Data.Boxes.Add(new Box{Name="模拟"+i,Glyph=i,Tint=i%6,W=PX(262),H=PX(219),List=i==3,Fold=i<3,Items=new List<string>{Computer,Bin}});
            Data.Loose.Add(Bin);Data.Loose.Add(Computer);
            SetRendering(true);Refresh();foreach(var frame in windows)frame.Show();
            meter=new MeterWindow(true);meter.Apply(Data.Monitor);meter.Show();PumpLifetime();
            var clock=Stopwatch.StartNew();var p=Process.GetCurrentProcess();
            for(int i=0;i<6;i++){
                CycleLifetime(i);SweepLifetime();p.Refresh();
                Console.WriteLine("After {0} changes: live old trees={1}, menus={2}, hubs={3}, palette roots={4}, heap={5:N1} MiB, handles={6}, WPF windows={7}",
                   (i+1)*8,Living(rootsForTest),Living(menusForTest),Living(dialogsForTest),Living(palettesForTest),GC.GetTotalMemory(false)/1048576.0,p.HandleCount,app.Windows.Count);
            }
            EnsureLifetime(!Directory.Exists(Home),"test home remains empty");
            EnsureLifetime(app.Windows.Count==9&&Living(rootsForTest)<=1&&Living(menusForTest)<=1&&Living(dialogsForTest)<=1&&Living(palettesForTest)<=1,"unexpected retained UI");
            Console.WriteLine("COMPLETE 48 switches with seven frames, one loose window and one paused monitor, {0:N1} s",clock.Elapsed.TotalSeconds);
        }finally{Closing=true;app.Shutdown();}
    }
}
internal static class CycleTest {
    [STAThread] public static int Main(){
        try{Desk.TestLifetime();return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
