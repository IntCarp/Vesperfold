using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Input;
using MousePoint=DesktopActions.Point;
using SelectionStep=DesktopActions.BlankResult;

// Compile beside the application but enter only via GestureCheck. No desktop
// takeover, synthetic OS input, shell writes, hotkeys or personal layout reads.
internal static class GestureCheck {
    internal static int Count;
    internal static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("PASS "+message);Count++;
    }
    internal static void Flush(){
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
    }
    internal static void WaitForSingle(){
        var nested=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime+85)};
        timer.Tick+=delegate{timer.Stop();nested.Continue=false;};
        timer.Start();Dispatcher.PushFrame(nested);Flush();
    }
    static void ClickPairs(){
        var pair=new DesktopActions.Gesture();
        MousePoint a=new MousePoint(-913,101), b=new MousePoint(-911,100), far=new MousePoint(-902,104);
        var one=new IntPtr(111);var two=new IntPtr(112);
        Func<MousePoint,int,IntPtr,bool> tap=(p,t,id)=>{
            pair.Press(p,t,500,2,2,id);return pair.Release(p,unchecked(t+5),500,2,2,id);
        };
        Check(!tap(a,10,one)&&tap(b,30,one)&&!pair.Held,"two 5 ms clicks, negative coordinates, same surface");
        Check(!tap(b,40,one)&&tap(a,50,one),"non-overlapping pairs count once each");
        Check(!tap(a,60,one)&&!tap(a,561,one),"expired sequence never fires");
        pair.Clear();
        Check(!tap(a,100,one)&&!tap(a,130,two),"two windows cannot complete a pair");
        pair.Clear();
        Check(!tap(a,100,one)&&!tap(far,120,one),"distant second press rejected");
        pair.Clear();
        pair.Press(a,200,500,2,2,one);
        Check(!pair.Release(a,210,500,2,2,two)&&!tap(a,260,one),"release over a different surface cancels");
        pair.Clear();
        tap(a,100,one);pair.Press(a,130,500,2,2,one);pair.Move(far,2,2);pair.Move(a,2,2);
        Check(!pair.Release(a,141,500,2,2,one)&&!tap(a,180,one),"drag out and back cannot complete or arm a pair");
        pair.Clear();
        Check(!tap(a,100,one)&&!tap(a,160,IntPtr.Zero)&&!tap(a,220,one),"unrelated button target clears a first press");
        pair.Clear();
        Check(!tap(a,Int32.MaxValue-16,one)&&tap(a,Int32.MinValue+18,one),"timestamp wrap remains monotonic");
        pair.Clear();
        pair.Press(a,12,500,2,2,one);pair.Clear();
        Check(!pair.Release(a,80,500,2,2,one)&&!tap(a,110,one),"reset invalidates an unfinished gesture");
    }
    // Replay decoded WM_INPUT packets without registering a device or posting
    // messages. The event and dispatcher clocks deliberately vary independently.
    sealed class RawReplay {
        internal readonly DesktopActions.Gesture Pair=new DesktopActions.Gesture();
        internal bool Swapped;
        internal uint Interval=500;
        internal int Fires;
        internal bool Add(int buttons,int time,int x=0,int y=0,int hit=-1,int delay=0,bool blocked=false){
            var at=new MousePoint(-913+x,101+y);
            bool fire=Pair.AddRaw(buttons,at,time,unchecked(time+delay),Interval,Swapped,blocked,new IntPtr(hit),
                DesktopActions.ClickDistance(4,1),DesktopActions.ClickDistance(4,1),
                DesktopActions.DragDistance(6,1),DesktopActions.DragDistance(6,1));
            if(fire)Fires++;
            return fire;
        }
        internal void Motion(int hz,int start,int duration,int center,int amplitude){
            // At 8000 Hz several distinct packets share the same millisecond.
            for(int n=1;n<=hz*duration/1000;n++){
                int offset=n%2==0?0:n%4==1?amplitude:-amplitude;
                Add(0,start+n*1000/hz,center+offset,-offset,hit:0);
            }
        }
    }
    static void RawPairs(){
        Check(DesktopActions.ClickDistance(4,1)==4&&DesktopActions.ClickDistance(4,1.35)==6&&
              DesktopActions.ClickDistance(16,1.5)==8&&DesktopActions.ClickDistance(0,0)==1,
            "pair tolerance scales up for DPI and preserves a larger system rectangle");
        Check(DesktopActions.DragDistance(4,1.35)==6&&DesktopActions.DragDistance(9,1.5)==9&&
              DesktopActions.DragDistance(0,0)==1,"drag tolerance uses the full system distance");
        foreach(int hz in new[]{125,1000,8000}){
            var replay=new RawReplay();
            for(int round=0;round<2;round++){
                int t=100+round*240;
                replay.Add(1,t);
                replay.Motion(hz,t,32,0,3);
                replay.Add(2,t+33,3,-3);
                replay.Motion(hz,t+34,80,0,18);
                replay.Add(1,t+115,3);
                replay.Motion(hz,t+115,32,3,3);
                Check(replay.Fires==round&&replay.Add(2,t+148,6,-3)&&!replay.Pair.Pending,
                    hz+" Hz jitter and between-click excursion fire once on release, round "+(round+1));
            }
            replay.Add(3,600);replay.Add(1,660);
            replay.Motion(hz,660,32,0,20);
            replay.Add(2,700);replay.Add(3,740);
            Check(replay.Fires==2,hz+" Hz drag out and back cannot complete or prime a pair");
        }
        var raw=new RawReplay();
        Check(!raw.Add(3,0)&&raw.Add(3,0)&&!raw.Pair.Pending,"two combined primary taps at one tick count once");
        Check(!raw.Add(1,40)&&!raw.Add(2,50,6)&&raw.Add(3,100,4),
            "release drift uses drag tolerance while the next press uses pair tolerance");
        Check(!raw.Add(3,120)&&!raw.Add(3,180,5),"second press beyond pair tolerance stays separate");
        raw=new RawReplay();
        raw.Add(1,0);raw.Add(2,10,y:7);raw.Add(3,30);
        Check(raw.Fires==0,"coalesced drag beyond vertical tolerance cannot prime a pair");
        raw=new RawReplay{Swapped=true};
        Check(!raw.Add(4,10)&&!raw.Add(8,20)&&raw.Add(12,60)&&!raw.Add(3,80)&&!raw.Pair.Pending,
            "swapped primary accepts separate and combined packets and rejects physical left");
        foreach(int flags in new[]{2,4,8,16,64,256,0x400,0x800,1|4,1|0x400,3|8}){
            raw=new RawReplay();
            raw.Add(3,20);raw.Add(flags,50);raw.Add(3,80);
            Check(raw.Fires==0,"other buttons, wheel, mixed flags or orphan release break a pair ("+flags+")");
        }
        raw=new RawReplay();
        raw.Add(3,10);raw.Add(1,40);raw.Add(3,42);raw.Add(2,45);raw.Add(3,70);
        Check(raw.Fires==0,"a combined packet while held cancels the sequence");
        raw=new RawReplay();
        raw.Add(3,10);raw.Add(1,40);raw.Add(2,50,blocked:true);raw.Add(3,70);
        Check(raw.Fires==0,"modifier before release cancels both clicks");
        raw=new RawReplay();
        raw.Add(3,10);raw.Add(3,40,blocked:true);raw.Add(3,70);
        Check(raw.Fires==0,"a blocked combined tap cannot complete or arm a pair");
        raw=new RawReplay();
        raw.Add(3,10);raw.Add(3,40,hit:111);raw.Add(3,80,hit:0);raw.Add(3,120,hit:111);
        Check(raw.Fires==0&&raw.Add(3,150,hit:111),"desktop, transparent frame and excluded icon never cross-pair");
        raw.Add(3,200,hit:111);raw.Add(1,240,hit:111);raw.Add(2,250,hit:112);raw.Add(3,280,hit:111);
        Check(raw.Fires==1,"release over another blank frame cannot complete or arm a pair");
        foreach(int interval in new[]{200,500,900}){
            int age=interval==200?750:interval==500?1000:1500;
            raw=new RawReplay{Interval=(uint)interval};
            Check(!raw.Add(1,10,delay:age)&&!raw.Add(2,20,delay:age)&&
                  !raw.Add(1,10+interval,delay:age)&&raw.Add(2,40+interval,delay:age),
                "dispatcher delay up to "+age+" ms preserves the system press-to-press interval");
            raw=new RawReplay{Interval=(uint)interval};
            raw.Add(3,3000);raw.Add(3,3100,delay:age+1);raw.Add(3,3200,delay:age);
            Check(raw.Fires==0,"a packet older than "+age+" ms cancels rather than arming a pair");
            raw.Pair.Clear();
            Check(!raw.Add(3,5000,delay:interval)&&!raw.Add(3,5001+interval),
                "close receipt times cannot join clicks beyond "+interval+" ms");
        }
        raw=new RawReplay();
        Check(!raw.Add(3,Int32.MaxValue-50,delay:300)&&raw.Add(3,Int32.MinValue+20,delay:300),
            "message and receipt times survive signed tick wrap");
        raw.Add(3,100);raw.Pair.Clear();
        Check(!raw.Add(3,120)&&raw.Add(3,160),"reset discards the old click and accepts a fresh pair");
    }
    static void RawSelection(){
        var drag=new DesktopActions.BlankDrag();
        var initial=new IntPtr(8);var shell=new IntPtr(9);var other=new IntPtr(11);
        var a=new MousePoint(-1250,340);var b=new MousePoint(-1130,280);
        drag.Press(a,100,5,5,initial,false);
        Check(drag.Sample(115,initial,false,b,true)==SelectionStep.Wait&&drag.Dragging,
            "coalesced pointer motion survives the old foreground during activation");
        Check(drag.Sample(131,IntPtr.Zero,false,b,true)==SelectionStep.Paint,
            "a transient missing foreground still paints the band without taking focus");
        Check(drag.Sample(146,shell,true,b,true)==SelectionStep.Wait&&drag.CanScroll,
            "holding still never repaints the same rectangle");
        drag.Release(b,150);
        Check(!drag.CanScroll&&drag.Sample(151,IntPtr.Zero,false,a,false)==SelectionStep.Wait&&
            drag.Sample(175,shell,true,a,false)==SelectionStep.Commit&&drag.End.X==b.X,
            "release waits out a foreground transition and keeps its recorded endpoint");
        drag.Clear();
        Check(!drag.Held&&!drag.Dragging&&drag.Sample(176,shell,true,b,false)==SelectionStep.Cancel,
            "late completion cannot rearm a cleared selection");
        drag.Press(a,200,5,5,shell,true);
        Check(drag.Sample(216,shell,true,b,true)==SelectionStep.Paint&&
            drag.Sample(233,other,false,b,true)==SelectionStep.Cancel,
            "switching from Explorer to another app cancels a drag");
        drag.Press(a,300,5,5,initial,false);
        Check(drag.Sample(320,other,false,b,true)==SelectionStep.Cancel,
            "switching away from the initial app during activation cancels immediately");
        drag.Press(a,400,5,5,initial,false);
        Check(drag.Sample(601,initial,false,b,true)==SelectionStep.Cancel,
            "an unchanged unrelated foreground cannot keep a drag alive");
        drag.Press(a,800,5,5,shell,true);
        drag.Release(a,801);
        Check(drag.Sample(802,shell,true,b,false)==SelectionStep.Click&&!drag.Dragging,
            "motion after the release cannot turn a blank click into a drag");
        drag.Press(a,900,5,5,shell,true);
        drag.Move(b);drag.Move(a);drag.Release(a,935);
        Check(drag.Sample(936,shell,true,a,false)==SelectionStep.Commit,
            "an out-and-back drag cannot become a blank click");
        drag.Press(a,1000,5,5,shell,true);
        Check(drag.Sample(1016,shell,true,b,true)==SelectionStep.Paint&&
            drag.Sample(1032,shell,true,b,false)==SelectionStep.Wait&&!drag.CanScroll&&
            drag.Sample(1113,shell,true,b,false)==SelectionStep.Cancel,
            "missing button-up times out and releases the temporary layer");
        drag.Press(a,Int32.MaxValue-8,5,5,IntPtr.Zero,false);
        drag.Release(a,Int32.MaxValue-2);
        Check(drag.Sample(Int32.MinValue+12,IntPtr.Zero,false,a,false)==SelectionStep.Wait&&
            drag.Sample(Int32.MinValue+183,IntPtr.Zero,false,a,false)==SelectionStep.Cancel,
            "an unverified release across tick wrap can never acquire focus");
        Check(drag.Sample(Int32.MinValue+189,shell,true,a,false)==SelectionStep.Cancel,
            "the shell returning after a stale release cannot activate the file view");
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        Desk.Home=Path.Combine(Path.GetTempPath(),"Vesperfold.Gesture."+Guid.NewGuid().ToString("N"));
        Desk.Dirs=new[]{Path.Combine(Desk.Home,"Desk"),Path.Combine(Desk.Home,"Common")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        try{
            ClickPairs();RawPairs();RawSelection();Desk.TestGestures();
            Check(!Directory.Exists(Desk.Home),"no layout or profile files created");
            Console.WriteLine("COMPLETE "+Count);return 0;
        }catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
        finally{app.Shutdown();}
    }
}

internal static partial class Desk {
    static void AssertGesture(bool ok,string text){GestureCheck.Check(ok,text);}
    [StructLayout(LayoutKind.Sequential)]
    struct Reg { public ushort Page,Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32")] static extern uint GetRegisteredRawInputDevices([Out] Reg[] devices,ref uint count,uint bytes);
    static bool MouseRegistered(){
        uint count=0,bytes=(uint)Marshal.SizeOf(typeof(Reg));
        if(GetRegisteredRawInputDevices(null,ref count,bytes)==UInt32.MaxValue)throw new InvalidOperationException("registration count");
        if(count==0)return false;
        var list=new Reg[count];
        if(GetRegisteredRawInputDevices(list,ref count,bytes)==UInt32.MaxValue)throw new InvalidOperationException("registration details");
        foreach(var r in list)if(r.Page==1&&r.Usage==2){
            AssertGesture(r.Target!=IntPtr.Zero&&r.Flags==0x100,"mouse INPUTSINK only, no capture or suppression");
            return true;
        }
        return false;
    }
    static void Registration(){
        int calls=0;
        Data=new Layout();
        AssertGesture(!MouseRegistered(),"isolated process starts with no mouse registration");
        // No message pump runs while registered. Verify the OS registration
        // itself, including transitions across lock, sleep, scope and disposal.
        Actions=new DesktopActions(()=>calls++,()=>calls++){BlankTarget=DesktopTarget};
        try{
            SetDoubleClick(false,1);AssertGesture(!MouseRegistered(),"preselected scope does not register input");
            SetDoubleClick(true,1);AssertGesture(!MouseRegistered(),"frame-only mode uses only local WPF events on filled frames");
            Data.Boxes.Add(new Box{ClearPanel=1});SyncDoubleClick();
            AssertGesture(Actions.DoubleClickActive&&MouseRegistered(),"transparent frame needs passive desktop input");
            lockedSession=true;SyncDoubleClick();
            AssertGesture(!Actions.DoubleClickActive&&!MouseRegistered()&&!AllowsGesture(true),"session lock unregisters and blocks frame clicks");
            lockedSession=false;SyncDoubleClick();
            AssertGesture(MouseRegistered()&&AllowsGesture(true),"unlock resumes just the chosen scope");
            sleeping=true;SyncDoubleClick();
            AssertGesture(!MouseRegistered()&&!AllowsGesture(true),"sleep unregisters input");
            sleeping=false;SyncDoubleClick();
            AssertGesture(MouseRegistered(),"resume re-registers");
            SetDoubleClick(false,2);AssertGesture(!MouseRegistered()&&Data.DblScope==2,"disable unregisters and retains selection");
            Data.Boxes.Clear();SetDoubleClick(true,0);
            AssertGesture(Actions.DoubleClickActive&&MouseRegistered(),"desktop scope listens on demand");
            for(int n=0;n<24;n++){SetDoubleClick(false,n%3);SetDoubleClick(true,n%3);}
            AssertGesture(MouseRegistered(),"rapid switches end with only the requested registration");
        }finally{Actions.Dispose();Actions=null;lockedSession=sleeping=false;}
        AssertGesture(!MouseRegistered()&&calls==0,"dispose unregisters and never simulates input");
    }
    internal static void TestDesktopGesture(){
        if(DesktopTarget(200,300)!=IntPtr.Zero)BlankDoubleClick();
    }
    static void Visibility(){
        Data=new Layout();Data.Boxes.Add(new Box{Name="保持折叠",Fold=true,Locked=true});
        Data.Monitor.Enabled=true;Data.Monitor.Fold=true;
        Data.DblScope=-2;Normalize();
        AssertGesture(Data.DblScope==0&&!Data.Dbl,"invalid scope normalizes to safe desktop default");
        using(var ms=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<Layout Dbl=\"true\" />"))){
            var old=Read(ms);
            AssertGesture(old.Dbl&&old.DblScope==0,"existing desktop gesture migrates without changing its scope");
        }
        TestDesktopGesture();FrameDoubleClick(true);
        AssertGesture(!Hidden&&!clean,"disabled ignores every target");
        commands["--double-click-frames"]();AssertGesture(Data.Dbl&&Data.DblScope==1,"startup selects frame-only mode");
        commands["--double-click-desktop"]();AssertGesture(Data.Dbl&&Data.DblScope==0,"desktop mode can be selected directly");
        commands["--double-click-both"]();AssertGesture(Data.Dbl&&Data.DblScope==2,"both mode can be selected directly");
        commands["--disable-double-click"]();AssertGesture(!Data.Dbl&&Data.DblScope==2,"disable command keeps last scope");
        SetDoubleClick(true,0);
        FrameDoubleClick(true);
        AssertGesture(!Hidden&&!AllowsGesture(true)&&AllowsGesture(false),"desktop only ignores frames");
        TestDesktopGesture();
        AssertGesture(Hidden&&clean&&hiddenByGesture&&!returnToSystem,"desktop gesture hides all frames and icons");
        TestDesktopGesture();
        AssertGesture(!Hidden&&!clean&&!hiddenByGesture&&Data.Boxes[0].Fold&&Data.Monitor.Fold,"restore leaves folds and monitor intact");
        SetDoubleClick(true,1);TestDesktopGesture();
        AssertGesture(!Hidden&&!AllowsGesture(false)&&AllowsGesture(true),"frame only leaves the wallpaper alone");
        FrameDoubleClick(true);
        AssertGesture(clean&&AllowsGesture(false)&&!AllowsGesture(true)&&NeedsDesktopInput(),"frame-only mode temporarily enables desktop restore");
        TestDesktopGesture();
        AssertGesture(!Hidden&&!NeedsDesktopInput(),"restore stops the temporary desktop receiver");
        FrameDoubleClick(true);SetDoubleClick(false,1);
        AssertGesture(!Hidden&&!clean&&Data.DblScope==1,"disable restores a gesture-hidden desktop");
        SetDoubleClick(true,2);WallpaperOnly();SetDoubleClick(false,2);
        AssertGesture(clean&&Hidden&&!hiddenByGesture,"disable preserves manual wallpaper-only mode");
        WallpaperOnly();SetDoubleClick(true,2);
        AssertGesture(!Hidden&&AllowsGesture(true)&&AllowsGesture(false),"both scopes are active");
        Toggle();
        AssertGesture(Hidden&&!clean&&!AllowsGesture(true)&&AllowsGesture(false),"system desktop has no frame target");
        TestDesktopGesture();AssertGesture(clean&&returnToSystem,"remember the native desktop");
        TestDesktopGesture();AssertGesture(Hidden&&!clean&&!returnToSystem,"double click restores the native desktop");
        TestDesktopGesture();SetDoubleClick(false,2);
        AssertGesture(Hidden&&!clean,"disable after native desktop gesture restores native desktop");
        SetDoubleClick(true,1);TestDesktopGesture();
        AssertGesture(Hidden&&!clean,"frames-only ignores native desktop");
        WallpaperOnly();WallpaperOnly();
        AssertGesture(Hidden&&!clean,"manual wallpaper mode also remembers native desktop");
        WallpaperOnly();Reveal();
        AssertGesture(!Hidden&&!clean,"explicit reveal always shows organized frames");
        SetDoubleClick(true,2);FrameDoubleClick(true);SetDoubleClick(true,1);TestDesktopGesture();
        AssertGesture(!Hidden&&Data.DblScope==1,"scope changes while hidden cannot strand the user");
        Busy=true;FrameDoubleClick(true);
        AssertGesture(!Hidden&&!AllowsGesture(true),"drag blocks gestures");Busy=false;
        confirming=true;FrameDoubleClick(true);
        AssertGesture(!Hidden&&!AllowsGesture(true),"confirmation blocks gestures");confirming=false;
        Closing=true;FrameDoubleClick(true);
        AssertGesture(!Hidden&&!NeedsDesktopInput(),"shutdown blocks input");Closing=false;
        Data=new Layout{Managed=false,DblScope=1,Dbl=true};
        Snapshot();SetDoubleClick(false,2);Undo();
        AssertGesture(!Data.Dbl&&Data.DblScope==2,"layout undo keeps current gesture preferences");
    }
    // Probe only already existing window handles. No clicks or messages are
    // sent to Explorer, the taskbar, Wallpaper Engine or any other process.
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr root,IntPtr after,string cls,string title);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    static void CheckShell(){
        var shell=GetShellWindow();var zero=IntPtr.Zero;
        bool native;
        AssertGesture(!NativeLayer.DesktopPoint(zero,0,0,out native),"missing window is not the desktop");
        var bar=FindWindowEx(zero,zero,"Shell_TrayWnd",null);
        AssertGesture(!NativeLayer.DesktopPoint(bar,0,0,out native),"taskbar excluded");
        if(shell==zero)return;
        var view=FindWindowEx(shell,zero,"SHELLDLL_DefView",null);
        if(view==zero)return;
        var list=FindWindowEx(view,zero,"SysListView32",null);
        if(list==zero)return;
        if(IsWindowVisible(list)){
            AssertGesture(NativeLayer.DesktopPoint(list,200,200,out native)&&native,"a visible native list requires a separate icon check");
        }else if(IsWindowVisible(shell)){
            AssertGesture(NativeLayer.DesktopPoint(shell,200,200,out native)&&!native,"verified Explorer host with hidden icon list");
            var worker=FindWindowEx(shell,zero,"WorkerW",null);
            if(worker!=zero&&IsWindowVisible(worker))
                Console.WriteLine("PROBE Explorer child WorkerW accepted="+NativeLayer.DesktopPoint(worker,200,200,out native));
        }
    }
    internal static void TestGestures(){
        ui=Dispatcher.CurrentDispatcher;
        Registration();Visibility();CheckShell();
        Data=new Layout{Dbl=true,DblScope=1};SetRendering(true);
        var box=new Box{Name="隔离测试",W=PX(318),H=PX(270),Tint=0,Glyph=2,Locked=true};
        box.Items.Add(Bin);Data.Boxes.Add(box);
        var frame=new Frame(box);
        ComponentDispatcher.EnterThreadModal+=ModalInputChanged;
        ComponentDispatcher.LeaveThreadModal+=ModalInputChanged;
        try{windows.Add(frame);frame.CheckFrameClicks();}
        finally{
            ComponentDispatcher.EnterThreadModal-=ModalInputChanged;
            ComponentDispatcher.LeaveThreadModal-=ModalInputChanged;
            windows.Remove(frame);frame.Close();
        }
        AssertGesture(!Hidden&&!Busy&&!clean,"frame tests end with normal desktop state");
    }
    internal static IntPtr TestTarget(Point p){return DesktopTarget((int)Math.Round(p.X),(int)Math.Round(p.Y));}
}

internal sealed partial class Frame {
    static void CheckClick(bool ok,string text){GestureCheck.Check(ok,text);}
    static Point At(FrameworkElement node,Window frame){
        return node.TranslatePoint(new Point(node.ActualWidth/2,node.ActualHeight/2),frame);
    }
    void DisplayForTest(){
        Build();Show();UpdateLayout();GestureCheck.Flush();UpdateLayout();
        CheckClick(IsVisible&&!IsActive&&Left< -10000&&Top< -10000,"non-activating frame isolated offscreen");
    }
    void ClickAt(Point p,int t,int n,bool head){
        BeginGesture(p,t,n,true);
        EndGesture(p,t+5,true,head);
    }
    // Replay the same state changes used by a real tile. No mouse capture, OLE
    // session or file launch is performed by this check.
    void CheckTilePress(){
        var first=visible[0];var other=visible[1];
        var down=At((Border)tiles.Children[0],this);
        var edge=down+new Vector(6,0);var away=down+new Vector(6,2);
        var press=new TilePress();
        const ModifierKeys none=ModifierKeys.None;
        selected.Clear();lastFile=null;
        CheckClick(press.Down(this,first,down,none,1,100,false)&&press.Up(this,first,down,none,true)==TileAction.None&&lastFile==first,
            "single release primes only the selected file");
        CheckClick(press.Down(this,first,down,none,2,120,false)&&press.Held&&lastFile==null&&selected.Contains(first),
            "second file press stays available for dragging");
        CheckClick(!press.StartDrag(edge)&&press.StartDrag(away)&&!press.StartDrag(away)&&!press.Held,
            "drag starts once strictly past six DIP");
        CheckClick(press.Up(this,first,down,none,true)==TileAction.None&&lastFile==null,
            "second press dragged out and back cannot launch or prime a file");
        press.Down(this,first,down,none,1,200,false);press.Up(this,first,down,none,true);
        press.Down(this,first,down,none,2,220,false);
        CheckClick(press.Up(this,first,down,none,true)==TileAction.Open&&press.Up(this,first,down,none,true)==TileAction.None&&lastFile==null,
            "ordinary double click opens once on second release");
        press.Down(this,first,down,none,1,300,true);
        CheckClick(press.Up(this,first,down,none,true)==TileAction.None&&lastFile==null,"click dismissing menu cannot prime a file");
        press.Down(this,first,down,none,2,320,false);
        CheckClick(press.Up(this,first,down,none,true)==TileAction.None,"next click after dismissing menu cannot launch a file");
        press.Down(this,first,down,none,2,340,true);
        CheckClick(press.Up(this,first,down,none,true)==TileAction.None&&lastFile==null,"dismissal cannot finish an older file pair");
        press.Down(this,first,down,none,1,400,false);press.Up(this,first,down,none,true);
        press.Down(this,first,down,none,2,420,false);press.Cancel();
        CheckClick(!press.Held&&press.Up(this,first,down,none,true)==TileAction.None&&lastFile==null,"capture loss cancels opening");
        press.Down(this,first,down,none,1,500,false);
        CheckClick(press.Up(this,first,down,none,false)==TileAction.None&&lastFile==null,"release beyond tile ignored");
        press.Down(this,first,down,none,1,600,false);
        CheckClick(press.Up(this,first,away,none,true)==TileAction.None&&lastFile==null,"coalesced motion cannot count as a click");
        press.Down(this,first,down,none,1,700,false);
        CheckClick(press.Up(this,first,down,ModifierKeys.Shift,true)==TileAction.None&&lastFile==null,"modifier before release cancels pairing");
        press.Down(this,other,down,ModifierKeys.Control,1,800,false);
        CheckClick(press.Up(this,other,down,none,true)==TileAction.None&&selected.Count==2&&lastFile==null,
            "Ctrl selection survives early modifier release without priming a file");
        CheckClick(press.Down(this,first,down,ModifierKeys.Alt,1,900,false)&&press.StartDrag(away)&&
            Selection(first).SequenceEqual(new[]{first,other}),"Alt held before dragging keeps all selected files in order");
        press.Down(this,first,down,none,1,1000,false);
        CheckClick(press.StartDrag(away)&&selected.Count==2,"plain drag also preserves multi-selection");
        press.Down(this,first,down,none,1,1100,false);
        CheckClick(press.Up(this,first,down,none,true)==TileAction.None&&selected.SetEquals(new[]{first}),
            "simple click still collapses a multi-selection on release");
        press.Down(this,other,down,ModifierKeys.Alt,1,1200,false);
        CheckClick(press.StartDrag(away)&&selected.SetEquals(new[]{other}),"Alt drag on unselected file targets that file");
        CheckCtrlTilePress(first,other,down,away);
        CheckAltTilePress(first,other,down,away);
        selected.Clear();lastFile=null;
    }
    void CheckCtrlTilePress(string first,string other,Point down,Point away){
        const ModifierKeys ctrl=ModifierKeys.Control,range=ModifierKeys.Control|ModifierKeys.Shift;
        const TileAction idle=TileAction.None;
        var press=new TilePress();
        Select(first,ModifierKeys.None);
        CheckClick(press.Down(this,first,down,ctrl,1,1300,false)&&selected.SetEquals(new[]{first})&&
            press.StartDrag(away)&&selected.SetEquals(new[]{first}),
            "Ctrl drag can start on the only selected item");
        CheckClick(press.Down(this,other,down,ctrl,1,1350,false)&&selected.SetEquals(new[]{first,other})&&
            press.Up(this,other,down,ctrl,true)==idle&&selected.SetEquals(new[]{first,other}),
            "Ctrl click on an unselected item adds it exactly once");
        CheckClick(press.Down(this,first,down,ctrl,1,1400,false)&&press.StartDrag(away)&&
            Selection(first).SequenceEqual(new[]{first,other})&&press.Up(this,first,down,ctrl,true)==idle&&selected.Count==2,
            "Ctrl drag on a selected item keeps the entire source even after returning");
        press.Down(this,first,down,ctrl,1,1450,false);press.Cancel();
        CheckClick(press.Up(this,first,down,ctrl,true)==idle&&selected.Count==2,
            "capture loss discards the deferred Ctrl toggle");
        press.Down(this,first,down,ctrl,1,1500,false);
        CheckClick(press.Up(this,first,down,ctrl,false)==idle&&selected.Count==2,
            "Ctrl release outside the tile keeps selection");
        press.Down(this,first,down,ctrl,1,1550,false);
        CheckClick(press.Up(this,first,away,ctrl,true)==idle&&selected.Count==2,
            "coalesced Ctrl drag never removes the selected item");
        CheckClick(press.Down(this,first,down,ctrl,1,1600,false)&&selected.Count==2&&
            press.Up(this,first,down,ctrl,true)==idle&&press.Up(this,first,down,ctrl,true)==idle&&
            selected.SetEquals(new[]{other})&&lastFile==null,
            "a clean Ctrl click toggles off only on release and never primes double-click");
        press.Down(this,other,down,ctrl,1,1650,false);
        CheckClick(press.Up(this,other,down,ModifierKeys.None,true)==idle&&!selected.Any(),
            "releasing Ctrl first still completes the original click");
        string third=visible[2];
        Select(first,ModifierKeys.None);Select(third,ctrl);
        CheckClick(press.Down(this,first,down,range,1,1700,false)&&press.StartDrag(away)&&
            Selection(first).SequenceEqual(new[]{first,third}),"Ctrl Shift drag retains the original sparse selection");
        CheckClick(press.Down(this,first,down,range,1,1750,false)&&selected.Count==2&&
            press.Up(this,first,down,range,true)==idle&&selected.SetEquals(new[]{first,other,third}),
            "Ctrl Shift click still extends the range from its original anchor");
    }
    // Only inspect the tile decision. Never launch the item or its property sheet.
    void CheckAltTilePress(string file,string other,Point down,Point away){
        const ModifierKeys alt=ModifierKeys.Alt,plain=ModifierKeys.None;
        const TileAction idle=TileAction.None;
        var press=new TilePress();
        int time=2000;
        Func<string,ModifierKeys,int,TileAction> click=(path,mods,count)=>{
            press.Down(this,path,down,mods,count,time+=15,false);
            return press.Up(this,path,down,mods,true);
        };
        Select(file,plain);Select(other,ModifierKeys.Control);
        CheckClick(click(file,alt,1)==idle&&click(file,alt,2)==TileAction.Properties&&
            press.Up(this,file,down,alt,true)==idle&&lastFile==null&&selected.SetEquals(new[]{file,other}),
            "Alt double click requests properties once and preserves multi-selection");
        foreach(string path in new[]{System.IO.Path.Combine(Desk.Home,"Folder"),System.IO.Path.Combine(Desk.Home,"App.lnk")}){
            CheckClick(click(path,alt,1)==idle&&!CanRenameLabel(path,alt,1)&&click(path,alt,2)==TileAction.Properties&&
                selected.SetEquals(new[]{path})&&CanRenameLabel(path,plain,1),
                "Alt properties keeps selection and leaves slow label rename for a plain click on "+System.IO.Path.GetFileName(path));
        }
        CheckClick(click(Desk.Bin,alt,1)==idle&&click(Desk.Bin,alt,2)==idle&&lastFile==null,
            "a shell icon cannot invoke local file properties");
        CheckClick(click(file,alt,1)==idle&&click(file,plain,2)==idle&&
            click(file,plain,1)==idle&&click(file,alt,2)==idle,
            "switching between Alt and plain clicks never opens a file or its properties");
        CheckClick(click(file,alt,1)==idle&&click(other,alt,2)==idle,
            "two different Alt-clicked files are not a pair");
        click(file,alt,1);press.Down(this,file,down,alt,2,time+=15,false);
        CheckClick(press.StartDrag(away)&&press.Up(this,file,down,alt,true)==idle&&lastFile==null,
            "a second Alt press can drag out and back without opening properties");
        click(file,alt,1);press.Down(this,file,down,alt,2,time+=15,false);
        CheckClick(press.Up(this,file,down,plain,true)==idle&&lastFile==null,
            "releasing Alt before the second mouse up cancels properties");
        click(file,alt,1);press.Down(this,file,down,alt,2,time+=15,true);
        CheckClick(press.Up(this,file,down,alt,true)==idle&&lastFile==null,
            "a menu dismissal cannot finish an Alt click pair");
        CheckClick(click(file,alt|ModifierKeys.Shift,1)==idle&&click(file,alt|ModifierKeys.Shift,2)==idle&&
            click(file,alt|ModifierKeys.Control,1)==idle&&click(file,alt|ModifierKeys.Control,2)==idle&&!Desk.Hidden,
            "selection modifiers never request properties or hide icons");
    }
    internal void CheckFrameClicks(){
        DisplayForTest();
        Point head=At(title,this),body=new Point(ActualWidth-47,ActualHeight-60);
        Point icon=At((Border)tiles.Children[0],this);
        CheckClick(GestureZone(head)==Zone.Header&&GestureZone(body)==Zone.Body,"real title and blank frame content hit correctly");
        CheckClick(GestureZone(At(emblem,this))==Zone.Control&&GestureZone(At(extras,this))==Zone.Control&&
            GestureZone(At(chevron,this))==Zone.Control&&GestureZone(icon)==Zone.Control,"buttons, file tile and controls never become hiding targets");
        ClickAt(icon,10,1,false);ClickAt(icon,40,2,false);
        CheckClick(!Desk.Hidden&&!Model.Fold,"double-clicking a file cannot hide or fold");
        lastFile=Desk.Bin;lastFileTime=40;
        CheckClick(SameFile(Desk.Bin,2,60)&&!SameFile(Desk.Computer,2,60)&&!SameFile(Desk.Bin,2,4000)&&
            !SameFile(Desk.Bin,1,80),"open requires two presses of the same item in time");
        bool native;
        CheckClick(!NativeLayer.DesktopPoint(Hwnd,0,0,out native),"own window cannot be an Explorer desktop");
        Hub.Open(3);GestureCheck.Flush();
        var hub=Application.Current.Windows.OfType<Window>().Single(w=>w.Title.Contains("整理中心"));
        try{
            CheckClick(hub.Left< -10000&&!hub.IsActive&&IsEnabled&&Desk.AllowsGesture(true)&&!ComponentDispatcher.IsThreadModal,
                "live settings are modeless, frames keep working");
            ClickAt(head,10,1,true);
            ComponentDispatcher.PushModal();
            try{
                CheckClick(!Desk.AllowsGesture(true)&&!Desk.AllowsGesture(false)&&!HeaderPending,"modal entry suspends input and invalidates pending header click");
                Desk.FrameDoubleClick(true);
                CheckClick(!Desk.Hidden,"dialog cannot hide the desktop behind it");
            }finally{ComponentDispatcher.PopModal();}
            ClickAt(head,50,2,true);
            CheckClick(!Desk.Hidden&&HeaderPending,"a click before a modal cannot combine with a later click");
            ClickAt(head,80,3,true);GestureCheck.Flush();
            CheckClick(Desk.Hidden&&Desk.WallpaperActive&&hub.IsVisible,"double click beside settings hides frames only");
            Desk.TestDesktopGesture();DisplayForTest();
            CheckClick(!Desk.Hidden&&Hub.Visible,"restore while settings remain open");
        }finally{hub.Close();}
        CheckClick(!Hub.Visible,"closing modeless preferences releases its instance");
        ClickAt(head,100,1,true);
        CheckClick(HeaderPending&&!Model.Fold&&!Desk.Hidden,"first header click defers folding");
        ClickAt(head,140,2,true);
        CheckClick(!HeaderPending&&Desk.Hidden&&!IsVisible&&!Model.Fold,"double click locked header hides without changing fold");
        Desk.TestDesktopGesture();DisplayForTest();
        GestureCheck.WaitForSingle();
        CheckClick(!Desk.Hidden&&!Model.Fold,"no delayed fold after restore");
        ClickAt(body,800,1,false);ClickAt(body,860,2,false);
        CheckClick(Desk.Hidden&&!IsVisible&&!Model.Fold,"body double click hides the desktop too");
        Desk.TestDesktopGesture();DisplayForTest();
        BeginGesture(body,1010,1,true);MoveGesture(new Point(15,113));MoveGesture(body);EndGesture(body,1040,true,false);
        ClickAt(body,1100,2,false);
        CheckClick(!Desk.Hidden,"drag out and back does not prime a body gesture");
        CancelGesture();
        BeginGesture(body,1120,1,false);EndGesture(body,1130,false,false);ClickAt(body,1180,2,false);
        CheckClick(!Desk.Hidden,"modified click does not prime a pair");
        CancelGesture();
        ClickAt(head,1260,1,true);GestureCheck.WaitForSingle();UpdateLayout();
        CheckClick(!HeaderPending&&Model.Fold&&!Desk.Hidden,"single header click still folds after the system interval");
        head=At(title,this);
        Desk.Data.Hover=true;delay.Start();ClickAt(head,2300,1,true);
        CheckClick(!delay.IsEnabled&&HeaderPending&&!transient&&Model.Fold,"a pending double click suspends hover expansion");
        ClickAt(head,2355,2,true);
        CheckClick(Desk.Hidden&&Model.Fold&&!transient&&!HeaderPending,"double-clicking a collapsed frame preserves its state");
        Desk.TestDesktopGesture();DisplayForTest();
        transient=true;Build();GestureCheck.Flush();
        Desk.FrameDoubleClick(true);
        CheckClick(!IsVisible&&!transient&&Model.Fold&&!closing.IsEnabled&&!delay.IsEnabled,"hidden hover preview is cleared");
        Desk.TestDesktopGesture();DisplayForTest();Desk.Data.Hover=false;
        Desk.SetDoubleClick(false,1);head=At(title,this);
        ClickAt(head,3100,1,true);UpdateLayout();
        CheckClick(!Model.Fold&&!HeaderPending,"gesture off keeps immediate title clicks");
        Desk.SetDoubleClick(true,0);ClickAt(body,3200,1,false);ClickAt(body,3300,2,false);
        CheckClick(!Desk.Hidden,"desktop scope excludes the frame body");
        Desk.SetDoubleClick(true,2);ClickAt(head,3400,1,true);Desk.SetDoubleClick(true,1);
        CheckClick(!HeaderPending&&!Model.Fold,"range change cancels the pending title action");
        Model.Locked=false;Model.ClearPanel=Model.Borderless=1;Build();GestureCheck.Flush();UpdateLayout();
        Point blank=PointToScreen(body);
        CheckClick(plate.Background==null&&Desk.TestTarget(blank)==Hwnd,"borderless transparent blank is a frame target without a background");
        CheckClick(Desk.TestTarget(PointToScreen(At((Border)tiles.Children[0],this)))==IntPtr.Zero,
            "transparent padding over a file is excluded");
        CheckClick(GestureZone(At(grip,this))==Zone.Control,"resize grip is not a blank");
        Desk.SetDoubleClick(true,0);
        CheckClick(Desk.TestTarget(blank)==IntPtr.Zero,"desktop-only cannot fire through a transparent frame");
        Desk.SetDoubleClick(true,2);
        CheckClick(Desk.TestTarget(blank)==Hwnd&&Desk.TestTarget(new Point(5,5))==new IntPtr(-1),
            "transparent body and real desktop keep separate identities in both mode");
        int x=Model.X,y=Model.Y;
        moved=false;tracking=Desk.Busy=true;AbortTracking();
        CheckClick(Model.X==x&&Model.Y==y&&!tracking&&!Desk.Busy&&!Model.Fold,"lost capture without movement never persists clamped position");
        Model.Filter="definitely-no-matching-results";Build();GestureCheck.Flush();UpdateLayout();
        CheckClick(tiles.Children.Count==1&&GestureZone(At((FrameworkElement)tiles.Children[0],this))==Zone.Control,
            "clear-filter action is not a blank");
        Model.Filter="";Model.ClearPanel=0;Model.Items.Clear();
        for(int n=0;n<130;n++)Model.Items.Add(System.IO.Path.Combine(Desk.Home,"item"+n+".txt"));
        Model.Items.AddRange(new[]{System.IO.Path.Combine(Desk.Home,"Folder"),System.IO.Path.Combine(Desk.Home,"App.lnk"),Desk.Bin});
        Build();GestureCheck.Flush();UpdateLayout();
        CheckClick(pager.IsVisible&&GestureZone(At(pager,this))==Zone.Control&&
            handle.IsVisible&&GestureZone(At(handle,this))==Zone.Control,"page navigation and scrollbar are excluded");
        CheckTilePress();
    }
}
