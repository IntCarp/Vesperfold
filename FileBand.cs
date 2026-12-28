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

internal static partial class Desk {
    static Frame.FileBand fileBand;
    internal static IntPtr FileBandHandle {
        get{return fileBand==null?IntPtr.Zero:fileBand.Handle;}
    }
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
    internal static void UpdateFileBand(Frame frame,Pixels pixels,ModifierKeys mods,bool final){
        Frame target=BandOwner(frame);
        if(target==null){CancelFileBand();return;}
        if(fileBand!=null&&fileBand.Target!=target)CancelFileBand();
        if(fileBand==null)fileBand=new Frame.FileBand(target,mods);
        var active=fileBand;
        try{
            active.Update(pixels,final);
            if(final){
                fileBand=null;
                active.End(true);
            }
        }catch{
            CancelFileBand();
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

    // The desktop may be spread over several separate windows. Cache only
    // rendered, visible cells in physical screen coordinates at drag start.
    internal sealed class FileBand {
        struct Cell {public string Path;public Pixels Bounds;}
        readonly List<Cell> cells=new List<Cell>();
        readonly HashSet<string> initial,paths;
        readonly string origin,cursor;
        readonly bool keyboard,ctrl,shift;
        readonly Pixels viewport;
        internal readonly Frame Target;
        Window outline;
        Pixels latest;
        DispatcherOperation pending;
        internal IntPtr Handle{get{return outline==null?IntPtr.Zero:new WindowInteropHelper(outline).Handle;}}

        static Pixels Bounds(FrameworkElement element){
            Point start=element.PointToScreen(new Point());
            Point end=element.PointToScreen(new Point(element.ActualWidth,element.ActualHeight));
            return Pixels.FromLTRB((int)Math.Round(start.X),(int)Math.Round(start.Y),
                (int)Math.Round(end.X),(int)Math.Round(end.Y));
        }
        internal FileBand(Frame target,ModifierKeys mods){
            Target=target;
            origin=target.anchor;cursor=target.fileCursor;keyboard=target.showFocus;
            ctrl=(mods&ModifierKeys.Control)!=0;shift=(mods&ModifierKeys.Shift)!=0;
            initial=new HashSet<string>(target.Selection(),StringComparer.OrdinalIgnoreCase);
            paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var frame in target.FileViews()){
                if(!frame.viewer.IsVisible||frame.Folded)continue;
                var clip=Bounds(frame.viewer);
                if(!frame.Loose)viewport=clip;
                foreach(var tile in frame.tiles.Children.OfType<Border>()){
                    string path=tile.Tag as string;
                    if(path==null||!tile.IsVisible)continue;
                    var rect=Pixels.Intersect(clip,Bounds(tile));
                    if(rect.Width>0&&rect.Height>0)cells.Add(new Cell{Path=path,Bounds=rect});
                }
            }
        }
        internal void Update(Pixels area,bool final){
            if(!Target.Loose)area=Pixels.Intersect(area,viewport);
            latest=area;
            if(final||Desk.Testing){Refresh(false);return;}
            if(pending==null)pending=Target.Dispatcher.BeginInvoke(DispatcherPriority.Render,
                new Action(delegate{pending=null;Refresh(true);}));
        }
        bool painted;
        readonly HashSet<string> shown=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Refresh(bool render){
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
                Target.ApplyFiles(paths,first,first,false);
            }
            if(render)Paint();
        }
        // Create one non-activating, click-through window only while dragging.
        // Keep it in the same desktop band as the icons, below normal apps.
        void Paint(){
            if(latest.Width<1||latest.Height<1){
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
            outline.Left=Desk.Dip(latest.Left);outline.Top=Desk.Dip(latest.Top);
            outline.Width=Desk.Dip(latest.Width);outline.Height=Desk.Dip(latest.Height);
            if(!outline.IsVisible){outline.Show();Desk.OrderFileBand();}
        }
        internal void End(bool commit){
            if(pending!=null){pending.Abort();pending=null;}
            if(outline!=null){outline.Close();outline=null;}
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
            var area=new Pixels((int)Math.Min(a.X,b.X),(int)Math.Min(a.Y,b.Y),
                Math.Max(1,(int)Math.Abs(a.X-b.X)),Math.Max(1,(int)Math.Abs(a.Y-b.Y)));
            Desk.UpdateFileBand(this,area,mods,final);
        };
        PreviewMouseLeftButtonDown+=(s,e)=>{
            if(e.Handled||MenuDismiss.DismissedBy(e)||Desk.Busy||tracking||Folded||
               Mouse.Captured!=null||GestureZone(e.GetPosition(this))!=Zone.Body)return;
            mods=Keyboard.Modifiers;
            if((mods&(ModifierKeys.Alt|ModifierKeys.Windows))!=0)return;
            FocusBlank(mods);
            start=e.GetPosition(this);dragged=false;
            if(!Desk.Testing&&IsVisible)held=CaptureMouse();
        };
        PreviewMouseMove+=(s,e)=>{
            if(!held)return;
            if(e.LeftButton!=MouseButtonState.Pressed){cancel();return;}
            update(e.GetPosition(this),false);
        };
        PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!held)return;
            try{update(e.GetPosition(this),true);}
            finally{release();}
        };
        PreviewKeyDown+=(s,e)=>{if(held&&e.Key==Key.Escape){cancel();e.Handled=true;}};
        LostMouseCapture+=delegate{cancel();};
        Deactivated+=delegate{cancel();};
        IsVisibleChanged+=delegate{if(!IsVisible)cancel();};
    }
}

internal static partial class Desk {
    internal static void OrderFileBand(){NativeLayer.Arrange(LayerHandles());}
}
