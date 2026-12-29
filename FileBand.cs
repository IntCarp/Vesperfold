using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pixels=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;

internal static partial class Desk {
    static Frame.FileBand fileBand;
    internal static bool FileBandActive {get{return fileBand!=null||Actions!=null&&Actions.SelectingBlank;}}
    internal static IntPtr FileBandHandle {
        get{return fileBand==null?IntPtr.Zero:fileBand.Handle;}
    }
    internal static void OrderFileBand(){NativeLayer.Arrange(LayerHandles());}
    static Frame BandOwner(Frame frame){
        if(Closing||Busy||!LiveSourcesAllowed||Dragging!=null||ComponentDispatcher.IsThreadModal)return null;
        if(frame==null)frame=IconFrames().FirstOrDefault();
        return frame!=null&&frame.BodyVisible&&frame.IsVisible&&frame.WindowState!=WindowState.Minimized?frame:null;
    }
    internal static void FocusBlankFiles(Frame frame,ModifierKeys mods){
        var target=BandOwner(frame);
        if(target!=null)target.FocusBlank(mods);
    }
    internal static void CancelFileBand(){
        var active=fileBand;
        fileBand=null;
        if(active!=null)active.End(false);
    }
    internal static void HideFileBand(Frame frame){
        if(Actions!=null)Actions.BlankFrameHidden(frame);
        if(fileBand!=null&&(fileBand.Target==frame||fileBand.Target.Model==null&&frame.Model==null))
            CancelFileBand();
    }
    internal static bool UpdateFileBand(Frame frame,Pixels pixels,ModifierKeys mods,bool final,Pixel? pointer=null){
        Frame target=BandOwner(frame);
        if(target==null||fileBand!=null&&(fileBand.Target!=target||!fileBand.Current)){
            CancelFileBand();return false;
        }
        if(fileBand==null)fileBand=new Frame.FileBand(target,mods);
        var active=fileBand;
        try{
            active.Update(pixels,final,pointer);
            if(active!=fileBand)return false;
            if(final){
                fileBand=null;
                active.End(true);
            }
            return true;
        }catch{
            if(active==fileBand)CancelFileBand();
            throw;
        }
    }
}

internal sealed partial class Frame {
    internal void FocusBlank(ModifierKeys mods){
        FocusFiles();
        Desk.SelectScope(this);
        if((mods&(ModifierKeys.Control|ModifierKeys.Shift))==0)ClearFiles();
    }

    // The desktop can span multiple windows. Cache visible desktop cells or
    // the current frame page, which can scroll while the mouse stays still.
    internal sealed class FileBand {
        struct Cell {public string Path;public Pixels Bounds;}
        readonly List<Cell> cells=new List<Cell>();
        sealed class View {
            internal Frame Window;
            internal int Epoch;
            internal double Scroll,Left,Top,Width,Height;
            internal bool Current {
                get{return Window.IsVisible&&!Window.Folded&&Window.iconEpoch==Epoch&&
                    Scroll==Window.viewer.VerticalOffset&&Window.Left==Left&&Window.Top==Top&&
                    Window.ActualWidth==Width&&Window.ActualHeight==Height;}
            }
        }
        readonly List<View> views=new List<View>();
        readonly HashSet<string> initial,paths;
        readonly string origin,cursor;
        readonly bool keyboard,ctrl,shift;
        readonly Pixels viewport;
        readonly View scrollingView;
        readonly double initialScroll;
        internal readonly Frame Target;
        Window outline;
        Pixels latest,outlineArea;
        Pixel pointer;
        int originY,left,right;
        DispatcherTimer scrollTimer;
        DispatcherOperation pending;
        int selection;
        bool ended;
        internal bool Current {
            get{
                if(ended||selection!=Target.selectionVersion||!Desk.BlankAvailable)return false;
                foreach(var view in views)if(!view.Current)return false;
                return true;
            }
        }
        internal IntPtr Handle{get{return outline==null?IntPtr.Zero:new WindowInteropHelper(outline).Handle;}}

        static Pixels Bounds(FrameworkElement element){
            Point start=element.PointToScreen(new Point());
            Point end=element.PointToScreen(new Point(element.ActualWidth,element.ActualHeight));
            return Pixels.FromLTRB((int)Math.Round(start.X),(int)Math.Round(start.Y),
                (int)Math.Round(end.X),(int)Math.Round(end.Y));
        }
        internal FileBand(Frame target,ModifierKeys mods){
            Target=target;
            selection=target.selectionVersion;
            origin=target.anchor;cursor=target.fileCursor;keyboard=target.showFocus;
            ctrl=(mods&ModifierKeys.Control)!=0;shift=(mods&ModifierKeys.Shift)!=0;
            initial=new HashSet<string>(target.Selection(),StringComparer.OrdinalIgnoreCase);
            paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var frame in target.FileViews()){
                if(!frame.viewer.IsVisible||frame.Folded)continue;
                var clip=Bounds(frame.viewer);
                var view=new View{Window=frame,Epoch=frame.iconEpoch,Scroll=frame.viewer.VerticalOffset,
                    Left=frame.Left,Top=frame.Top,Width=frame.ActualWidth,Height=frame.ActualHeight};
                views.Add(view);
                if(!frame.Loose){viewport=clip;scrollingView=view;initialScroll=view.Scroll;}
                foreach(var tile in frame.tiles.Children.OfType<Border>()){
                    string path=tile.Tag as string;
                    if(path==null||!tile.IsVisible)continue;
                    var rect=Bounds(tile);
                    if(frame.Loose)rect=Pixels.Intersect(clip,rect);
                    if(rect.Width>0&&rect.Height>0)cells.Add(new Cell{Path=path,Bounds=rect});
                }
            }
        }
        internal void Update(Pixels area,bool final,Pixel? cursorPosition){
            if(scrollingView!=null&&cursorPosition.HasValue){
                pointer=cursorPosition.Value;
                originY=pointer.Y==area.Top?area.Bottom-1:area.Top;
                left=Math.Max(viewport.Left,area.Left);right=Math.Min(viewport.Right,area.Right);
                PositionBand();
                TrackEdge(!final);
            }else{
                latest=outlineArea=Target.Loose?area:Pixels.Intersect(area,viewport);
                StopScroll();
            }
            RequestPaint(final);
        }
        // Cached cells and the original press stay in content coordinates.
        // The pointer and the visible rectangle move as the list scrolls.
        void PositionBand(){
            if(right<=left||viewport.Height<=0){latest=outlineArea=Pixels.Empty;return;}
            int delta=Desk.PX(scrollingView.Scroll-initialScroll);
            int start=Math.Max(viewport.Top,Math.Min(viewport.Bottom-1,originY));
            int end=Math.Max(viewport.Top,Math.Min(viewport.Bottom-1,pointer.Y))+delta;
            latest=Pixels.FromLTRB(left,Math.Min(start,end),right,Math.Max(start,end)+1);
            outlineArea=latest;
            outlineArea.Offset(0,-delta);
            outlineArea=Pixels.Intersect(viewport,outlineArea);
        }
        double EdgeDelta(){
            int edge=Math.Min(Desk.PX(24),viewport.Height/4);
            if(edge<=0||pointer.X<viewport.Left-edge||pointer.X>=viewport.Right+edge)return 0;
            int depth=pointer.Y<viewport.Top+edge?pointer.Y-viewport.Top-edge:
                Math.Max(0,pointer.Y-(viewport.Bottom-edge)+1);
            var view=Target.viewer;
            if(depth==0||view.ScrollableHeight<=0)return 0;
            double step=Math.Min(32,Target.Row*.7)*Math.Min(1,Math.Max(.2,Math.Abs(depth)/(double)edge));
            return depth<0?-Math.Min(view.VerticalOffset,step):Math.Min(view.ScrollableHeight-view.VerticalOffset,step);
        }
        internal bool Scrolling {get{return scrollTimer!=null&&scrollTimer.IsEnabled;}}
        void StopScroll(){if(Scrolling)scrollTimer.Stop();}
        void TrackEdge(bool held){
            if(!held||Math.Abs(EdgeDelta())<.01){StopScroll();return;}
            if(Scrolling)return;
            if(scrollTimer==null){
                scrollTimer=new DispatcherTimer(DispatcherPriority.Background);
                scrollTimer.Tick+=delegate{AdvanceScroll();};
            }
            // Briefly selecting the first/last row should not move the list.
            scrollTimer.Interval=TimeSpan.FromMilliseconds(150);
            scrollTimer.Start();
        }
        internal void AdvanceScroll(){
            if(!Scrolling)return;
            if(!Current||(!Desk.Testing&&!Target.IsMouseCaptured&&
                (Desk.Actions==null||!Desk.Actions.ScrollingBlank(Target)))){StopScroll();return;}
            var view=Target.viewer;
            double before=view.VerticalOffset,step=EdgeDelta();
            if(Math.Abs(step)<.01){StopScroll();return;}
            view.ScrollToVerticalOffset(before+step);
            view.UpdateLayout();
            if(ended)return;
            scrollingView.Scroll=view.VerticalOffset;
            if(!Current||Math.Abs(scrollingView.Scroll-before)<.01){StopScroll();return;}
            PositionBand();
            RequestPaint(false);
            if(Math.Abs(EdgeDelta())<.01)StopScroll();
            else scrollTimer.Interval=TimeSpan.FromMilliseconds(36);
        }
        void RequestPaint(bool final){
            if(final||Desk.Testing){Refresh(false);return;}
            if(pending==null)pending=Target.Dispatcher.BeginInvoke(DispatcherPriority.Render,
                new Action(delegate{pending=null;Refresh(true);}));
        }
        bool painted;
        readonly HashSet<string> shown=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Refresh(bool render){
            if(!Current)return;
            paths.Clear();
            if(ctrl||shift)paths.UnionWith(initial);
            if(latest.Width>0&&latest.Height>0){
                foreach(var cell in cells){
                    if(!latest.IntersectsWith(cell.Bounds))continue;
                    if(!paths.Add(cell.Path)&&ctrl&&!shift)paths.Remove(cell.Path);
                }
            }
            if(!painted||!shown.SetEquals(paths)){
                painted=true;
                shown.Clear();shown.UnionWith(paths);
                var first=Target.CommandOrder().FirstOrDefault(paths.Contains);
                Target.ApplyFiles(paths,first,shift&&origin!=null?origin:first,false);
                selection=Target.selectionVersion;
            }
            if(render&&!ended)Paint();
        }
        // Create one non-activating, click-through window only while dragging.
        // Keep it in the same desktop band as the icons, below normal apps.
        void Paint(){
            if(outlineArea.Width<1||outlineArea.Height<1){
                if(outline!=null)outline.Hide();
                return;
            }
            if(outline==null){
                outline=new Window{
                    WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
                    ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual,
                    ShowActivated=false,Focusable=false,ShowInTaskbar=false,IsHitTestVisible=false,
                    Content=new Border{BorderBrush=SystemColors.HighlightBrush,BorderThickness=new Thickness(Desk.Dip(1)),
                        Background=new SolidColorBrush(Color.FromArgb(49,SystemColors.HighlightColor.R,
                            SystemColors.HighlightColor.G,SystemColors.HighlightColor.B))}};
                outline.SourceInitialized+=delegate{
                    NativeLayer.Prepare(outline);
                    NativeLayer.ClickThrough(outline,true);
                };
            }
            outline.Left=Desk.Dip(outlineArea.Left);outline.Top=Desk.Dip(outlineArea.Top);
            outline.Width=Desk.Dip(outlineArea.Width);outline.Height=Desk.Dip(outlineArea.Height);
            if(!outline.IsVisible){outline.Show();Desk.OrderFileBand();}
        }
        internal void End(bool commit){
            if(ended)return;
            ended=true;
            StopScroll();
            if(pending!=null){pending.Abort();pending=null;}
            if(outline!=null){outline.Close();outline=null;}
            // A file watcher or an explicit user choice can rebuild the
            // selection before our last queued pointer message is delivered.
            if(selection!=Target.selectionVersion)return;
            if(!Target.IsVisible){if(painted)Target.ClearOwnSelection();return;}
            if(!commit){
                if(painted&&!Desk.Closing)Target.ApplyFiles(initial,cursor,origin,keyboard);
            }else Target.FocusFiles();
        }
    }

    // Hit-testable frame backgrounds and gaps use ordinary WPF capture.
    // Transparent pixels are handled by the existing desktop mouse receiver.
    void InstallFileBand(){
        Point start=new Point();
        bool held=false,dragged=false;
        ModifierKeys mods=ModifierKeys.None;
        Action release=delegate{
            held=false;
            if(IsMouseCaptured)ReleaseMouseCapture();
        };
        Action cancel=delegate{
            if(!held)return;
            release();
            if(dragged)Desk.CancelFileBand();
            CancelGesture();
        };
        Action<Point,bool> update=(at,final)=>{
            if(!dragged){
                if(Math.Abs(at.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&
                   Math.Abs(at.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                dragged=true;CancelGesture();
            }
            Point a=PointToScreen(start),b=PointToScreen(at);
            var area=Pixels.FromLTRB((int)Math.Min(a.X,b.X),(int)Math.Min(a.Y,b.Y),
                (int)Math.Max(a.X,b.X)+1,(int)Math.Max(a.Y,b.Y)+1);
            if(!Desk.UpdateFileBand(this,area,mods,final,new Pixel((int)b.X,(int)b.Y)))cancel();
        };
        PreviewMouseLeftButtonDown+=(s,e)=>{
            if(e.Handled||MenuDismiss.DismissedBy(e)||Desk.Busy||tracking||Folded||
               Mouse.Captured!=null||GestureZone(e.GetPosition(this))!=Zone.Body)return;
            mods=Keyboard.Modifiers;
            if((mods&(ModifierKeys.Alt|ModifierKeys.Windows))!=0)return;
            start=e.GetPosition(this);dragged=false;
            FocusFiles();
            if(!Desk.Testing&&IsVisible)held=CaptureMouse();
            if(!held)FocusBlank(mods);
        };
        PreviewMouseMove+=(s,e)=>{
            if(!held)return;
            if(e.LeftButton!=MouseButtonState.Pressed){cancel();return;}
            update(e.GetPosition(this),false);
        };
        PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!held)return;
            try{
                update(e.GetPosition(this),true);
                if(!dragged&&held)FocusBlank(mods);
            }
            finally{release();}
        };
        PreviewKeyDown+=(s,e)=>{if(held&&e.Key==Key.Escape){cancel();e.Handled=true;}};
        LostMouseCapture+=delegate{cancel();};
        Deactivated+=delegate{cancel();};
        IsVisibleChanged+=delegate{if(!IsVisible){cancel();Desk.HideFileBand(this);}};
    }
}
