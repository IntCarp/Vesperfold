using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// A non-activating desktop frame cannot rely on retaining native mouse capture
// when an Explorer or wallpaper window owns the foreground.
internal sealed partial class MenuDismiss {
    static MenuDismiss active;
    static readonly WeakReference dismissingPress=new WeakReference(null);
    internal static bool DismissedBy(MouseButtonEventArgs e){
        return e!=null&&ReferenceEquals(dismissingPress.Target,e);
    }
    readonly Window owner;
    readonly ContextMenu menu;
    readonly InputManager input;
    readonly DispatcherTimer timer;
    DesktopActions source;
    const int Escape=32;
    int buttons;

    [StructLayout(LayoutKind.Sequential)]
    struct Pixel { public int X,Y; }
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern bool GetCursorPos(out Pixel point);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Pixel point);
    [DllImport("user32")] static extern uint GetMessagePos();

    MenuDismiss(Window owner,ContextMenu menu){
        this.owner=owner;this.menu=menu;
        input=InputManager.Current;
        timer=new DispatcherTimer(DispatcherPriority.Input);
        timer.Tick+=Tick;
        menu.PlacementTarget=owner;
        menu.StaysOpen=false;
    }
    public static void Show(Window owner,ContextMenu menu){
        if(active!=null)active.Close();
        if(Desk.Busy||!Desk.LiveSourcesAllowed||!owner.IsVisible)return;
        var session=new MenuDismiss(owner,menu);
        try{
            session.Begin();
            menu.IsOpen=true;
        }catch{session.Close();throw;}
        if(!menu.IsOpen)session.Finish();
    }
    void Begin(int? initial=null){
        active=this;
        Desk.Busy=true;
        var frame=owner as Frame;
        if(frame!=null)frame.PauseHover();
        owner.IsVisibleChanged+=VisibilityChanged;
        owner.StateChanged+=CheckOwner;
        owner.Closed+=Shutdown;
        owner.Dispatcher.ShutdownStarted+=Shutdown;
        menu.Closed+=MenuClosed;
        input.PreProcessInput+=Preview;
        if(Desk.Actions!=null&&Desk.Actions.SetMenuReceiver(PressAt))source=Desk.Actions;
        buttons=(initial??(source==null?ReadKeys():Sample(Escape,GetAsyncKeyState(27))))&255;
        // Raw Input handles even taps too short for polling. Only check owner
        // state and Escape periodically unless the mouse registration failed.
        timer.Interval=TimeSpan.FromMilliseconds(source!=null?80:15);
        timer.Start();
    }
    void Finish(){
        if(active!=this)return;
        active=null;
        timer.Stop();
        input.PreProcessInput-=Preview;
        if(source!=null){source.SetMenuReceiver(null);source=null;}
        menu.Closed-=MenuClosed;
        owner.Dispatcher.ShutdownStarted-=Shutdown;
        owner.Closed-=Shutdown;
        owner.StateChanged-=CheckOwner;
        owner.IsVisibleChanged-=VisibilityChanged;
        Desk.Busy=false;
        var frame=owner as Frame;
        if(frame!=null)frame.ResumeHover();
    }
    void Close(){
        if(active!=this)return;
        try{menu.IsOpen=false;}
        finally{Finish();}
    }
    void MenuClosed(object sender,RoutedEventArgs args){Finish();}
    void Shutdown(object sender,EventArgs args){Close();}
    void VisibilityChanged(object sender,DependencyPropertyChangedEventArgs args){CheckOwner(sender,null);}
    void CheckOwner(object sender,EventArgs args){
        if(!owner.IsVisible||owner.WindowState==WindowState.Minimized||!Desk.LiveSourcesAllowed)Close();
    }
    // Compare window identities, not a bounding box spanning every flyout.
    // Nested MenuItem popups have distinct HWNDs, including on another screen.
    static Visual Flyout(MenuItem item){
        if(!item.IsSubmenuOpen||item.Template==null)return null;
        var popup=item.Template.FindName("PART_Popup",item) as Popup;
        return popup!=null&&popup.IsOpen?popup.Child:null;
    }
    static bool Contains(ItemsControl level,Visual surface,IntPtr hit,Func<MenuItem,Visual> flyout){
        var source=PresentationSource.FromVisual(surface) as HwndSource;
        if(source!=null&&source.Handle==hit&&hit!=IntPtr.Zero)return true;
        foreach(var entry in level.Items){
            var item=entry as MenuItem;
            if(item==null||!item.HasItems)continue;
            var child=flyout(item);
            if(child!=null&&Contains(item,child,hit,flyout))return true;
        }
        return false;
    }
    void Press(IntPtr hit,MouseButtonEventArgs e=null){
        if(active!=this||Contains(menu,menu,hit,Flyout))return;
        if(e!=null)dismissingPress.Target=e;
        Close();
    }
    void PressAt(int x,int y){
        if(active==this)Press(WindowFromPoint(new Pixel{X=x,Y=y}));
    }
    // Close before a new in-process drag can acquire its own busy state.
    // Input continues to its original recipient, including menu commands.
    void Preview(object sender,PreProcessInputEventArgs args){
        var key=args.StagingItem.Input as KeyEventArgs;
        if(key!=null&&key.RoutedEvent==Keyboard.PreviewKeyDownEvent&&key.Key==Key.Escape&&!key.IsRepeat){
            Close();return;
        }
        var e=args.StagingItem.Input as MouseButtonEventArgs;
        if(e==null||e.RoutedEvent!=Mouse.PreviewMouseDownEvent)return;
        uint xy=GetMessagePos();
        Press(WindowFromPoint(new Pixel{X=unchecked((short)xy),Y=unchecked((short)(xy>>16))}),e);
        // Don't subsequently treat the same in-menu press as a desktop click
        // when the user drags a scroll thumb outside of the flyout.
        if(active==this&&source==null)buttons=ReadKeys()&255;
    }
    static int Sample(int bit,short state){
        // The low bit is only a best-effort hint for a tap between samples.
        // Another process may consume it, so normal presses use the high bit.
        return state<0?bit:(state&1)!=0?bit<<8:0;
    }
    static int ReadKeys(){
        // Only mouse buttons and Escape. Seed on open so an existing press
        // or the button that opened the menu is never an outside click.
        return Sample(1,GetAsyncKeyState(1))|Sample(2,GetAsyncKeyState(2))|
            Sample(4,GetAsyncKeyState(4))|Sample(8,GetAsyncKeyState(5))|Sample(16,GetAsyncKeyState(6))|
            Sample(Escape,GetAsyncKeyState(27));
    }
    bool NewPress(int current){
        int pressed=((current&255)|(current>>8))&~buttons;
        buttons=current&255;
        if((pressed&Escape)!=0){Close();return false;}
        return pressed!=0;
    }
    void Tick(object sender,EventArgs args){
        if(active!=this)return;
        if(!menu.IsOpen){Finish();return;}
        CheckOwner(sender,args);
        if(active!=this)return;
        if(source!=null){NewPress(Sample(Escape,GetAsyncKeyState(27)));return;}
        if(!NewPress(ReadKeys()))return;
        Pixel p;
        if(GetCursorPos(out p))Press(WindowFromPoint(p));
    }
}
