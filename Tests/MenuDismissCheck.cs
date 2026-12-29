using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

internal static class MenuDismissCheck {
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        Desk.Home=Path.Combine(Path.GetTempPath(),"Vesperfold.MenuCheck."+Guid.NewGuid().ToString("N"));
        Desk.Dirs=new[]{Path.Combine(Desk.Home,"Desk"),Path.Combine(Desk.Home,"Common")};
        Desk.Scale=1;
        Desk.Data=new Layout{Hover=true,ClearPanel=true,Borderless=true};
        var box=new Box{Name="菜单测试",Fold=true};
        Desk.Data.Boxes.Add(box);
        Desk.Data.Boxes.Add(new Box{Name="第二个整理框"});
        Desk.Normalize();
        try{MenuDismiss.Verify(box);return 0;}
        catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}
internal static partial class Desk {
    internal static void SetMenuLockForTest(bool value){lockedSession=value;}
}
internal sealed partial class Frame {
    internal bool MenuPausedHover {get{return hoverPaused;}}
    internal void VerifyFileMenus(Action<bool,string> check){
        foreach(var kind in new[]{"","map","recent","freq"}){
            Model.Kind=kind;
            Model.Source=kind=="map"?Desk.Dirs[0]:"";
            var actions=MenuFor(null).Items.OfType<MenuItem>().SingleOrDefault(m=>m.Header as string=="新建与粘贴");
            if(Model.Regular||Model.Map){
                check(actions!=null&&actions.IsEnabled&&actions.Items.OfType<MenuItem>().Select(m=>m.Header as string)
                    .SequenceEqual(new[]{"新建文件夹","新建文本文档","粘贴…","粘贴为快捷方式…"}),
                    "file menu at destination "+(Model.Map?"mapped folder":"regular frame"));
                check(actions.Items.OfType<MenuItem>().Select(m=>m.InputGestureText)
                    .SequenceEqual(new[]{"Ctrl+Shift+N","Ctrl+Shift+T","Ctrl+V","Ctrl+Shift+V"}),
                    "file menu exposes keyboard shortcuts next to actions");
                if(Model.Map){
                    Model.Error="目录不可用";
                    check(!MenuFor(null).Items.OfType<MenuItem>().Single(m=>m.Header as string=="新建与粘贴").IsEnabled,
                        "unavailable mapping disables write commands");
                    Model.Error="";
                }
            }else check(actions==null,"read-only activity menu has no write destination "+kind);
        }
        Model.Kind="";Model.Source="";Model.Fold=false;
        Model.Items.AddRange(new[]{Path.Combine(Desk.Dirs[0],"first.txt"),Path.Combine(Desk.Dirs[0],"second.txt")});
        foreach(bool list in new[]{false,true}){
            Model.List=list;Build();UpdateLayout();
            var file=Model.Items[1];
            var tile=tiles.Children.OfType<Border>().Single(t=>Desk.Eq(t.Tag as string,file));
            var at=MenuAnchor(file);
            var area=new Rect(tile.TranslatePoint(new Point(),this),tile.RenderSize);
            check(area.Contains(at)&&at!=MenuAnchor(Model.Items[0]),"keyboard anchor belongs to the selected "+(list?"row":"icon"));
            var keyboard=PositionedMenu(file,at);
            check(keyboard.Placement==PlacementMode.RelativePoint&&keyboard.HorizontalOffset==at.X&&keyboard.VerticalOffset==at.Y&&
                PositionedMenu(file,null).Placement==PlacementMode.MousePoint,"fallback keeps keyboard placement separate from right-click");
        }
    }
}
internal sealed partial class DesktopActions {
    // No dispatcher pump or OS input while registered. Native windows are used
    // only to verify ownership. Pending callbacks below use fixed test points.
    internal static IntPtr RegisteredMouse(){
        uint count=16;
        var devices=new RawDevice[count];
        uint n=GetRegisteredRawInputDevices(devices,ref count,DeviceSize);
        if(n==UInt32.MaxValue)throw new InvalidOperationException("raw device query failed");
        for(int i=0;i<n;i++)if(devices[i].Page==1&&devices[i].Usage==2){
            if(devices[i].Flags!=RIDEV_INPUTSINK||devices[i].Target==IntPtr.Zero)
                throw new InvalidOperationException("unexpected input flags");
            return devices[i].Target;
        }
        return IntPtr.Zero;
    }
    internal static void VerifyMenuRouting(Action<bool,string> check){
        int calls=0,x=0,y=0;
        Action<int,int> press=(a,b)=>{calls++;x=a;y=b;};
        Action reject=delegate{throw new InvalidOperationException("unexpected desktop or hotkey action");};
        const uint xy=0xfffdfffe; // (-2, -3) on a secondary display
        check(RegisteredMouse()==IntPtr.Zero,"no idle mouse receiver before opening a menu");
        var actions=new DesktopActions(reject,reject);
        try{
            check(actions.SetMenuReceiver(press)&&!actions.DoubleClickActive,"menu alone does not enable double click");
            var hwnd=RegisteredMouse();
            check(hwnd!=IntPtr.Zero&&actions.mouse.Handle==hwnd&&actions.receiver==null,"temporary mouse receiver separate from hotkeys");
            int time=unchecked(actions.routeChangedAt+10);
            foreach(int flags in new[]{0,2,8,32,128,512,0x400,0x800})
                check(actions.MenuPress(flags,time,xy)==null,"no menu dispatch for move, release or wheel "+flags);
            foreach(int flags in new[]{1,4,16,64,256,3,0x401}){
                int before=calls;
                var click=actions.MenuPress(flags,time,xy);
                check(click!=null&&before==calls,"defer press flags "+flags);
                click();
                check(calls==before+1&&x== -2&&y== -3,"correct signed menu point for flags "+flags);
            }
            var queued=actions.MenuPress(1,time,xy);int previous=calls;
            check(actions.SetMenuReceiver(press)&&RegisteredMouse()==hwnd,"replacing a menu shares the registration");
            queued();
            check(calls==previous&&actions.MenuPress(1,actions.routeChangedAt,xy)==null,
                "stale dispatcher callback and old WM_INPUT cannot close the next menu");
            check(actions.EnableDoubleClick(true)&&actions.DoubleClickActive&&RegisteredMouse()==hwnd,
                "turn on gesture during menu without another HWND");
            queued=actions.MenuPress(1,unchecked(actions.routeChangedAt+10),xy);
            check(actions.SetMenuReceiver(null)&&RegisteredMouse()==hwnd&&actions.DoubleClickActive,
                "closing menu preserves enabled gesture on same receiver");
            queued();
            check(calls==previous&&actions.BeforeRouteChange(actions.routeChangedAt)&&
                !actions.BeforeRouteChange(unchecked(actions.routeChangedAt+10)),
                "closing click does not prime a desktop gesture");
            actions.gesture.Press(new Point(1,1),1,500,3,3);
            check(actions.SetMenuReceiver(press)&&!actions.gesture.Pending,"opening invalidates an incomplete gesture");
            check(actions.EnableDoubleClick(false)&&!actions.DoubleClickActive&&RegisteredMouse()==hwnd,
                "turning gesture off retains only the active menu");
            check(actions.SetMenuReceiver(null)&&RegisteredMouse()==IntPtr.Zero,"closing last consumer releases mouse receiver");
            check(actions.SetMenuReceiver(press)&&actions.EnableDoubleClick(true),"dispose case has both consumers");
            queued=actions.MenuPress(1,unchecked(actions.routeChangedAt+10),xy);
            actions.Dispose();queued();
            check(calls==previous&&RegisteredMouse()==IntPtr.Zero&&!actions.DoubleClickActive&&!actions.SetMenuReceiver(press),
                "dispose cancels both consumers and queued menu actions");
        }finally{actions.Dispose();}
    }
}
internal sealed partial class MenuDismiss {
    static int count;
    static void Check(bool ok,string label){
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);count++;
    }
    // WPF positions a real Popup on a monitor even when its owner is offscreen.
    // Use hidden native surfaces with distinct real HWNDs, never Popup.IsOpen.
    static HwndSource Surface(Visual content){
        var options=new HwndSourceParameters("Vesperfold.menu.test",260,520){
            PositionX=-16000,PositionY=-16000,WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080
        };
        var result=new HwndSource(options);
        result.RootVisual=content;
        return result;
    }
    bool Done {get{return active==null&&!timer.IsEnabled&&!Desk.Busy&&(!(owner is Frame)||!((Frame)owner).MenuPausedHover)&&!menu.IsOpen;}}
    static void ProbeSharedReceiver(Frame frame,ContextMenu menu){
        var actions=new DesktopActions(delegate{},delegate{});
        Desk.Actions=actions;
        try{
            var session=new MenuDismiss(frame,menu);
            session.Begin(0);
            Check(session.source==actions&&session.timer.Interval.TotalMilliseconds==80&&
                DesktopActions.RegisteredMouse()!=IntPtr.Zero&&!actions.DoubleClickActive,"normal menu uses event-driven mouse input");
            session.Close();
            Check(session.Done&&session.source==null&&DesktopActions.RegisteredMouse()==IntPtr.Zero,"no registration or timer after dismissing menu");
            using(var other=new DesktopActions(delegate{},delegate{})){
                Check(other.EnableDoubleClick(true),"isolated conflicting registration");
                var hwnd=DesktopActions.RegisteredMouse();
                var fallback=new MenuDismiss(frame,menu);
                fallback.Begin(0);
                Check(fallback.source==null&&fallback.timer.Interval.TotalMilliseconds==15&&DesktopActions.RegisteredMouse()==hwnd,
                    "temporary polling only when another consumer owns the registration");
                fallback.Close();
                Check(fallback.Done&&DesktopActions.RegisteredMouse()==hwnd,"fallback cleanup leaves other mouse registration intact");
            }
        }finally{actions.Dispose();Desk.Actions=null;}
    }
    static void Probe(Frame frame,ContextMenu menu,IntPtr primary){
        var test=new MenuDismiss(frame,menu);
        test.Begin(2);
        Check(menu.PlacementTarget==frame&&!menu.StaysOpen&&Desk.Busy&&frame.MenuPausedHover&&test.timer.IsEnabled,
            "watch only during menu lifetime and pause hover");
        Check(!test.NewPress(2)&&!test.NewPress(0)&&!test.NewPress(0),"opening button held or released is not another click");
        Check(test.NewPress(1),"first left press recognized");
        test.Press(primary);
        Check(active==test&&!test.NewPress(1)&&!test.NewPress(0),"inside press and release preserve the menu");
        Check(test.NewPress(1),"next click recognized without a timeout");
        var outside=new MouseButtonEventArgs(Mouse.PrimaryDevice,120,MouseButton.Left);
        test.Press(IntPtr.Zero,outside);
        Check(DismissedBy(outside)&&!DismissedBy(new MouseButtonEventArgs(Mouse.PrimaryDevice,120,MouseButton.Left)),
            "only the closing WPF event is excluded from double clicks");
        Check(test.Done,"first outside press closes and releases busy and hover");
        var later=new MenuDismiss(frame,menu);
        later.Begin(1);
        test.MenuClosed(null,null);
        Check(Desk.Busy&&active==later&&later.timer.IsEnabled,"late close cannot reset a later session");
        Check(later.NewPress(3),"another button while left held is a new press");
        later.Press(frame.Hwnd);
        Check(later.Done,"owner frame is outside the popup");
        foreach(int button in new[]{1,2,4,8,16}){
            var session=new MenuDismiss(frame,menu);
            session.Begin(button);
            Check(!session.NewPress(button)&&!session.NewPress(0)&&session.NewPress(button),"release and repress button "+button);
            session.Press(frame.Hwnd);
            Check(session.Done,"release all menu state for button "+button);
        }
        var escape=new MenuDismiss(frame,menu);
        escape.Begin(Escape);
        Check(!escape.NewPress(Escape)&&!escape.NewPress(0)&&active==escape,"held Escape on open does not cancel");
        escape.NewPress(Escape);
        Check(escape.Done,"fresh Escape closes the menu");
        var fast=new MenuDismiss(frame,menu);
        fast.Begin(Sample(1,1));
        Check(!fast.NewPress(0)&&fast.NewPress(Sample(1,1)),"quick tap between samples, ignoring stale press before opening");
        fast.Press(primary);
        Check(fast.NewPress(Sample(1,short.MinValue))&&!fast.NewPress(Sample(1,-32767)),
            "held press is detected once even if the recent bit is consumed");
        Check(!fast.NewPress(Sample(1,1)),"release after a held inside press does not dismiss");
        fast.NewPress(Sample(Escape,1));
        Check(fast.Done,"short Escape between samples");
        var normal=new MenuDismiss(frame,menu);
        normal.Begin(0);normal.MenuClosed(null,null);
        Check(normal.Done,"ordinary WPF close stops fallback");
        var stale=new MenuDismiss(frame,menu);
        stale.Begin(0);stale.Tick(null,null);
        Check(stale.Done,"already closed popup cannot strand busy");
        var locked=new MenuDismiss(frame,menu);
        locked.Begin(0);Desk.SetMenuLockForTest(true);locked.CheckOwner(null,null);
        Check(locked.Done,"locked session clears the menu");
        Desk.SetMenuLockForTest(false);
        var exiting=new MenuDismiss(frame,menu);
        exiting.Begin(0);Desk.Closing=true;exiting.CheckOwner(null,null);
        Check(exiting.Done,"shutdown clears the menu");Desk.Closing=false;
        var hidden=new MenuDismiss(frame,menu);
        hidden.Begin(0);frame.Hide();
        Check(hidden.Done,"hiding the owner releases the menu immediately");
    }
    internal static void Verify(Box box){
        DesktopActions.VerifyMenuRouting(Check);
        var frame=new Frame(box);frame.Build();frame.Show();frame.UpdateLayout();
        Check(frame.IsVisible&&!frame.IsActive&&frame.Left< -10000&&frame.Top< -10000,"inactive offscreen owner");
        var root=frame.MenuFor(null);
        var first=root.Items.OfType<MenuItem>().First(item=>item.Items.OfType<MenuItem>().Any(c=>c.HasItems));
        var second=first.Items.OfType<MenuItem>().First(item=>item.HasItems);
        var left=new Border();var right=new Border();
        using(var main=Surface(root))
        using(var child=Surface(left))
        using(var nested=Surface(right)){
            root.Measure(new Size(270,550));root.Arrange(new Rect(root.DesiredSize));root.UpdateLayout();
            Check(first.Template.FindName("PART_Popup",first) is Popup&&!root.IsOpen&&Flyout(first)==null,
                "actual menu template has a closed flyout");
            Func<MenuItem,Visual> open=item=>item==first?left:item==second?right:null;
            Check(Contains(root,root,main.Handle,open),"root HWND retained");
            Check(Contains(root,root,child.Handle,open),"submenu HWND retained");
            Check(Contains(root,root,nested.Handle,open),"nested submenu HWND retained");
            Check(!Contains(root,root,nested.Handle,Flyout),"closed submenu HWND rejected");
            Check(!Contains(root,root,frame.Hwnd,open),"owner or unrelated HWND closes all flyouts");
            ProbeSharedReceiver(frame,root);
            Probe(frame,root,main.Handle);
        }
        frame.Show();
        frame.VerifyFileMenus(Check);
        frame.Close();
        var meter=new MeterWindow(true);
        try{
            meter.Apply(new MonitorOptions{Enabled=true,Fold=true});
            var panel=new MenuDismiss(meter,meter.Menu());
            panel.Begin(0);
            Check(Desk.Busy&&active==panel&&panel.menu.PlacementTarget==meter,"monitor uses the same outside-click lifetime");
            panel.Press(IntPtr.Zero);
            Check(panel.Done,"outside click dismisses monitor menu and releases the watcher");
        }finally{meter.Close();}
        Check(Desk.Actions==null&&active==null&&!Desk.Busy&&DesktopActions.RegisteredMouse()==IntPtr.Zero,
            "no Raw Input registration or active menu");
        Console.WriteLine("COMPLETE "+count);
    }
}
