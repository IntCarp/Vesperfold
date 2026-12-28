using System;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;

// Only isolated WPF windows. No input synthesis, shell icon changes, user
// configuration or disk fixtures are needed for the transition checks.
internal static class HoverCheck {
    static int count;
    internal static void Check(bool value,string message){
        if(!value)throw new InvalidOperationException(message);
        count++;Console.WriteLine("PASS "+message);
    }
    internal static void Pump(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        Desk.Home=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Vesperfold.Hover."+Guid.NewGuid().ToString("N"));
        Desk.Dirs=new[]{System.IO.Path.Combine(Desk.Home,"Desk"),System.IO.Path.Combine(Desk.Home,"Public")};
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        try{
            Desk.Data=new Layout{Hover=true,Dbl=true,DblScope=1};
            Desk.SetRendering(true);
            var area=Forms.Screen.PrimaryScreen.WorkingArea;
            foreach(bool bottom in new[]{false,true}){
                var box=new Box{Name="悬停预览",X=area.Left+42,Y=bottom?area.Bottom-Desk.PX(43):area.Top+21,
                    W=Desk.PX(302),H=Desk.PX(260),Glyph=3,Tint=0,Fold=true};
                Desk.Data.Boxes.Add(box);
                var test=new Frame(box);
                try{test.HoverChecks(bottom);test.DropHoverChecks(bottom);}finally{test.Close();}
                var detached=new Frame(box);
                try{detached.HoverMoveChecks(bottom);detached.ResizeChecks(bottom);}finally{detached.Close();}
                Desk.Data.Boxes.Remove(box);
            }
            Check(!System.IO.Directory.Exists(Desk.Home)&&Desk.Actions==null,"no configuration writes or desktop input registration");
            Console.WriteLine("COMPLETE "+count);return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex);return 1;}
        finally{app.Shutdown();}
    }
}

internal static partial class Desk {
    internal static int HoverHistory {get{return undo.Count;}}
}

internal sealed partial class Frame {
    static void CheckHover(bool value,string label){HoverCheck.Check(value,label);}
    Point TitlePoint(){return title.TranslatePoint(new Point(title.ActualWidth/2,title.ActualHeight/2),this);}
    double HeaderY(){return Top+TitlePoint().Y;}
    void SettleHover(){
        for(int i=0;i<35&&hoverClip!=null;i++)HoverCheck.Pump(20);
        UpdateLayout();
        CheckHover(hoverClip==null&&root.Clip==null&&!hoverClosing,"transition releases the clip and clock");
    }
    byte BodyAlpha(){
        int width=(int)Math.Ceiling(root.ActualWidth),height=(int)Math.Ceiling(root.ActualHeight);
        var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bmp.Render(root);
        byte[] pixel=new byte[4];
        bmp.CopyPixels(new Int32Rect(width/2,height/2,1,1),pixel,4,0);
        return pixel[3];
    }
    internal void HoverChecks(bool bottom){
        int x=Model.X,y=Model.Y,h=Model.H,w=Model.W;
        Build();Show();UpdateLayout();HoverCheck.Pump(30);UpdateLayout();
        CheckHover(!IsActive&&Left< -10000&&Top< -10000&&Folded,"isolated collapsed frame");
        double anchor=HeaderY();
        CheckHover(delay.Interval.TotalMilliseconds>=65&&delay.Interval.TotalMilliseconds<=100&&
            closing.Interval.TotalMilliseconds>=170&&closing.Interval.TotalMilliseconds<=230,"short entry and tolerant exit timings");
        EnterHover();CheckHover(delay.IsEnabled&&!transient,"entry is deferred");
        LeaveHover();CheckHover(!delay.IsEnabled&&!transient,"a pass over the title cancels before expansion");
        resizing=true;EnterHover();
        CheckHover(delay.IsEnabled,"a previous resize handle press without movement cannot block hover");
        resizing=false;LeaveHover();
        Desk.Busy=true;HoverElapsed(true);Desk.Busy=false;
        CheckHover(!transient&&Model.Fold,"drag and right-click menu block opening");
        var hit=TitlePoint();EnterHover();BeginGesture(hit,100,1,true);EndGesture(hit,110,true,true);
        HoverElapsed(true);
        CheckHover(HeaderPending&&!delay.IsEnabled&&!transient,"pending second click prevents accidental expansion");
        CancelGesture();
        EnterHover();HoverElapsed(true);UpdateLayout();
        CheckHover(transient&&!Folded&&Model.Fold&&hoverAbove==bottom&&Math.Abs(HeaderY()-anchor)<1.5,
            "expansion keeps the title at its original screen coordinate");
        CheckHover((root.Clip!=null)==SystemParameters.ClientAreaAnimation,"transition honors the Windows animation setting");
        SettleHover();
        CheckHover(BodyAlpha()>0&&viewer.IsVisible&&grip.IsVisible&&grip.Cursor==Cursors.SizeNWSE,
            "expanded content exposes a bottom-right resize handle without pinning");
        var corner=new Point(ActualWidth-1,ActualHeight-1);
        var edgeHit=InputHitTest(corner) as DependencyObject;
        CheckHover(edgeHit!=null&&(edgeHit==grip||grip.IsAncestorOf(edgeHit))&&GestureZone(corner)==Zone.Control,
            "the actual outermost bottom-right corner is a resize control");
        var originalTile=tiles.Children[0];
        LeaveHover();EnterHover();
        CheckHover(!closing.IsEnabled&&transient,"fast re-entry cancels the grace timer");
        Desk.Busy=true;LeaveHover();LeaveElapsed(false);PauseHover();
        CheckHover(transient&&tiles.Children[0]==originalTile&&!closing.IsEnabled,"pausing during a drag preserves the original elements");
        Desk.Busy=false;ResumeHover();
        CheckHover(closing.IsEnabled,"resuming outside the title restarts the exit grace period");
        LeaveElapsed(false);
        if(SystemParameters.ClientAreaAnimation){
            CheckHover(hoverClosing&&hoverClip!=null,"exit animates in the original direction");
            HoverCheck.Pump(24);
            if(hoverClip!=null){
                double before=hoverClip.Rect.Height;
                EnterHover();
                CheckHover(transient&&(!hoverClosing)&&(hoverClip==null||Math.Abs(before-hoverClip.Rect.Height)<2),
                    "reversal continues at the visible height");
            }else HoverElapsed(true);
            SettleHover();
        }else HoverElapsed(true);
        LeaveHover();LeaveElapsed(false);SettleHover();
        CheckHover(Folded&&Model.Fold&&Math.Abs(HeaderY()-anchor)<1.5&&Model.H==h&&Model.W==w&&Model.X==x&&Model.Y==y,
            "collapse restores the original title, size and model anchor");

        Model.ClearPanel=Model.Borderless=1;
        HoverElapsed(true);SettleHover();
        var gap=new Point(ActualWidth*.5,ActualHeight*.5);
        CheckHover(BodyAlpha()==0&&OverTransparentBody(gap)&&!OverTransparentBody(new Point(-5,gap.Y)),
            "alpha-zero body passes through and recognizes its inner bounds");
        var opposite=new Point(ActualWidth*.5,bottom?17:ActualHeight-17);
        var device=PointToScreen(opposite);
        var titleDevice=PointToScreen(TitlePoint());
        CheckHover(GestureZone(TitlePoint())==Zone.Header&&GestureZone(opposite)==Zone.Body&&
            TransparentZone((int)Math.Round(device.X),(int)Math.Round(device.Y))==Zone.Body&&
            TransparentZone((int)Math.Round(titleDevice.X),(int)Math.Round(titleDevice.Y))==Zone.Outside,
            "transparent double click excludes the title and includes the far edge in either direction");
        LeaveHover();LeaveElapsed(OverTransparentBody(gap));
        CheckHover(transient&&!hoverClosing&&closing.IsEnabled,"crossing a transparent gap does not collapse");
        var duringDrag=tiles.Children[0];
        PauseHover();LeaveHover();LeaveElapsed(false);EnterHover();LeaveHover();
        CheckHover(transient&&!hoverClosing&&!closing.IsEnabled&&tiles.Children[0]==duringDrag,
            "dragging through a hole and back keeps the same tile without another timer");
        ResumeHover();
        Model.ClearPanel=0;Build();UpdateLayout();
        CheckHover(!OverTransparentBody(gap)&&BodyAlpha()>0&&Math.Abs(HeaderY()-anchor)<1.5,
            "switch to normal fill while expanded keeps the header in place");
        Model.ClearPanel=1;Build();UpdateLayout();
        CheckHover(OverTransparentBody(gap)&&BodyAlpha()==0&&Math.Abs(HeaderY()-anchor)<1.5,
            "switch back to transparent while expanded restores pass-through");
        LeaveElapsed(false);SettleHover();
        CheckHover(Folded&&!delay.IsEnabled&&!closing.IsEnabled,"outside the gap all idle timers stop");
        HoverElapsed(true);HideOnDesktop();
        CheckHover(!IsVisible&&!transient&&Model.Fold&&hoverClip==null&&!delay.IsEnabled&&!closing.IsEnabled,
            "hiding during entry restores the stored fold");
        Show();UpdateLayout();HoverElapsed(true);Desk.Data.Hover=false;Build();UpdateLayout();
        CheckHover(Folded&&!transient&&root.Clip==null&&Model.H==h,"turning off hover clears a pending preview");
        Desk.Data.Hover=true;Model.ClearPanel=Model.Borderless=-1;
        HoverElapsed(true);SettleHover();Toggle();UpdateLayout();
        CheckHover(!Model.Fold&&!transient&&Math.Abs(HeaderY()-anchor)<1.5&&Model.H==h&&Model.Y==y&&
            !delay.IsEnabled&&!closing.IsEnabled,"pinning keeps the header stationary without rewriting the anchor");
        Build();UpdateLayout();
        CheckHover(Math.Abs(HeaderY()-anchor)<1.5&&hoverAbove==bottom,"pinned layout survives a redraw");
        Toggle();UpdateLayout();
        CheckHover(Folded&&!hoverAbove&&!hoverPinned&&Math.Abs(HeaderY()-anchor)<1.5,"pin then collapse restores normal header layout");
    }
    bool DropDelayIdle {get{return dropSession==null&&(dropDelay==null||!dropDelay.IsEnabled);}}
    static readonly ConstructorInfo hoverArgs=typeof(DragEventArgs).GetConstructor(
        BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(IDataObject),typeof(DragDropKeyStates),
        typeof(DragDropEffects),typeof(DependencyObject),typeof(Point)},null);
    void RouteHover(RoutedEvent kind,IDataObject data){
        var e=(DragEventArgs)hoverArgs.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,
            DragDropEffects.Move,title,new Point(title.ActualWidth/2,title.ActualHeight/2)});
        e.RoutedEvent=kind;
        title.RaiseEvent(e);
        if(kind!=DragDrop.DragLeaveEvent&&(!e.Handled||e.Effects!=DragDropEffects.Move))
            throw new InvalidOperationException("unhandled drag hover event "+kind.Name);
    }
    internal void DropHoverChecks(bool bottom){
        int x=Model.X,y=Model.Y,h=Model.H,w=Model.W;
        double anchor=HeaderY();
        Model.ClearPanel=Model.Borderless=1;Build();UpdateLayout();
        string item=System.IO.Path.Combine(Desk.Dirs[0],"测试图标.txt");
        var source=new Box{Name="拖出窗口",W=w,H=h,X=x,Y=y,Fold=true};
        source.Items.Add(item);Desk.Data.Boxes.Add(source);
        var origin=new Frame(source);
        try{
            origin.Build();origin.Show();origin.UpdateLayout();
            CheckHover(!origin.IsActive&&origin.Left< -10000&&origin.Top< -10000,"drag source stays offscreen");
            origin.HoverElapsed(true);origin.SettleHover();
            var tile=origin.tiles.Children[0];
            var move=new IconDrag(new[]{item},source);
            Desk.Busy=true;DragSurface(true);origin.DragSurface(true);
            HoverDrop(true);
            CheckHover(Folded&&DropDelayIdle,"an external drag cannot open a folded frame");
            Desk.Dragging=new IconDrag(new[]{item},Model);
            HoverDrop(true);
            CheckHover(Folded&&DropDelayIdle,"a frame cannot be its own drop preview");
            Desk.Dragging=move;Desk.Data.Hover=false;HoverDrop(true);
            CheckHover(Folded&&DropDelayIdle,"disabled hover keeps drag targets folded");
            Desk.Data.Hover=true;HoverDrop(true);
            CheckHover(!DropDelayIdle&&Folded&&dropDelay.Interval.TotalMilliseconds>=120&&
                dropDelay.Interval.TotalMilliseconds<=250,"drag hover uses a short independent delay");
            HoverDrop(false);
            CheckHover(DropDelayIdle&&Folded,"leaving before the delay cancels the preview");
            HoverDrop(true);move.Cancel();HoverCheck.Pump(235);
            CheckHover(DropDelayIdle&&Folded,"cancelled sessions cannot open a target on timeout");
            Desk.Dragging=new IconDrag(new[]{item},source);
            HoverDrop(true);
            Desk.Dragging=new IconDrag(new[]{item},source);
            HoverCheck.Pump(235);
            CheckHover(DropDelayIdle&&Folded,"a new session cannot inherit the previous hover delay");

            var payload=Desk.Dragging.Payload();
            RouteHover(DragDrop.DragEnterEvent,payload);
            CheckHover(!DropDelayIdle&&dropHighlight,"routed drag-enter arms a folded target and highlights its title");
            // Simulate a sustained WPF DragOver stream faster than the delay.
            for(int i=0;i<12&&Folded;i++){HoverCheck.Pump(28);RouteHover(DragDrop.DragOverEvent,payload);}
            CheckHover(transient&&dropPreview&&DropDelayIdle&&dropHighlight&&hoverPaused&&Model.Fold,
                "repeated drag-over notifications do not postpone expansion or lose target feedback");
            SettleHover();
            CheckHover(hoverAbove==bottom&&Math.Abs(HeaderY()-anchor)<1.5&&viewer.IsVisible&&BodyAlpha()>1,
                "drag preview keeps the title fixed and highlights the clear target");
            var targetTile=tiles.Children[0];
            RouteHover(DragDrop.DragOverEvent,payload);RouteHover(DragDrop.DragOverEvent,payload);
            CheckHover(tiles.Children[0]==targetTile&&DropDelayIdle,"an expanded target remains stable on repeated drag over");
            RouteHover(DragDrop.DragLeaveEvent,payload);
            if(hoverClosing){
                RouteHover(DragDrop.DragEnterEvent,payload);
                CheckHover(!hoverClosing&&transient&&tiles.Children[0]==targetTile,
                    "re-entry reverses a closing drag preview without replacing the tiles");
                RouteHover(DragDrop.DragLeaveEvent,payload);
            }
            SettleHover();
            CheckHover(Folded&&!dropPreview&&DropDelayIdle&&hoverPaused&&Desk.Busy&&Math.Abs(HeaderY()-anchor)<1.5,
                "leaving a drag preview folds only its target while the drag continues");
            RouteHover(DragDrop.DragEnterEvent,payload);HoverCheck.Pump(235);
            CheckHover(dropPreview&&transient,"the same target can preview again within one drag");
            origin.HoverDrop(false);
            CheckHover(origin.transient&&origin.hoverPaused&&origin.tiles.Children[0]==tile&&!origin.closing.IsEnabled,
                "the original hover-expanded source is never rebuilt during the drag");
            RouteHover(DragDrop.DropEvent,payload);
            CheckHover(!dropHighlight&&DropDelayIdle&&(hoverClosing||Folded)&&Desk.Dragging.Finish(DragDropEffects.None,null)==null,
                "dropping closes the preview immediately and cancellation discards any command");
            Desk.Dragging=null;Desk.Busy=false;DragSurface(false);origin.DragSurface(false);
            CheckHover(origin.transient&&origin.tiles.Children[0]==tile&&!origin.hoverPaused&&origin.closing.IsEnabled,
                "source resumes normal exit timing after drag cleanup");
            SettleHover();
            CheckHover(Folded&&!dropPreview&&!hoverPaused&&DropDelayIdle&&!delay.IsEnabled&&!closing.IsEnabled&&
                Model.Fold&&Model.H==h&&Model.W==w&&Model.Y==y&&Model.X==x&&Math.Abs(HeaderY()-anchor)<1.5,
                "ending a drag while open restores bounds, fold and idle timers");
            Desk.Dragging=new IconDrag(new[]{item},source);Desk.Busy=true;
            DragSurface(true);HoverDrop(true);
            Desk.Dragging=null;Desk.Busy=false;DragSurface(false);
            CheckHover(Folded&&DropDelayIdle&&!hoverPaused,"ending a drag before expansion clears the pending delay");

            bool managed=Desk.Data.Managed;
            var loose=System.IO.Path.Combine(Desk.Dirs[0],"左侧图标.txt");
            Desk.Data.Managed=true;Desk.Data.Loose.Add(loose);
            try{
                Desk.Dragging=new IconDrag(new[]{loose},null);Desk.Busy=true;DragSurface(true);
                RouteHover(DragDrop.DragEnterEvent,Desk.Dragging.Payload());
                HoverCheck.Pump(235);
                CheckHover(dropPreview&&transient&&Model.Fold,"left-column icons can preview a folded frame");
                Desk.Dragging=null;Desk.Busy=false;DragSurface(false);SettleHover();
                CheckHover(Folded&&DropDelayIdle&&!hoverPaused,"ending a drag without a leave event clears the preview");
            }finally{Desk.Data.Loose.Remove(loose);Desk.Data.Managed=managed;}
        }finally{
            Desk.Busy=false;Desk.Dragging=null;Desk.Data.Hover=true;
            DragSurface(false);origin.DragSurface(false);
            origin.Close();Desk.Data.Boxes.Remove(source);
            Model.ClearPanel=Model.Borderless=-1;
        }
    }
    internal void ResizeChecks(bool bottom){
        var area=Forms.Screen.PrimaryScreen.WorkingArea;
        Model.X=area.Left+Desk.PX(20);
        Model.Y=bottom?area.Bottom-Desk.PX(44):area.Top+Desk.PX(20);
        Model.H=Desk.PX(254);Model.W=Desk.PX(287);
        int x=Model.X,y=Model.Y;
        Model.ClearPanel=1;Model.Borderless=1;
        bool lightweight=Desk.Data.Lightweight;
        foreach(bool global in new[]{false,true}){
            Model.Locked=!global;Desk.Data.Locked=global;
            Model.Fold=bottom;transient=bottom;Build();
            int w=Model.W,h=Model.H;
            int history=Desk.HoverHistory;
            CheckHover(Locked&&grip.Visibility==Visibility.Collapsed&&!grip.IsHitTestVisible,
                "local or global lock removes the clear borderless resize corner");
            left0=Desk.Dip(x);top0=Desk.Dip(y)-(bottom?Height-FoldHeight:0);
            width0=Width;height0=Height;initial=new Point(50,60);
            int dw=Desk.PX(23),dh=-Desk.PX(21);
            var target=new System.Drawing.Point(50+dw,60+dh);
            moved=false;resizing=true;
            TrackPoint(target);RequestSize(width0+23,height0-21);ApplySize();SaveBounds();
            CheckHover(Model.X==x&&Model.Y==y&&Model.W==w&&Model.H==h&&Model.Fold==bottom&&
                Width==width0&&Height==height0&&!resizing&&(resizeTimer==null||!resizeTimer.IsEnabled)&&Desk.HoverHistory==history,
                "locked movement and final size flush preserve dimensions and history");
            moved=false;resizing=false;var pos=new Point(Left,Top);
            TrackPoint(target);SaveBounds();
            CheckHover(Left==pos.X&&Top==pos.Y&&Model.X==x&&Model.Y==y&&Desk.HoverHistory==history,
                "locked title drag preserves position and does not create undo");
            Desk.Data.Locked=Model.Locked=false;Build();moved=false;
            CheckHover(grip.Visibility==Visibility.Visible&&grip.IsHitTestVisible&&grip.Width>=22&&grip.Height>=22&&
                grip.Background!=null&&grip.Opacity>0,"unlock restores the visible corner on a clear borderless frame");
            Desk.Data.Lightweight=global;
            tracking=resizing=Desk.Busy=true;Cursor=Cursors.SizeNWSE;ForceCursor=true;
            TrackPoint(target);
            CheckHover(global?resizeTimer!=null&&resizeTimer.IsEnabled:Width!=width0,
                "unlocked resize previews immediately or queues a render tick");
            Model.Locked=!global;Desk.Data.Locked=global;Build();ApplySize();
            CheckHover(!tracking&&!Desk.Busy&&!resizing&&!ForceCursor&&Cursor!=Cursors.SizeNWSE&&
                (resizeTimer==null||!resizeTimer.IsEnabled)&&Width==width0&&Height==height0&&
                Model.W==w&&Model.H==h&&Model.X==x&&Model.Y==y&&Desk.HoverHistory==history,
                "locking mid-resize cancels capture, pending work and unsaved preview");
            Desk.Data.Locked=Model.Locked=false;Build();moved=false;resizing=true;
            TrackPoint(target);SaveBounds();
            CheckHover(Model.X==x&&Model.Y==y&&Model.Fold==bottom&&
                Model.W==Desk.PX(width0)+dw&&Model.H==Desk.PX(height0)+dh&&Desk.HoverHistory==history+1&&
                !resizing&&(resizeTimer==null||!resizeTimer.IsEnabled),
                "unlocked corner drag persists both dimensions once and keeps the title anchor and fold state");
            moved=false;
        }
        Desk.Data.Lightweight=lightweight;
    }
    internal void HoverMoveChecks(bool bottom){
        // Detached, never shown. Feed coordinates directly into the same
        // save path used on mouse release, without moving an actual window.
        int h=Model.H,w=Model.W;
        transient=true;Build();
        foreach(bool pin in new[]{false,true}){
            if(pin)Toggle();
            int x=Model.X+Desk.PX(9),y=Model.Y+Desk.PX(bottom?-7:7);
            width0=Width;height0=Height;
            Left=Desk.Dip(x);Top=Desk.Dip(y)-(hoverAbove?Height-FoldHeight:0);
            SaveBounds();
            CheckHover(hoverAbove==bottom&&Model.X==x&&Model.Y==y&&Model.H==h&&Model.W==w&&Model.Fold!=pin,
                pin?"pinned drag stores the title position":"temporary drag preserves stored size and saves only the title position");
        }
        Toggle();
    }
}
