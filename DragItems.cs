using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;

// A normal icon drag has exactly one private format. Windows Explorer cannot
// interpret it as a request to copy the shortcut back to its own directory.
internal sealed class IconDrag {
    internal const string Format="Vesperfold.LocalItems.4";
    readonly Layout layout;
    readonly Box source;
    readonly string[] paths;
    readonly string token=Guid.NewGuid().ToString("N");
    readonly bool localFiles;
    readonly Func<Box,Action<string[]>> prepareSelection;
    bool stopped,finished,committed;
    internal bool Exporting;
    DragDropKeyStates modifiers;
    DragDropEffects required;
    Action pending;
    internal void SetModifiers(DragDropKeyStates keys){
        modifiers=keys&(DragDropKeyStates.ControlKey|DragDropKeyStates.ShiftKey);
    }
    // Modifier gestures duplicate disk items only in ordinary views. A
    // mapped folder retains its separate, confirmed copy operation.
    DragDropEffects DuplicateMode(Box target){
        if((modifiers&DragDropKeyStates.ControlKey)==0||target!=null&&!target.Regular)
            return DragDropEffects.None;
        return (modifiers&DragDropKeyStates.ShiftKey)!=0?DragDropEffects.Link:DragDropEffects.Copy;
    }
    internal IconDrag(string[] files,Box from,Frame origin=null){
        layout=Desk.Data;source=from;
        paths=files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        localFiles=paths.All(Desk.Local);
        if(origin!=null)prepareSelection=origin.TrackDropSelection(true);
    }
    internal DataObject Payload(){
        var data=new DataObject();
        data.SetData(Format,token,false);
        return data;
    }
    internal bool From(Box box){return source==box;}
    internal bool CanReturn {get{return Desk.Data.Managed||paths.All(p=>Desk.Special(p)||Desk.IsDesktop(p));}}
    internal bool CanPin {get{return localFiles&&layout.Boxes.Any(b=>b.Frequent&&b!=source);}}
    internal bool Alive {
        get{return !stopped&&!Desk.Closing&&!Desk.Hidden&&layout==Desk.Data&&paths.Length>0&&
            (source==null?layout.Managed:layout.Boxes.Contains(source));}
    }
    bool Current(){
        if(!Alive)return false;
        var known=new HashSet<string>(source==null?layout.Loose:source.Paths,StringComparer.OrdinalIgnoreCase);
        return paths.All(known.Contains);
    }
    internal bool Matches(IDataObject data){
        if(finished||pending!=null||!Alive||data==null)return false;
        try{return data.GetDataPresent(Format,false)&&String.Equals(token,data.GetData(Format,false) as string,StringComparison.Ordinal);}
        catch(Exception){return false;}
    }
    internal static bool Destination(string[] items,Box target){
        if(items==null||items.Length==0)return false;
        if(target==null)return Desk.Data.Managed;
        if(!Desk.Data.Boxes.Contains(target)||target.Recent)return false;
        if(target.Regular)return true;
        if(!items.All(Desk.Local))return false;
        if(target.Frequent)return true;
        if(!target.Map||!Desk.Local(target.Source))return false;
        string folder=target.Source.TrimEnd('\\');
        return items.All(p=>!Desk.Eq((Path.GetDirectoryName(p)??"").TrimEnd('\\'),folder)&&
            !Desk.Eq(p.TrimEnd('\\'),folder)&&!folder.StartsWith(p.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase));
    }
    internal static DragDropEffects Allowed(DragDropEffects allowed,Box target,bool internalDrag){
        if(target!=null&&target.Recent)return DragDropEffects.None;
        if(target!=null&&target.Map)return allowed&DragDropEffects.Copy;
        if(internalDrag&&(target==null||target.Regular)&&(allowed&DragDropEffects.Move)!=0)return DragDropEffects.Move;
        if((allowed&DragDropEffects.Link)!=0)return DragDropEffects.Link;
        return allowed&DragDropEffects.Copy;
    }
    internal DragDropEffects Match(IDataObject data,DragDropEffects allowed,Box target){
        if(!Matches(data)||!Destination(paths,target))return DragDropEffects.None;
        var duplicate=DuplicateMode(target);
        if(duplicate!=DragDropEffects.None)return localFiles?duplicate&allowed:DragDropEffects.None;
        return Allowed(allowed,target,true);
    }
    internal DragDropEffects DesktopMatch(IDataObject data,DragDropEffects allowed){return Match(data,allowed,null);}
    internal void AcceptDesktop(int x,int y){
        if(finished||pending!=null||!Alive||!Desk.Data.Managed)return;
        required=DuplicateMode(null);
        pending=delegate{
            if(!Desk.Data.Managed||(!Desk.Testing&&!NativeLayer.BareDesktop(x,y)))return;
            var selectDrop=prepareSelection==null?null:prepareSelection(null);
            if(required!=DragDropEffects.None){
                Duplicate(null,null,false,new Point(x,y),selectDrop);return;
            }
            Desk.PlaceOnDesktop(paths,x,y);
            if(selectDrop!=null)selectDrop(paths);
        };
    }
    internal void AcceptFrame(Box target,string hit,bool after,Point? floating=null){
        if(finished||pending!=null||!Alive||!Destination(paths,target))return;
        required=DuplicateMode(target);
        pending=delegate{
            if(!Destination(paths,target))return;
            if(source==target&&target!=null&&!target.Regular)return;
            if(required!=DragDropEffects.None){
                Duplicate(target,hit,after,floating,prepareSelection==null?null:prepareSelection(target));return;
            }
            if(target==null&&floating.HasValue&&hit!=null&&
                (paths.Contains(hit,StringComparer.OrdinalIgnoreCase)||!layout.Spots.Any(s=>Desk.Eq(s.File,hit))))return;
            var selectDrop=prepareSelection==null?null:prepareSelection(target);
            if(target==null&&floating.HasValue){
                if(!(source==null&&hit!=null&&paths.Length==1&&Desk.SwapDesktopIcons(paths[0],hit)))
                    Desk.PlaceOnDesktop(paths,(int)floating.Value.X,(int)floating.Value.Y);
            }
            else Desk.DropAt(paths,target,hit,after);
            if(selectDrop!=null)selectDrop(paths);
        };
    }
    void Duplicate(Box target,string hit,bool after,Point? floating,Action<string[]> selectDrop){
        if(!localFiles||!Current()||!Destination(paths,target))return;
        string desktop=Desk.Dirs[0];
        LocalFiles.DuplicateDrop(paths,desktop,required==DragDropEffects.Link,delegate(string[] results){
            if(Desk.Closing||Desk.Data!=layout||!Destination(results,target))return;
            var list=target==null?layout.Loose:target.Items;
            int at=hit==null?-1:list.FindIndex(p=>Desk.Eq(p,hit));
            if(at>=0&&after)at++;
            System.Drawing.Point? point=null;
            if(target==null&&floating.HasValue)
                point=new System.Drawing.Point((int)floating.Value.X,(int)floating.Value.Y);
            // File creation is a disk operation. Do not offer a layout-only
            // Ctrl+Z that leaves the user thinking the new file was removed.
            Desk.EndFileHistory();
            Desk.Place(results,target,at,false,point,true);
            if(selectDrop!=null)selectDrop(results);
        });
    }
    internal Action Finish(DragDropEffects result,Action shortcut){
        if(finished)return null;
        finished=true;
        if((result&(DragDropEffects.Copy|DragDropEffects.Link|DragDropEffects.Move))==0||!Alive)return null;
        if(required!=DragDropEffects.None&&(result&required)==0)return null;
        var work=pending??shortcut;
        if(work==null||pending!=null&&shortcut!=null)return null;
        return delegate{if(committed||!Current())return;committed=true;work();};
    }
    internal void Cancel(){stopped=true;pending=null;}
    internal void Continue(object sender,QueryContinueDragEventArgs e){
        bool released=(e.KeyStates&DragDropKeyStates.LeftMouseButton)==0;
        if(e.EscapePressed||!Alive||(e.KeyStates&(DragDropKeyStates.MiddleMouseButton|DragDropKeyStates.RightMouseButton))!=0||
           Exporting&&released&&!Desk.Testing&&NativeLayer.ShellAtCursor()){
            Cancel();e.Action=DragAction.Cancel;e.Handled=true;
        }
    }
}

internal static partial class Desk {
    internal static IconDrag Dragging;
    internal static Frame DropReceiver(Box target){
        return windows.FirstOrDefault(f=>f.Model==target&&!f.Placed);
    }
    public static void Drag(UIElement tile,string[] files,Box from,bool placed){
        if(files==null||files.Length==0||Busy||Hidden||Closing||Dragging!=null)return;
        var move=new IconDrag(files,from,Window.GetWindow(tile) as Frame);
        if(!move.Alive)return;
        var data=move.Payload();
        // External export is explicit. A regular drag never carries CF_HDROP,
        // even when no desktop destination is available or a drag is cancelled.
        var effects=DragDropEffects.Copy|DragDropEffects.Link|DragDropEffects.Move;
        if((Keyboard.Modifiers&ModifierKeys.Alt)!=0&&files.All(Local)){
            move.Exporting=true;
            var batch=new System.Collections.Specialized.StringCollection();batch.AddRange(files);
            data.SetFileDropList(batch);
            effects=DragDropEffects.Copy|DragDropEffects.Link;
        }
        Action pending=null;
        QuickDrop dock=null;
        var frames=windows.ToArray();
        try{
            Busy=true;Dragging=move;ResetInput();
            tile.PreviewQueryContinueDrag+=move.Continue;
            foreach(var window in frames)window.DragSurface(true);
            if(Data.DropBar&&!Testing){
                dock=new QuickDrop(files,IconDrag.Format,(from!=null||placed)&&move.CanReturn,move.CanPin);
                dock.Show();
                NativeLayer.Arrange(LayerHandles().Concat(new[]{dock.Hwnd}));
            }
            DragDropEffects result;
            using(var desktop=DesktopDrop.Open(move.DesktopMatch,move.AcceptDesktop,move.SetModifiers)){
                result=DragDrop.DoDragDrop(tile,data,effects);
            }
            pending=move.Finish(result,dock==null?null:dock.Pending);
        }finally{
            tile.PreviewQueryContinueDrag-=move.Continue;
            Dragging=null;Busy=false;
            if(dock!=null)dock.Close();
            foreach(var w in frames)if(windows.Contains(w))w.DragSurface(false);
            RepairLayers();
        }
        if(pending!=null)Post(()=>Guard(pending));
    }
    // Only local paths coming from Explorer. Do not deserialize foreign
    // application-specific formats or signal a move to the source process.
    internal static string[] ImportedFiles(IDataObject data){
        try{
            if(data==null||!data.GetDataPresent(DataFormats.FileDrop,false))return null;
            var raw=data.GetData(DataFormats.FileDrop,false) as string[];
            if(raw==null||raw.Length==0)return null;
            var list=new List<string>();var seen=new HashSet<string>(Compare);
            foreach(string name in raw){
                if(!Local(name))return null;
                var path=Path.GetFullPath(name).TrimEnd('\\');
                if(!Local(path)||(!File.Exists(path)&&!Directory.Exists(path)))return null;
                if(seen.Add(path))list.Add(path);
            }
            return list.ToArray();
        }catch(Exception){return null;}
    }
    internal static DragDropEffects DropEffect(IDataObject data,DragDropEffects allowed,Box target,DragDropKeyStates keys=0){
        if(data==null||Closing||Hidden||(target!=null&&!Data.Boxes.Contains(target)))return DragDropEffects.None;
        if(Dragging!=null){Dragging.SetModifiers(keys);return Dragging.Match(data,allowed,target);}
        try{
            if(data.GetDataPresent(IconDrag.Format,false)||!data.GetDataPresent(DataFormats.FileDrop,false))return DragDropEffects.None;
            return IconDrag.Allowed(allowed,target,false);
        }catch(Exception){return DragDropEffects.None;}
    }
    internal static DragDropEffects AcceptDrop(IDataObject data,DragDropEffects allowed,Box target,string hit,bool after,Point? floating=null,Frame receiver=null,DragDropKeyStates keys=0){
        var effect=DropEffect(data,allowed,target,keys);
        if(effect==DragDropEffects.None)return effect;
        if(Dragging!=null)Dragging.AcceptFrame(target,hit,after,floating);
        else{
            var items=ImportedFiles(data);
            if(!IconDrag.Destination(items,target))return DragDropEffects.None;
            var layout=Data;
            var prepareSelection=receiver==null?null:receiver.TrackDropSelection(false);
            Post(()=>Guard(delegate{
                if(Closing||layout!=Data||!IconDrag.Destination(items,target))return;
                var selectDrop=prepareSelection==null?null:prepareSelection(target);
                if(target==null&&floating.HasValue)PlaceOnDesktop(items,(int)floating.Value.X,(int)floating.Value.Y);
                else DropAt(items,target,hit,after);
                if(selectDrop!=null)selectDrop(items);
            }));
        }
        return effect;
    }
}

internal sealed partial class Frame {
    // The drop event precedes OLE's final result. Keep the original selection
    // until the deferred move commits, including when Esc cancels the drag.
    internal Func<Box,Action<string[]>> TrackDropSelection(bool internalDrag){
        int selection=selectionVersion,focus=focusVersion;
        bool ownedFocus=internalDrag&&FileKeyFocus();
        return delegate(Box target){
            if(!Desk.LiveSourcesAllowed||Desk.Busy||selection!=selectionVersion||focus!=focusVersion||
                (target!=null&&!target.Regular))return null;
            var receiver=Desk.DropReceiver(target);
            if(receiver==null||receiver.Folded)return null;
            // Refresh can close a floating source column. Pass keyboard focus
            // to a stable destination before that HWND disappears, and only
            // if the source still owns it at the time of the deferred commit.
            var active=this;
            if(Placed&&ownedFocus&&FileKeyFocus()){
                receiver.FocusFiles();
                if(receiver.FileKeyFocus())active=receiver;
            }
            int currentFocus=active.focusVersion;
            return delegate(string[] paths){
                if(!Desk.LiveSourcesAllowed||selection!=selectionVersion||
                    (active.IsVisible&&currentFocus!=active.focusVersion))return;
                // Resolve the current destination by path after columns reflow.
                var views=receiver.FileViews();
                var first=paths[0];
                var owner=views.FirstOrDefault(f=>f.visible.Any(p=>Desk.Eq(first,p)));
                if(owner==null||owner.Folded||(!Desk.Testing&&!owner.IsVisible))return;
                var keep=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
                if(!keep.IsSubsetOf(views.SelectMany(f=>f.visible)))return;
                if(!owner.Loose){
                    int pageOfFirst=owner.visible.FindIndex(p=>Desk.Eq(first,p))/PageSize;
                    if(pageOfFirst!=owner.page){owner.page=pageOfFirst;owner.Build();}
                }
                owner.ApplyFiles(keep,first,first,false);
                owner.RevealIncoming(first);
                if(ownedFocus&&active!=owner&&currentFocus==active.focusVersion&&active.FileKeyFocus())owner.FocusFiles();
            };
        };
    }
    // A successful transfer must not leave the new item hidden by a previous
    // query. Preserve a compatible query and keep the editor open on a folded box.
    internal void PrepareIncoming(List<string> batch,string incoming){
        if(HasFrameQuery&&batch.Any(p=>Desk.Label(p).IndexOf(frameTerm,StringComparison.OrdinalIgnoreCase)<0)){
            frameQuery.TextChanged-=QueryChanged;
            try{
                frameQuery.Clear();frameTerm="";queryHint.Visibility=Visibility.Visible;
            }finally{frameQuery.TextChanged+=QueryChanged;}
        }
        if(Folded)return;
        int index=Catalog.Ordered(Model,FramePaths()).FindIndex(p=>Desk.Eq(incoming,p));
        if(index>=0)page=index/PageSize;
    }
    internal void RevealIncoming(string path){
        if(Folded)return;
        var tile=tiles.Children.OfType<Border>().FirstOrDefault(t=>Desk.Eq(t.Tag as string,path));
        if(tile==null)return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            if(tile.IsVisible&&tile.Parent==tiles)tile.BringIntoView();
        }));
    }
    Border insertion;
    bool dragSurface;
    internal void DragSurface(bool on){
        if(on==dragSurface)return;
        dragSurface=on;
        if(on)PauseHover();
        if(!Loose){
            // Nonzero pixels are required for a transparent layered window
            // to receive a real OLE drop. No extra input plane at rest.
            root.Background=on||pasteSurface?Tone(1):null;
        }
        if(!on){
            if(!Loose)HoverDrop(false);
            DropFeedback(false);MarkInsertion(null,false);ResumeHover();
        }
    }
    void MarkInsertion(FrameworkElement target,bool after){
        if(target==null){
            if(insertion!=null)insertion.Visibility=Visibility.Collapsed;
            return;
        }
        if(insertion==null){
            insertion=new Border{Background=Art.Solid(Art.Mint),CornerRadius=new CornerRadius(2),
                IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
            root.Children.Add(insertion);
        }
        Point p=target.TranslatePoint(new Point(),root);
        bool horizontal=Loose||ListMode;
        double x=p.X+(horizontal?4:after?target.ActualWidth-2:0);
        double y=p.Y+(horizontal?(after?target.ActualHeight-2:0):4);
        double w=horizontal?Math.Max(2,target.ActualWidth-8):2;
        double h=horizontal?2:Math.Max(2,target.ActualHeight-8);
        var clip=viewer.TranslatePoint(new Point(),root);
        var mark=new Rect(x,y,w,h);
        mark.Intersect(new Rect(clip,viewer.RenderSize));
        if(mark.IsEmpty||mark.Width<=0||mark.Height<=0){insertion.Visibility=Visibility.Collapsed;return;}
        insertion.Width=mark.Width;insertion.Height=mark.Height;
        insertion.Margin=new Thickness(mark.X,mark.Y,0,0);insertion.Visibility=Visibility.Visible;
    }
    FrameworkElement HitSlot(Point point,out bool after){
        after=false;
        if(!viewer.IsVisible||!new Rect(viewer.RenderSize).Contains(TranslatePoint(point,viewer)))return null;
        var node=InputHitTest(point) as DependencyObject;
        while(node!=null&&node!=this){
            var slot=node as FrameworkElement;
            if(slot!=null&&slot.Tag is string&&VisualTreeHelper.GetParent(slot)==tiles){
                var local=TranslatePoint(point,slot);
                after=(Loose||ListMode)?local.Y>slot.ActualHeight/2:local.X>slot.ActualWidth/2;
                return slot;
            }
            node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
    void Over(object sender,DragEventArgs e){
        e.Handled=true;
        e.Effects=Desk.DropEffect(e.Data,e.AllowedEffects,Model,e.KeyStates);
        bool active=e.Effects!=DragDropEffects.None;
        if(!Loose)HoverDrop(active&&Desk.Dragging!=null&&!Desk.Dragging.From(Model));
        DropFeedback(active);
        var p=e.GetPosition(this);bool after=false;
        var slot=active&&!Placed&&(Loose||Model.Regular)?HitSlot(p,out after):null;
        MarkInsertion(slot,after);
        if(!active||!viewer.IsVisible||viewer.ScrollableHeight<=0)return;
        var local=TranslatePoint(p,viewer);
        if(local.Y>viewer.ActualHeight-12)viewer.ScrollToVerticalOffset(viewer.VerticalOffset+10);
        else if(local.Y<8)viewer.ScrollToVerticalOffset(viewer.VerticalOffset-10);
    }
    void Dropped(object sender,DragEventArgs e){
        e.Handled=true;e.Effects=DragDropEffects.None;
        try{
            bool after;
            var slot=HitSlot(e.GetPosition(this),out after);
            bool desktop=Placed||Loose&&slot==null&&DesktopStrip.Gaps(Desk.Data)>0;
            Point? floating=desktop?(Point?)PointToScreen(e.GetPosition(this)):null;
            e.Effects=Desk.AcceptDrop(e.Data,e.AllowedEffects,Model,slot==null?null:(string)slot.Tag,after,floating,this,e.KeyStates);
        }finally{if(!Loose)HoverDrop(false);DropFeedback(false);MarkInsertion(null,false);}
    }
}
