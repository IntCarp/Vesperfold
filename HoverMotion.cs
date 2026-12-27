using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal sealed partial class Frame {
    const double FoldHeight=36;
    bool hoverAbove,hoverPinned,hoverClosing,hoverDisposed,hoverPaused;
    RectangleGeometry hoverClip;
    DispatcherTimer dropDelay;
    IconDrag dropSession;
    bool dropPreview;

    void SetupHover(){
        delay.Interval=TimeSpan.FromMilliseconds(82);
        closing.Interval=TimeSpan.FromMilliseconds(192);
        delay.Tick+=delegate{HoverElapsed(IsMouseOver);};
        closing.Tick+=delegate{LeaveElapsed(HoverContainsPointer());};
        MouseEnter+=delegate{EnterHover();Fade(grip,.9);};
        MouseLeave+=delegate{LeaveHover();Fade(grip,.48);};
        PreviewMouseDown+=delegate{HoldPreview();};
        PreviewMouseUp+=delegate{CheckAfterInput();};
        LostMouseCapture+=delegate{CheckAfterInput();};
        IsVisibleChanged+=delegate{if(!IsVisible)CancelHover();};
        StateChanged+=delegate{if(WindowState==WindowState.Minimized)CancelHover();};
        Closing+=delegate{hoverDisposed=true;StopHoverTimers();ClearReveal();};
    }
    bool CanPreview {
        get{return !Loose&&!hoverDisposed&&Model.Fold&&Desk.Data.Hover&&Desk.LiveSourcesAllowed&&
            IsVisible&&WindowState!=WindowState.Minimized;}
    }
    bool HoverBusy {
        get{return Desk.Busy||tracking||hoverPaused||dropHighlight||HeaderPending||IsMouseCaptureWithin||
            ComponentDispatcher.IsThreadModal||(!Desk.Testing&&(Mouse.LeftButton==MouseButtonState.Pressed||
            Mouse.RightButton==MouseButtonState.Pressed||Mouse.MiddleButton==MouseButtonState.Pressed));}
    }
    // The ordinary hover timers remain paused throughout an icon drag. Only
    // the receiving frame can arm this one-shot delay, never the drag source.
    bool CanHoverDrop(IconDrag session){
        return session!=null&&session==Desk.Dragging&&Desk.Busy&&dragSurface&&hoverPaused&&
            (Folded||dropPreview)&&CanPreview&&!HeaderPending&&!tracking&&!session.From(Model)&&session.Alive;
    }
    void DisarmDrop(){
        if(dropDelay!=null)dropDelay.Stop();
        dropSession=null;
    }
    internal void HoverDrop(bool over){
        var session=Desk.Dragging;
        if(!over||!CanHoverDrop(session)){
            DisarmDrop();
            if(dropPreview&&transient&&!hoverClosing)RevealHover(false);
            return;
        }
        if(transient){
            if(dropPreview&&hoverClosing)RevealHover(true);
            return;
        }
        if(dropSession==session)return;
        DisarmDrop();
        if(dropDelay==null){
            dropDelay=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(180)};
            dropDelay.Tick+=delegate{
                var request=dropSession;
                DisarmDrop();
                if(!Folded||!CanHoverDrop(request)||!Desk.Data.Boxes.Contains(Model))return;
                bool highlight=dropHighlight;
                dropPreview=transient=true;
                Build();
                // Building the expanded header also resets its target state.
                if(highlight)DropFeedback(true);
                RevealHover(true);
            };
        }
        dropSession=session;dropDelay.Start();
    }
    void StopHoverTimers(){delay.Stop();closing.Stop();DisarmDrop();}
    internal void PauseHover(){hoverPaused=true;HoldPreview();}
    internal void ResumeHover(){HoverDrop(false);hoverPaused=false;CheckAfterInput();}
    void HoldPreview(){
        StopHoverTimers();
        // A drag or menu may start during the closing animation. Keep the same
        // tiles and mouse capture intact until the operation has finished.
        if(hoverClosing&&transient&&!dropPreview)RevealHover(true);
    }
    void CheckAfterInput(){
        if(!transient||hoverDisposed||hoverPaused||dropPreview)return;
        if(!IsMouseOver)closing.Start();
    }
    void CancelHover(){
        StopHoverTimers();ClearReveal();dropPreview=false;
        if(!transient)return;
        transient=false;
        if(!hoverDisposed)Build();
    }
    void EnterHover(){
        closing.Stop();
        if(dropPreview)return;
        if(transient){
            if(hoverClosing)RevealHover(true);
        }else if(Folded&&CanPreview&&!HoverBusy)delay.Start();
    }
    void LeaveHover(){
        delay.Stop();
        if(transient&&!hoverClosing&&!hoverPaused)closing.Start();
    }
    void HoverElapsed(bool inside){
        delay.Stop();
        if(!inside||!Folded||!CanPreview||HoverBusy)return;
        transient=true;
        Build();
        RevealHover(true);
    }
    bool InBody(Point p){
        return !Folded&&(Loose||(hoverAbove?p.Y<ActualHeight-Bar:p.Y>=Bar));
    }
    bool OverTransparentBody(Point p){
        return ClearPanel&&InBody(p)&&p.X>=3&&p.X<ActualWidth-3&&p.Y>=3&&p.Y<ActualHeight-3;
    }
    bool HoverContainsPointer(){
        if(IsMouseOver)return true;
        if(Desk.Testing||!transient||!IsVisible||!ClearPanel||PresentationSource.FromVisual(this)==null)return false;
        var pos=Forms.Cursor.Position;
        return OverTransparentBody(PointFromScreen(new Point(pos.X,pos.Y)));
    }
    void LeaveElapsed(bool inside){
        if(!transient||hoverPaused){closing.Stop();return;}
        if(!CanPreview){CancelHover();return;}
        // Alpha-zero pixels pass input to the wallpaper, so MouseLeave alone
        // is insufficient. Recheck only while the pointer is in such a gap.
        if(inside){if(IsMouseOver)closing.Stop();return;}
        if(HoverBusy)return;
        closing.Stop();RevealHover(false);
    }
    void ClearReveal(){
        if(hoverClip==null)return;
        var clip=hoverClip;
        hoverClip=null;hoverClosing=false;
        root.Clip=null;
        clip.BeginAnimation(RectangleGeometry.RectProperty,null);
    }
    Rect RevealBounds(bool full){
        double h=full?Height:Math.Min(FoldHeight,Height);
        return new Rect(0,hoverAbove?Height-h:0,Width,h);
    }
    void RevealHover(bool opening){
        // Only the clip animates. Layout, icon requests, and native window
        // positioning happen once, never on each animation frame.
        Rect from=hoverClip==null?RevealBounds(!opening):hoverClip.Rect;
        Rect to=RevealBounds(opening);
        ClearReveal();
        if(!SystemParameters.ClientAreaAnimation||Math.Abs(from.Height-to.Height)<.5){
            if(!opening)CancelHover();
            return;
        }
        var clip=new RectangleGeometry(from);
        hoverClip=clip;hoverClosing=!opening;root.Clip=clip;
        double fraction=Math.Abs(from.Height-to.Height)/Math.Max(1,Height-FoldHeight);
        var animation=new RectAnimation(from,to,TimeSpan.FromMilliseconds(Math.Max(42,(opening?126:104)*fraction))){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
        animation.Completed+=delegate{
            if(hoverClip!=clip)return;
            if(!opening&&!dropPreview&&CanPreview&&(HoverBusy||HoverContainsPointer())){
                RevealHover(true);CheckAfterInput();return;
            }
            ClearReveal();
            if(!opening)CancelHover();
        };
        clip.BeginAnimation(RectangleGeometry.RectProperty,animation);
    }

    void PrepareHoverToggle(){
        StopHoverTimers();ClearReveal();
        hoverPinned=transient&&Model.Fold;
    }
    void PrepareHoverBuild(){
        if(transient&&!Model.Fold){hoverPinned=true;transient=false;}
        if(!Desk.Data.Hover||!Desk.LiveSourcesAllowed)transient=false;
        if(!transient){
            StopHoverTimers();ClearReveal();dropPreview=false;
            if(Model.Fold)hoverPinned=false;
        }
        if(!hoverAbove)return;
        // LayoutItems will assign the normal viewer and scrollbar margins.
        header.VerticalAlignment=divider.VerticalAlignment=indexMark.VerticalAlignment=VerticalAlignment.Top;
        pager.Margin=new Thickness(0,0,0,8);grip.Margin=new Thickness(0);
        hoverAbove=false;
    }
    void FitHover(){
        if(!transient&&!hoverPinned)return;
        var screen=Forms.Screen.FromPoint(new System.Drawing.Point(Model.X+Model.W/2,Model.Y+27)).WorkingArea;
        double first=Desk.Dip(screen.Top),last=Desk.Dip(screen.Bottom);
        double anchorY=Math.Max(first,Math.Min(last-FoldHeight,Desk.Dip(Model.Y)));
        double below=last-anchorY,above=anchorY+FoldHeight-first;
        // If neither side fits the entire panel, prefer the roomier side.
        // The content can scroll. Never move the title out from under the mouse.
        hoverAbove=Height>below+.01&&above>below;
        Height=Math.Min(Height,hoverAbove?above:below);
        Top=hoverAbove?anchorY+FoldHeight-Height:anchorY;
    }
    void LayoutHover(){
        if(!transient&&!hoverPinned)return;
        header.Margin=new Thickness(10,3,10,1);header.Height=32;
        if(dropPreview)grip.Visibility=Visibility.Collapsed;
        if(!hoverAbove)return;
        if(Desk.Testing)Top=-16000+FoldHeight-Height;
        header.VerticalAlignment=divider.VerticalAlignment=indexMark.VerticalAlignment=VerticalAlignment.Bottom;
        divider.Margin=new Thickness(14,0,14,FoldHeight-1);
        indexMark.Margin=new Thickness(4,0,0,11);
        var margin=viewer.Margin;
        viewer.Margin=new Thickness(margin.Left,8,margin.Right,margin.Bottom+FoldHeight);
        rail.Margin=new Thickness(0,10,4,margin.Bottom+FoldHeight+5);
        pager.Margin=new Thickness(0,0,0,FoldHeight+8);
        header.Margin=new Thickness(10,3,24,1);
        grip.Margin=new Thickness(0);
        var fill=plate.Background as LinearGradientBrush;
        if(fill!=null&&!fill.IsFrozen){fill.StartPoint=new Point(0,1);fill.EndPoint=new Point(0,0);}
    }
    bool SaveHoverBounds(bool sized=false){
        if(!transient&&!hoverPinned)return false;
        // Save a deliberate move relative to the title, not the temporary
        // preview's top edge. A clipped preview must not shrink the saved size.
        int x=Desk.PX(Left),y=Desk.PX(Top+(hoverAbove?Height-FoldHeight:0));
        var area=Forms.Screen.FromPoint(new System.Drawing.Point(x+Desk.PX(Width/2),y+Desk.PX(18))).WorkingArea;
        if(!sized){
            Model.X=Math.Max(area.Left,Math.Min(x,area.Right-Desk.PX(Width)));
            Model.Y=Math.Max(area.Top,Math.Min(y,area.Bottom-Desk.PX(FoldHeight)));
        }
        if(sized||!transient){
            if(Math.Abs(Width-width0)>.5)Model.W=Desk.PX(Width);
            if(Math.Abs(Height-height0)>.5)Model.H=Desk.PX(Height);
        }
        Build();Desk.Changed();CheckAfterInput();
        return true;
    }
}
