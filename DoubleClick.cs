using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using MousePoint=DesktopActions.Point;

internal static partial class Desk {
    const int DesktopOnly=0,FramesOnly=1,Either=2;
    static int ValidScope(int scope){return scope==FramesOnly||scope==Either?scope:DesktopOnly;}

    static void ResetInput(){
        if(Actions!=null)Actions.ResetGesture();
        foreach(var window in windows)window.CancelGesture();
    }
    // Ordinary frames receive WPF events directly. In frames-only mode we
    // need desktop input solely to see transparent holes or to restore.
    static bool NeedsDesktopInput(){
        if(!Data.Dbl||Closing||sleeping||lockedSession)return false;
        if(clean||Data.DblScope!=FramesOnly)return true;
        if(!Hidden)foreach(var box in Data.Boxes)if(box.NoFill)return true;
        return false;
    }
    static void SyncDoubleClick(){
        ResetInput();
        if(Actions==null)return;
        SyncBlankInput();
        bool on=NeedsDesktopInput();
        if(Actions.EnableDoubleClick(on))return;
        if(on){
            Data.Dbl=false;
            Changed();Hub.Reload();
            if(hiddenByGesture)SwitchWallpaper(false);
        }
        Notify(Actions.DoubleClickError??"无法切换双击隐藏功能。请在设置中重试。");
    }
    public static void SetDoubleClick(bool enabled,int scope){
        scope=ValidScope(scope);
        if(Data.Dbl==enabled&&Data.DblScope==scope)return;
        Data.Dbl=enabled;Data.DblScope=scope;
        SyncDoubleClick();
        if(!Data.Dbl&&hiddenByGesture)SwitchWallpaper(false);
        Changed();Hub.Reload();
    }
    static void ModalInputChanged(object sender,EventArgs args){ResetInput();}
    static bool GestureReady {
        get{return Data.Dbl&&!Closing&&!sleeping&&!lockedSession&&!Busy&&!confirming&&
            !System.Windows.Interop.ComponentDispatcher.IsThreadModal;}
    }
    // Scope affects hiding only. A hidden frame cannot receive a second
    // double-click, so the actual desktop is always the way back.
    internal static bool AllowsGesture(bool frame){
        if(!GestureReady)return false;
        if(clean)return !frame;
        return frame?!Hidden&&Data.DblScope!=DesktopOnly:Data.DblScope!=FramesOnly;
    }
    // Raw input reaches here only for a verified, empty Explorer surface.
    // Do not add a hit-test layer to transparent panels or forward any input.
    static IntPtr DesktopTarget(int x,int y){
        if(!GestureReady)return IntPtr.Zero;
        if(!Hidden){
            foreach(var frame in windows){
                var zone=frame.TransparentZone(x,y);
                if(zone==Frame.Zone.Outside)continue;
                return zone==Frame.Zone.Body&&AllowsGesture(true)?frame.Hwnd:IntPtr.Zero;
            }
        }
        return AllowsGesture(false)?new IntPtr(-1):IntPtr.Zero;
    }
    static void BlankDoubleClick(){
        // The receiver cancels queued messages whenever the scope, session
        // or desktop changes. It already matched both releases to one target.
        if(GestureReady)Guard(()=>SwitchWallpaper(true));
    }
    internal static void FrameDoubleClick(bool inFrame){
        if(AllowsGesture(inFrame))Guard(()=>SwitchWallpaper(true));
    }
}

internal sealed partial class Frame {
    internal enum Zone {Outside,Control,Header,Body}
    DesktopActions.Gesture clicks;
    DispatcherTimer singleHeader;
    int marginX,marginY,gestureDragX,gestureDragY;
    uint clickTime;
    bool HeaderPending {get{return singleHeader!=null&&singleHeader.IsEnabled;}}
    enum TileAction {None,Open,Properties}
    string lastFile;
    int lastFileTime;
    TileAction lastFileAction;

    bool SameFile(string path,int clicksOnWindow,int time){
        return clicksOnWindow==2&&Desk.Eq(lastFile,path)&&
            unchecked((uint)(time-lastFileTime))<=(uint)Forms.SystemInformation.DoubleClickTime;
    }

    // A second press may be the start of a drag. Both clicks must finish
    // on the same tile with the same modifiers before invoking a command.
    struct TilePress {
        Point start;
        int stamp;
        bool held,second,group;
        TileAction action;
        ModifierKeys deferredSelection;
        const double DragDistanceSquared=6*6;
        public bool Held {get{return held;}}

        static TileAction Intent(ModifierKeys mods){
            return mods==ModifierKeys.None?TileAction.Open:
                mods==ModifierKeys.Alt?TileAction.Properties:TileAction.None;
        }
        public bool Down(Frame frame,string file,Point at,ModifierKeys mods,int count,int time,bool dismissed){
            start=at;stamp=time;
            action=dismissed?TileAction.None:Intent(mods);
            second=action!=TileAction.None&&frame.lastFileAction==action&&frame.SameFile(file,count,time);
            frame.lastFile=null;
            bool selected=frame.selected.Contains(file);
            // Keep the full drag source until a clean release distinguishes
            // a Ctrl click from a copy or shortcut drag.
            bool defer=selected&&(mods==ModifierKeys.Control||mods==(ModifierKeys.Control|ModifierKeys.Shift));
            deferredSelection=defer&&!dismissed?mods:ModifierKeys.None;
            group=selected&&(mods==ModifierKeys.None||mods==ModifierKeys.Alt)&&frame.MultipleSelected;
            if(!group&&!defer)frame.Select(file,mods);
            held=frame.selected.Contains(file);
            return held;
        }
        public void Cancel(){held=false;}
        public bool StartDrag(Point at){
            if(!held||(at-start).LengthSquared<=DragDistanceSquared)return false;
            held=false;return true;
        }
        public TileAction Up(Frame frame,string file,Point at,ModifierKeys mods,bool inside){
            bool click=held&&inside&&(at-start).LengthSquared<=DragDistanceSquared;
            held=false;
            if(!click)return TileAction.None;
            if(deferredSelection!=ModifierKeys.None){
                if(frame.selected.Contains(file))frame.Select(file,deferredSelection);
                return TileAction.None;
            }
            if(action==TileAction.None||Intent(mods)!=action||action==TileAction.Properties&&!Desk.Local(file))
                return TileAction.None;
            if(second)return action;
            frame.lastFile=file;frame.lastFileTime=stamp;frame.lastFileAction=action;
            if(group&&action==TileAction.Open)frame.Select(file,ModifierKeys.None);
            return TileAction.None;
        }
    }

    // A frame can contain arbitrary tile subtrees, disabled buttons and custom
    // scroll controls. Whitelist the header/background after excluding them.
    internal Zone GestureZone(Point p){
        if(p.X<0||p.Y<0||p.X>=ActualWidth||p.Y>=ActualHeight)return Zone.Outside;
        if(hoverClip!=null&&!hoverClip.Rect.Contains(p))return Zone.Outside;
        var item=InputHitTest(p) as DependencyObject;
        while(item!=null&&item!=this){
            if(item==grip||item==rail||item==pager||item is ButtonBase||item is Thumb)return Zone.Control;
            var view=item as FrameworkElement;
            if(view!=null&&(view.Tag is string||view.Cursor==Cursors.Hand))return Zone.Control;
            if(item==header)return Zone.Header;
            var content=item as FrameworkContentElement;
            item=content!=null?content.Parent:VisualTreeHelper.GetParent(item);
        }
        return InBody(p)?Zone.Body:Zone.Control;
    }
    internal Zone TransparentZone(int x,int y){
        if(Loose||!ClearPanel||Folded||!IsVisible||WindowState==WindowState.Minimized)return Zone.Outside;
        Point p=PointFromScreen(new Point(x,y));
        // The title stays beneath the content on an upward hover expansion.
        if(!OverTransparentBody(p))return Zone.Outside;
        return GestureZone(p);
    }
    internal void CancelGesture(){
        if(clicks!=null)clicks.Clear();
        if(singleHeader!=null)singleHeader.Stop();
    }
    internal void HideOnDesktop(){
        CancelGesture();Hide();CancelHover();
    }
    static MousePoint DevicePoint(Point p){return new MousePoint(Desk.PX(p.X),Desk.PX(p.Y));}
    static bool IsClick(Zone zone){return zone==Zone.Header||zone==Zone.Body;}
    void BeginGesture(Point p,int time,int count,bool plain){
        if(!plain||!Desk.AllowsGesture(!Loose)){CancelGesture();return;}
        var zone=GestureZone(p);
        if(!IsClick(zone)){CancelGesture();return;}
        if(zone==Zone.Header)HoldPreview();
        if(clicks==null)clicks=new DesktopActions.Gesture();
        if(count<=1)clicks.Clear(); // Unrelated WPF clicks invalidate the first click.
        if(singleHeader!=null)singleHeader.Stop();
        var size=Forms.SystemInformation.DoubleClickSize;
        clickTime=(uint)Forms.SystemInformation.DoubleClickTime;
        marginX=DesktopActions.ClickDistance(size.Width,Desk.Scale);
        marginY=DesktopActions.ClickDistance(size.Height,Desk.Scale);
        var drag=Forms.SystemInformation.DragSize;
        gestureDragX=DesktopActions.DragDistance(drag.Width,Desk.Scale);
        gestureDragY=DesktopActions.DragDistance(drag.Height,Desk.Scale);
        clicks.Press(DevicePoint(p),time,clickTime,marginX,marginY,new IntPtr((int)zone));
    }
    void MoveGesture(Point p){
        if(clicks!=null&&clicks.Held)clicks.Move(DevicePoint(p),gestureDragX,gestureDragY);
    }
    void EndGesture(Point p,int time,bool plain,bool isHeader){
        var zone=GestureZone(p);
        if(!IsClick(zone)||(zone==Zone.Header)!=isHeader){CancelGesture();return;}
        if(!plain||!Desk.AllowsGesture(!Loose)||clicks==null||!clicks.Held){
            CancelGesture();
            if(isHeader)Toggle();
            return;
        }
        bool fire=clicks.Release(DevicePoint(p),time,clickTime,gestureDragX,gestureDragY,new IntPtr((int)zone));
        if(fire){
            CancelGesture();
            Desk.FrameDoubleClick(!Loose);
        }else if(isHeader){
            // A first click must never change Fold before we know whether the
            // second is coming. The dedicated chevron still acts immediately.
            if(singleHeader==null){
                singleHeader=new DispatcherTimer(DispatcherPriority.Background);
                singleHeader.Tick+=delegate{
                    CancelGesture();
                    if(IsVisible&&!Desk.Hidden&&!Desk.Closing&&!Desk.Busy)Toggle();
                };
            }
            singleHeader.Interval=TimeSpan.FromMilliseconds(clickTime+8);
            singleHeader.Start();
        }
    }
    void WatchGestures(){
        PreviewMouseDown+=(s,e)=>{
            if(MenuDismiss.DismissedBy(e)){lastFile=null;CancelGesture();return;}
            if(e.ChangedButton!=MouseButton.Left||e.ClickCount!=2)lastFile=null;
            if(e.ChangedButton!=MouseButton.Left){CancelGesture();return;}
            if(!Desk.Data.Dbl)return;
            BeginGesture(e.GetPosition(this),e.Timestamp,e.ClickCount,Keyboard.Modifiers==ModifierKeys.None);
        };
        PreviewMouseMove+=(s,e)=>{
            if(clicks!=null&&clicks.Pending)MoveGesture(e.GetPosition(this));
        };
        PreviewMouseUp+=(s,e)=>{
            if(tracking||e.ChangedButton!=MouseButton.Left||clicks==null||!clicks.Held)return;
            EndGesture(e.GetPosition(this),e.Timestamp,Keyboard.Modifiers==ModifierKeys.None,false);
        };
        PreviewMouseWheel+=delegate{CancelGesture();};
        IsVisibleChanged+=delegate{if(!IsVisible){lastFile=null;CancelGesture();}};
        Closed+=delegate{CancelGesture();};
    }
}
