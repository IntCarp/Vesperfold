using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Rectangle=System.Drawing.Rectangle;

internal static partial class Desk {
    static void SyncBlankInput(){
        if(Actions!=null&&!Testing)Actions.EnableBlankInput(LiveSourcesAllowed&&
            (Data.Managed||Data.Boxes.Any(b=>b.NoFill)));
    }
    internal static bool BlankAvailable {
        get{return LiveSourcesAllowed&&!Busy&&!confirming&&Dragging==null&&
            !ComponentDispatcher.IsThreadModal;}
    }
    internal static bool ResolveBlank(int x,int y,out Frame frame){
        frame=null;
        if(!BlankAvailable)return false;
        foreach(var candidate in windows){
            var zone=candidate.TransparentZone(x,y);
            if(zone==Frame.Zone.Outside)continue;
            if(zone!=Frame.Zone.Body)return false;
            frame=candidate;
            return true;
        }
        return Data.Managed;
    }
    internal static bool FileViewOwnsFocus(IntPtr window){
        if(window==IntPtr.Zero)return false;
        foreach(var frame in windows)
            if(frame.IsVisible&&frame.Hwnd==window)return true;
        return false;
    }
    internal static void ZoomBlankFiles(Frame frame,int delta){
        var view=BandOwner(frame);
        if(view!=null&&(frame!=null||Data.Managed))view.ZoomFromPointer(delta);
    }
}

// Reuse the shell-verified input stream. No keyboard hooks, synthesized
// events or permanent overlay. Normal motion packets return in Observe.
internal sealed partial class DesktopActions {
    // Raw packets can precede Explorer's activation, omit intermediate
    // cursor positions or be coalesced by a touchpad. A brief transition
    // is allowed, but never issue a focus request to a background view.
    internal enum BlankResult { Wait, Paint, Click, Commit, Cancel }
    internal sealed class BlankDrag {
        internal bool Held,Dragging,Released;
        internal bool CanScroll {get{return Held&&Dragging&&!Released&&!missing;}}
        internal Point Start,End;
        int dx,dy,started,released,missingAt;
        bool verified,missing,painted;
        IntPtr original;
        Point lastPaint;
        internal void Press(Point p,int now,int x,int y,IntPtr current,bool accepted){
            Held=true;Dragging=Released=missing=painted=false;
            Start=End=p;started=now;dx=x;dy=y;
            original=current;verified=accepted;
        }
        internal void Clear(){Held=Dragging=Released=false;original=IntPtr.Zero;}
        internal void Move(Point p){
            if(!Held||Released)return;
            End=p;
            if(!Dragging)Dragging=Math.Abs((long)p.X-Start.X)>dx||Math.Abs((long)p.Y-Start.Y)>dy;
        }
        internal void Release(Point p,int now){
            if(!Held||Released)return;
            Move(p);Released=true;released=now;
        }
        internal BlankResult Sample(int now,IntPtr current,bool accepted,Point cursor,bool down){
            if(!Held)return BlankResult.Cancel;
            if(accepted)verified=true;
            else if(current!=IntPtr.Zero&&(verified||current!=original||
                unchecked((uint)(now-started))>200u))return BlankResult.Cancel;
            if(Released){
                if(unchecked((uint)(now-released))>180u)return BlankResult.Cancel;
                return accepted?(Dragging?BlankResult.Commit:BlankResult.Click):BlankResult.Wait;
            }
            if(!down){
                // The native button state can advance one dispatch before
                // the matching WM_INPUT. An absent up must not strand a band.
                if(!missing){missing=true;missingAt=now;}
                return unchecked((uint)(now-missingAt))>80u?BlankResult.Cancel:BlankResult.Wait;
            }
            missing=false;
            Move(cursor);
            if(!Dragging||(!accepted&&current!=IntPtr.Zero)||
                (painted&&lastPaint.X==End.X&&lastPaint.Y==End.Y))return BlankResult.Wait;
            painted=true;lastPaint=End;
            return BlankResult.Paint;
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point position);
    readonly BlankDrag blankDrag=new BlankDrag();
    DispatcherTimer blankTimer;
    bool blankInput,bandStarted;
    internal bool SelectingBlank {get{return blankDrag.Dragging;}}
    internal bool ScrollingBlank(Frame frame){return blankFrame==frame&&blankDrag.CanScroll;}
    internal void BlankFrameHidden(Frame frame){
        if(blankDrag.Held&&(blankFrame==frame||blankFrame==null&&frame.Model==null))CancelBlankInput();
    }
    Frame blankFrame;
    ModifierKeys blankMods;
    int blankButton,blankSerial;
    internal void EnableBlankInput(bool enable){
        if(disposed||enable==blankInput)return;
        CancelBlankInput();
        string error;
        blankInput=SetMouse(enable||doubleClickRequested||menuReceiver!=null,out error)&&enable;
    }
    void CancelBlankInput(){
        unchecked{blankSerial++;}
        if(blankTimer!=null&&blankTimer.IsEnabled)blankTimer.Stop();
        bool cancel=bandStarted;
        bandStarted=false;
        blankDrag.Clear();
        blankFrame=null;
        if(cancel)Desk.CancelFileBand();
    }
    static bool OwnsBlank(IntPtr h){
        return h!=IntPtr.Zero&&(NativeLayer.DesktopHasFocus()||Desk.FileViewOwnsFocus(h));
    }
    internal static int WheelDelta(int buttons,ushort data,ModifierKeys mods){
        return buttons==0x0400&&mods==ModifierKeys.Control?unchecked((short)data):0;
    }
    void ObserveBlankWheel(int buttons,ushort data,Point point,ref bool? blank){
        // Only raw packets over the actual desktop reach here. WPF delivers
        // its own wheel event on opaque panels and icon cells.
        if(buttons!=0x0400||blankDrag.Held||!Desk.BlankAvailable||dispatcher.HasShutdownStarted||
           GetAsyncKeyState(17)>=0||GetAsyncKeyState(16)<0||GetAsyncKeyState(18)<0||
           GetAsyncKeyState(91)<0||GetAsyncKeyState(92)<0||GetAsyncKeyState(1)<0||
           GetAsyncKeyState(2)<0||unchecked((uint)(Environment.TickCount-GetMessageTime()))>500u||
           !OwnsBlank(GetForegroundWindow())||!BlankAt(point,ref blank))return;
        int delta=WheelDelta(buttons,data,ModifierKeys.Control);
        Frame frame;
        if(delta==0||!Desk.ResolveBlank(point.X,point.Y,out frame))return;
        int serial=blankSerial;
        dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
            if(disposed||!blankInput||serial!=blankSerial||menuReceiver!=null||
               !Desk.BlankAvailable||!OwnsBlank(GetForegroundWindow()))return;
            Frame target;
            if(Desk.ResolveBlank(point.X,point.Y,out target)&&target==frame)
                Desk.Guard(()=>Desk.ZoomBlankFiles(target,delta));
        }));
    }
    void ObserveBlankInput(int buttons,Point p,ref bool? blank){
        if(buttons==0){blankDrag.Move(p);return;}
        bool swapped=GetSystemMetrics(23)!=0;
        int down=swapped?4:1,up=down<<1;
        if(buttons==down||buttons==(down|up)){
            bool interrupted=blankDrag.Held&&!blankDrag.Released;
            CancelBlankInput();
            int epoch=blankSerial;
            if(interrupted||!Desk.BlankAvailable||GetAsyncKeyState(18)<0||GetAsyncKeyState(91)<0||
                GetAsyncKeyState(92)<0||unchecked(Environment.TickCount-GetMessageTime())>1500||
                !BlankAt(p,ref blank)||epoch!=blankSerial||!Desk.ResolveBlank(p.X,p.Y,out blankFrame))return;
            blankMods=(GetAsyncKeyState(16)<0?ModifierKeys.Shift:ModifierKeys.None)|
                (GetAsyncKeyState(17)<0?ModifierKeys.Control:ModifierKeys.None);
            blankButton=swapped?2:1;
            var active=GetForegroundWindow();
            blankDrag.Press(p,Environment.TickCount,DragDistance(GetSystemMetrics(68),Desk.Scale),
                DragDistance(GetSystemMetrics(69),Desk.Scale),active,OwnsBlank(active));
            if(blankTimer==null){
                blankTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};
                blankTimer.Tick+=delegate{SampleBlank();};
            }
            blankTimer.Start();
            if(buttons==down)return;
        }
        if(!blankDrag.Held)return;
        if((buttons&up)==0||(buttons&~(up|down))!=0||dispatcher.HasShutdownStarted){
            CancelBlankInput();return;
        }
        blankDrag.Release(p,Environment.TickCount);
        if(!blankDrag.Dragging&&!BlankAt(p,ref blank)){CancelBlankInput();return;}
        int serial=blankSerial;
        dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
            if(serial==blankSerial)SampleBlank();
        }));
    }
    // Only active between a verified press and release. Throttle native
    // checks and drawing even on a mouse reporting thousands of packets/s.
    void SampleBlank(){
        if(!blankDrag.Held)return;
        try{
            if(!Desk.BlankAvailable||GetAsyncKeyState(27)<0||GetAsyncKeyState(18)<0||
                GetAsyncKeyState(91)<0||GetAsyncKeyState(92)<0||
                (blankFrame!=null&&(!blankFrame.IsVisible||!blankFrame.BodyVisible))){
                CancelBlankInput();return;
            }
            Point position=blankDrag.End;
            bool down=!blankDrag.Released&&GetAsyncKeyState(blankButton)<0;
            if(down&&!GetCursorPos(out position)){CancelBlankInput();return;}
            var active=GetForegroundWindow();
            var state=blankDrag.Sample(Environment.TickCount,active,OwnsBlank(active),position,down);
            if(blankDrag.Dragging)gesture.Clear();
            if(state==BlankResult.Wait)return;
            if(state==BlankResult.Cancel){CancelBlankInput();return;}
            var start=blankDrag.Start;var end=blankDrag.End;
            var frame=blankFrame;var mods=blankMods;
            if(state==BlankResult.Click){
                CancelBlankInput();
                Frame target;
                if(Desk.ResolveBlank(end.X,end.Y,out target)&&target==frame)Desk.FocusBlankFiles(frame,mods);
                return;
            }
            bool final=state==BlankResult.Commit;
            if(final){bandStarted=false;CancelBlankInput();}
            else bandStarted=true;
            var r=Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),
                Math.Max(start.X,end.X)+1,Math.Max(start.Y,end.Y)+1);
            if(!Desk.UpdateFileBand(frame,r,mods,final,new System.Drawing.Point(end.X,end.Y)))CancelBlankInput();
        }catch(InvalidOperationException){
            // An HWND can be torn down between validation and PointToScreen.
            CancelBlankInput();
        }
    }
}
