using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Route WPF input only inside our own offscreen windows. Do not start system
// drag/drop, register a desktop target, send mouse events, or use the clipboard.
internal static class FrameDropCheck {
    static int count;
    internal static void Check(bool ok,string text){
        if(!ok)throw new InvalidOperationException(text);
        Console.WriteLine("PASS "+text);count++;
    }
    internal static void Pump(){
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
    }
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Desk.Testing=true;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Desk.Scale=g.DpiX/96.0;
        string home=Path.Combine(Path.GetTempPath(),"Vesperfold.FrameDrop."+Guid.NewGuid().ToString("N"));
        Desk.Home=home;
        Desk.Dirs=new[]{Path.Combine(home,"Desktop"),Path.Combine(home,"Public")};
        var sample=Path.Combine(home,"独立示例.txt");
        bool created=false;
        try{
            Directory.CreateDirectory(home);
            using(var stream=new FileStream(sample,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;stream.WriteByte(73);
            }
            Desk.CheckFrameDrops(sample);
            Check(File.ReadAllBytes(sample).SequenceEqual(new byte[]{73})&&Directory.GetFileSystemEntries(home).Length==1,
                "only the temporary fixture exists and its contents are unchanged");
            Console.WriteLine("COMPLETE "+count);return 0;
        }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        finally{
            Desk.EndDropCheck();app.Shutdown();
            if(created)File.Delete(sample);
            if(Directory.Exists(home)&&Directory.GetFileSystemEntries(home).Length==0)Directory.Delete(home);
        }
    }
}

internal sealed partial class Frame {
    static readonly ConstructorInfo dragArgs=typeof(DragEventArgs).GetConstructor(
        BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(IDataObject),typeof(DragDropKeyStates),
        typeof(DragDropEffects),typeof(DependencyObject),typeof(Point)},null);
    internal Point DropTitle {get{return title.TranslatePoint(new Point(title.ActualWidth/2,title.ActualHeight/2),this);}}
    internal Point DropBlank {get{return new Point(ActualWidth*.5,ActualHeight-34);}}
    internal bool HasMarker {get{return insertion!=null&&insertion.IsVisible;}}
    internal bool HasFeedback {get{return dropHighlight;}}
    internal void SearchForDrop(string text){Desk.Data.SearchButton=true;if(!FrameSearching)ToggleFrameSearch();frameQuery.Text=text;UpdateLayout();}
    internal bool DropInView(string path,string query){
        return FrameSearching&&frameQuery.Text==query&&visible.Contains(path)&&
            tiles.Children.OfType<Border>().Any(b=>b.Tag as string==path);
    }
    internal bool SurfaceIdle {get{return !dragSurface&&!hoverPaused&&!HasFeedback&&!HasMarker&&(Loose||root.Background==null);}}
    internal Point DropItem(string path,bool after){
        var slot=tiles.Children.OfType<Border>().Single(x=>x.Tag as string==path);
        double rate=after?.76:.24;
        var local=(ListMode||Loose)?new Point(slot.ActualWidth*.5,slot.ActualHeight*rate):
            new Point(slot.ActualWidth*rate,slot.ActualHeight*.5);
        return slot.TranslatePoint(local,this);
    }
    internal string[] SelectedForDrop(string start,string end,ModifierKeys key){
        Select(start,ModifierKeys.None);Select(end,key);
        return Selection(start);
    }
    internal string[] DropSelection {get{return Selection();}}
    internal void DropFocusLost(){CancelResultFocus();}
    internal byte BlankPixel(){
        UpdateLayout();
        int width=(int)Math.Ceiling(root.ActualWidth),height=(int)Math.Ceiling(root.ActualHeight);
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        byte[] pixel=new byte[4];
        image.CopyPixels(new Int32Rect((int)DropBlank.X,(int)DropBlank.Y,1,1),pixel,4,0);
        return pixel[3];
    }
    internal DragDropEffects RouteDrop(RoutedEvent kind,IDataObject data,Point position,DragDropEffects allowed,DragDropKeyStates keys=0){
        var node=InputHitTest(position) as UIElement??this;
        var local=TranslatePoint(position,node);
        var args=(DragEventArgs)dragArgs.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton|keys,allowed,node,local});
        args.RoutedEvent=kind;
        node.RaiseEvent(args);
        if((args.GetPosition(this)-position).Length>.5)throw new InvalidOperationException("event point changed");
        if(kind!=DragDrop.DragLeaveEvent&&!args.Handled)throw new InvalidOperationException("unhandled "+kind.Name);
        return args.Effects;
    }
}

internal static partial class Desk {
    const DragDropEffects DropModes=DragDropEffects.Move|DragDropEffects.Link|DragDropEffects.Copy;
    static void CheckDrop(bool ok,string label){FrameDropCheck.Check(ok,label);}
    static Frame SourceFrame {get{return windows.Single(f=>f.Model==Data.Boxes[0]);}}
    static Frame TargetFrame {get{return windows.Single(f=>f.Model==Data.Boxes[1]);}}
    static Frame LeftIcons {get{return windows.Single(f=>f.Model==null&&!f.Placed);}}
    static string SamplePath(string name){return Path.Combine(Dirs[0],name);}
    static void DisplayFixture(){
        foreach(var frame in windows){
            if(!frame.IsVisible){
                if(frame.ShowActivated||frame.Left>=-10000||frame.Top>=-10000)throw new Exception("unsafe preview geometry");
                frame.Show();
            }
            frame.UpdateLayout();
            if(frame.IsActive||frame.Left>=-10000||frame.Top>=-10000)throw new Exception("preview window became active");
        }
        FrameDropCheck.Pump();
    }
    static void DropFixture(){
        EndDropCheck();
        ui=Dispatcher.CurrentDispatcher;
        Data=new Layout{Managed=true,Hover=true,Borderless=true,ClearPanel=true};
        SetRendering(true);
        var a=new Box{Name="测试来源",Glyph=0,Tint=0,W=PX(340),H=PX(286)};
        var b=new Box{Name="锁定位置的目标",Glyph=4,Tint=1,W=PX(340),H=PX(286),Locked=true,X=PX(366),Y=PX(52)};
        a.Items.AddRange(new[]{SamplePath("a.txt"),SamplePath("b.txt"),SamplePath("c.txt")});
        b.Items.Add(SamplePath("d.txt"));
        Data.Boxes.Add(a);Data.Boxes.Add(b);
        Data.Loose.AddRange(new[]{Bin,Computer,SamplePath("e.txt")});
        Refresh();DisplayFixture();
    }
    internal static void EndDropCheck(){
        Busy=false;Dragging=null;
        foreach(var f in windows.ToArray())f.Close();
        windows.Clear();undo.Clear();
    }

    sealed class TestDrag:IDisposable {
        readonly IconDrag move;
        readonly Frame from;
        public readonly DataObject DataObject;
        bool disposed;
        public TestDrag(Frame origin,params string[] paths){
            if(Busy||Dragging!=null||!origin.IsVisible)throw new InvalidOperationException("invalid drag origin");
            from=origin;move=new IconDrag(paths,origin.Model,origin);
            if(!move.Alive)throw new InvalidOperationException("inactive drag");
            Busy=true;Dragging=move;
            DataObject=move.Payload();
            ResetInput();
            from.PreviewQueryContinueDrag+=move.Continue;
            foreach(var f in windows)f.DragSurface(true);
        }
        public void Escape(){
            var c=typeof(QueryContinueDragEventArgs).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,
                new[]{typeof(bool),typeof(DragDropKeyStates)},null);
            var e=(QueryContinueDragEventArgs)c.Invoke(new object[]{true,DragDropKeyStates.LeftMouseButton});
            e.RoutedEvent=DragDrop.PreviewQueryContinueDragEvent;
            from.RaiseEvent(e);
            CheckDrop(e.Handled&&e.Action==DragAction.Cancel&&!move.Alive,"Esc cancels through the WPF source route");
        }
        public Action Finish(DragDropEffects effect,Action shortcut=null){
            var action=move.Finish(effect,shortcut);
            if(move.Finish(effect,null)!=null)throw new InvalidOperationException("second Finish returned a command");
            Dispose();
            return action;
        }
        public void Dispose(){
            if(disposed)return;
            disposed=true;
            from.PreviewQueryContinueDrag-=move.Continue;
            Dragging=null;Busy=false;
            foreach(var f in windows)f.DragSurface(false);
        }
    }
    static void MoveCheck(string label,Frame from,string[] files,Frame to,Point point,bool mark=false){
        byte[] before=Encode(Data);
        int steps=undo.Count;
        var references=All().OrderBy(p=>p).ToArray();
        using(var drag=new TestDrag(from,files)){
            var data=drag.DataObject;
            if(data.GetDataPresent(DataFormats.FileDrop,false)||!data.GetFormats(false).SequenceEqual(new[]{IconDrag.Format}))
                throw new InvalidOperationException("ordinary drag exposed a native file list");
            if(to.RouteDrop(DragDrop.DragEnterEvent,data,point,DropModes)!=DragDropEffects.Move||
                to.RouteDrop(DragDrop.DragOverEvent,data,point,DropModes)!=DragDropEffects.Move||
                to.HasFeedback!=(to.Model!=null)||to.HasMarker!=mark)
                throw new InvalidOperationException(label+" target feedback mismatch");
            var result=to.RouteDrop(DragDrop.DropEvent,data,point,DropModes);
            if(result!=DragDropEffects.Move||to.HasFeedback||to.HasMarker||
                to.RouteDrop(DragDrop.DropEvent,data,point,DropModes)!=DragDropEffects.None)
                throw new InvalidOperationException(label+" unexpected or duplicate acceptance");
            var commit=drag.Finish(result);
            CheckDrop(commit!=null&&!Busy&&Dragging==null&&windows.All(f=>f.SurfaceIdle)&&
                before.SequenceEqual(Encode(Data))&&steps==undo.Count,label+" defers work until cleanup");
            commit();
            var first=Encode(Data);commit();DisplayFixture();
            CheckDrop(undo.Count==steps+1&&first.SequenceEqual(Encode(Data))&&
                All().OrderBy(p=>p).SequenceEqual(references)&&All().Distinct(Compare).Count()==references.Length,
                label+" commits once, keeps references unique and supports one undo");
        }
    }
    static void CheckInternalDrops(){
        DropFixture();
        string a=SamplePath("a.txt"),b=SamplePath("b.txt"),c=SamplePath("c.txt"),d=SamplePath("d.txt"),e=SamplePath("e.txt");
        var original=Encode(Data);var target=TargetFrame.Model;
        var batch=SourceFrame.SelectedForDrop(c,a,ModifierKeys.Control);
        CheckDrop(batch.SequenceEqual(new[]{a,c}),"Ctrl selection retains displayed order");
        MoveCheck("multi-select to blank",SourceFrame,batch,TargetFrame,TargetFrame.DropBlank);
        CheckDrop(TargetFrame.DropSelection.SequenceEqual(batch)&&TargetFrame.CommandCursor==a&&
            SourceFrame.DropSelection.Length==0,"a successful move transfers selection and the keyboard cursor");
        CheckDrop(SourceFrame.Model.Items.SequenceEqual(new[]{b})&&target.Items.SequenceEqual(new[]{d,a,c})&&
            target.Locked&&target.X==PX(366)&&target.Y==PX(52)&&target.NoFill&&target.NoEdge,
            "locked transparent borderless target accepts items and keeps placement");
        Undo();DisplayFixture();
        CheckDrop(original.SequenceEqual(Encode(Data))&&!HasUndo,"one undo restores complete pre-drag layout");

        MoveCheck("target title",SourceFrame,new[]{a},TargetFrame,TargetFrame.DropTitle);
        CheckDrop(TargetFrame.DropSelection.SequenceEqual(new[]{a}),"title drop replaces a previous selection");
        CheckDrop(TargetFrame.Model.Items.SequenceEqual(new[]{d,a}),"title appends to expanded target");
        TargetFrame.Model.Fold=true;TargetFrame.Build();DisplayFixture();
        MoveCheck("collapsed target title",SourceFrame,new[]{b},TargetFrame,TargetFrame.DropTitle);
        CheckDrop(!TargetFrame.DropSelection.Contains(b),"a folded destination does not receive a hidden selection");
        CheckDrop(TargetFrame.Model.Fold&&TargetFrame.Model.Items.SequenceEqual(new[]{d,a,b}),"folded target remains folded");
        TargetFrame.Model.Fold=false;TargetFrame.Build();DisplayFixture();
        MoveCheck("frame to left column",TargetFrame,new[]{a,b},LeftIcons,LeftIcons.DropItem(Computer,true),true);
        CheckDrop(LeftIcons.DropSelection.SequenceEqual(new[]{a,b})&&LeftIcons.CommandCursor==a,
            "a multi-file drop onto the desktop keeps the exact moved group selected");
        CheckDrop(Data.Loose.SequenceEqual(new[]{Bin,Computer,a,b,e}),"left column inserts after the intended row");
        MoveCheck("left column to frame",LeftIcons,new[]{e},SourceFrame,SourceFrame.DropItem(c,false),true);
        CheckDrop(SourceFrame.Model.Items.SequenceEqual(new[]{e,c}),"before a grid icon inserts at its visual position");
        MoveCheck("recycle bin reference",LeftIcons,new[]{Bin},TargetFrame,TargetFrame.DropTitle);
        CheckDrop(TargetFrame.Model.Items.SequenceEqual(new[]{d,Bin})&&!Data.Loose.Contains(Bin),"recycle bin stays a shell reference");
        MoveCheck("return recycle bin",TargetFrame,new[]{Bin},LeftIcons,LeftIcons.DropItem(Computer,false),true);
        CheckDrop(Data.Loose.First()==Bin&&!TargetFrame.Model.Items.Contains(Bin),"shell reference can return from a frame");
        MoveCheck("empty source into second frame",SourceFrame,new[]{e,c},TargetFrame,TargetFrame.DropBlank);
        CheckDrop(!SourceFrame.Model.Items.Any(),"empty frame is still a drop target");
        MoveCheck("drop into empty frame",TargetFrame,new[]{d},SourceFrame,SourceFrame.DropBlank);
        CheckDrop(SourceFrame.Model.Items.SequenceEqual(new[]{d}),"empty frame accepts a blank-body drop");

        DropFixture();
        CheckDrop(SourceFrame.SelectedForDrop(a,c,ModifierKeys.Shift).SequenceEqual(new[]{a,b,c}),"Shift selection includes both endpoints");
        MoveCheck("same-grid reorder",SourceFrame,new[]{a},SourceFrame,SourceFrame.DropItem(b,true),true);
        CheckDrop(SourceFrame.DropSelection.SequenceEqual(new[]{a})&&SourceFrame.CommandCursor==a,
            "same-window reorder keeps only dragged items selected");
        CheckDrop(SourceFrame.Model.Items.SequenceEqual(new[]{b,a,c}),"grid after position accounts for removed source");
        var src=SourceFrame.Model;src.List=true;SourceFrame.Build();DisplayFixture();
        MoveCheck("same-list reorder",SourceFrame,new[]{c},SourceFrame,SourceFrame.DropItem(b,false),true);
        CheckDrop(src.Items.SequenceEqual(new[]{c,b,a}),"list before position uses vertical half");
        src.Sort=1;SourceFrame.Build();DisplayFixture();original=Encode(Data);
        MoveCheck("sorted list reorder",SourceFrame,new[]{c},SourceFrame,SourceFrame.DropItem(a,true),true);
        CheckDrop(src.Sort==0&&src.Items.SequenceEqual(new[]{a,c,b}),"explicit reorder follows the visible sorted sequence");
        Undo();DisplayFixture();
        CheckDrop(original.SequenceEqual(Encode(Data)),"one undo restores sorted view and stored order");

        DropFixture();
        target=TargetFrame.Model;target.Filter="图片";TargetFrame.Build();DisplayFixture();
        original=Encode(Data);
        MoveCheck("filtered cross-frame drop",SourceFrame,new[]{a},TargetFrame,TargetFrame.DropTitle);
        CheckDrop(String.IsNullOrEmpty(target.Filter)&&target.Items.SequenceEqual(new[]{d,a}),
            "drop reveals items excluded by the target filter");
        Undo();DisplayFixture();
        CheckDrop(original.SequenceEqual(Encode(Data)),"one undo restores the filter and original placement");

        DropFixture();
        TargetFrame.SearchForDrop("d.txt");DisplayFixture();
        MoveCheck("drop into a search that excludes the incoming file",SourceFrame,new[]{a},TargetFrame,TargetFrame.DropBlank);
        CheckDrop(TargetFrame.DropInView(a,""),"clear an incompatible query, preserve the search editor");
        TargetFrame.SearchForDrop(".txt");DisplayFixture();
        MoveCheck("drop into compatible search",SourceFrame,new[]{b},TargetFrame,TargetFrame.DropBlank);
        CheckDrop(TargetFrame.DropInView(b,".txt"),"keep a compatible query and show the transferred item");
        DropFixture();
        for(int i=0;i<110;i++)TargetFrame.Model.Items.Add(SamplePath("page"+i+".txt"));
        TargetFrame.SearchForDrop(".txt");DisplayFixture();
        MoveCheck("drop beyond page one",SourceFrame,new[]{a},TargetFrame,new Point(17,17));
        CheckDrop(TargetFrame.DropInView(a,".txt"),"display the page that contains the newly dropped file");
        CheckDrop(TargetFrame.DropSelection.SequenceEqual(new[]{a}),"new page selects the incoming item");
    }
    static void CheckCancelledDrops(){
        DropFixture();
        var from=SourceFrame;var to=TargetFrame;var point=to.DropBlank;
        string file=from.Model.Items[0];
        byte[] before=Encode(Data);
        var batch=from.SelectedForDrop(file,from.Model.Items[2],ModifierKeys.Control);
        using(var drag=new TestDrag(from,batch)){
            drag.Escape();
            CheckDrop(drag.Finish(DragDropEffects.None)==null&&from.DropSelection.SequenceEqual(batch),
                "Escape keeps the original multi-selection intact");
        }
        using(var drag=new TestDrag(from,batch)){
            var accepted=from.RouteDrop(DragDrop.DropEvent,drag.DataObject,from.DropItem(from.Model.Items[1],true),DropModes);
            CheckDrop(accepted==DragDropEffects.Move&&drag.Finish(DragDropEffects.None)==null&&
                from.DropSelection.SequenceEqual(batch),"a refused final OLE result does not erase same-window selection");
        }
        CheckDrop(to.BlankPixel()==0,"transparent body starts at alpha zero");
        DataObject stale;
        using(var drag=new TestDrag(from,file)){
            stale=drag.DataObject;
            var idle=to.BlankPixel();
            CheckDrop(idle>0&&to.InputHitTest(point)!=null,"temporary input surface covers the clear drop area");
            to.RouteDrop(DragDrop.DragEnterEvent,stale,point,DropModes);
            CheckDrop(to.BlankPixel()>idle,"enter paints feedback on the clear body");
            to.RouteDrop(DragDrop.DragLeaveEvent,stale,point,DropModes);
            CheckDrop(!to.HasFeedback&&!to.HasMarker&&to.BlankPixel()==idle,"leaving clears visual feedback");
            drag.Escape();
            CheckDrop(to.RouteDrop(DragDrop.DropEvent,stale,point,DropModes)==DragDropEffects.None&&
                drag.Finish(DragDropEffects.Move)==null,"cancelled token cannot schedule a commit");
        }
        CheckDrop(to.BlankPixel()==0&&windows.All(f=>f.SurfaceIdle),"cancel releases alpha plane and drag state");
        using(var drag=new TestDrag(from,file)){
            CheckDrop(to.RouteDrop(DragDrop.DragEnterEvent,stale,point,DropModes)==DragDropEffects.None&&
                to.RouteDrop(DragDrop.DropEvent,stale,point,DropModes)==DragDropEffects.None,"old token rejected by next drag");
            var accepted=to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes);
            CheckDrop(accepted==DragDropEffects.Move&&drag.Finish(DragDropEffects.None)==null,
                "a final None discards an already accepted drop");
        }
        using(var drag=new TestDrag(from,file)){
            var accepted=to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes);
            bool invoked=false;
            var action=drag.Finish(accepted,delegate{invoked=true;});
            CheckDrop(accepted==DragDropEffects.Move&&action==null&&!invoked&&!HasUndo&&before.SequenceEqual(Encode(Data)),
                "conflicting shortcut and frame targets cannot commit twice");
        }
        using(var drag=new TestDrag(from,file)){
            var action=drag.Finish(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes));
            var original=Data;Data=new Layout();
            try{action();}finally{Data=original;}
            CheckDrop(!HasUndo&&before.SequenceEqual(Encode(Data)),"layout replacement blocks delayed changes");
        }
        using(var drag=new TestDrag(from,file)){
            var accepted=to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes);
            var action=drag.Finish(accepted);
            Data.Boxes.Remove(to.Model);
            try{action();}finally{Data.Boxes.Add(to.Model);}
            CheckDrop(!HasUndo&&before.SequenceEqual(Encode(Data)),"removed destination blocks deferred work");
        }
        using(var drag=new TestDrag(from,file)){
            var action=drag.Finish(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes));
            from.Model.Items.RemoveAt(0);
            try{action();}finally{from.Model.Items.Insert(0,file);}
            CheckDrop(!HasUndo&&before.SequenceEqual(Encode(Data)),"missing source blocks deferred work");
        }
        CheckDrop(to.RouteDrop(DragDrop.DropEvent,stale,point,DropModes)==DragDropEffects.None&&
            !HasUndo&&before.SequenceEqual(Encode(Data)),"no active session accepts stale private payloads");
        using(var drag=new TestDrag(from,file)){
            var action=drag.Finish(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes));
            var newer=to.Model.Items[0];
            to.SelectedForDrop(newer,newer,ModifierKeys.None);
            action();DisplayFixture();
            CheckDrop(to.Model.Items.Contains(file)&&to.DropSelection.SequenceEqual(new[]{newer}),
                "a fresh selection made before the deferred commit wins");
        }
        DropFixture();from=SourceFrame;to=TargetFrame;
        using(var drag=new TestDrag(from,file)){
            var action=drag.Finish(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,to.DropBlank,DropModes));
            from.DropFocusLost();action();DisplayFixture();
            CheckDrop(to.Model.Items.Contains(file)&&to.DropSelection.Length==0,
                "losing focus before the deferred commit suppresses the automatic selection");
        }
    }

    static void CheckPositionedSelection(){
        DropFixture();
        string a=SamplePath("a.txt"),c=SamplePath("c.txt");
        var moved=SourceFrame.SelectedForDrop(a,c,ModifierKeys.Control);
        var screen=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
        using(var drag=new TestDrag(SourceFrame,moved)){
            var move=Dragging;
            Action commit;
            using(var pad=DesktopDrop.Preview(screen,move.DesktopMatch,move.AcceptDesktop)){
                var result=pad.Probe(drag.DataObject,DropModes,screen.Left+screen.Width*2/3,
                    screen.Top+screen.Height*2/3,true);
                commit=drag.Finish(result);
            }
            CheckDrop(commit!=null&&SourceFrame.DropSelection.SequenceEqual(moved),
                "desktop placement keeps its multi-selection until the deferred move");
            commit();DisplayFixture();
        }
        CheckDrop(LeftIcons.DropSelection.SequenceEqual(moved)&&LeftIcons.CommandCursor==a&&
            windows.Any(w=>w.Placed),"new desktop columns inherit the exact dragged group and cursor");
        var placed=windows.First(w=>w.Placed&&w.Positioned.Slots.Contains(a));
        MoveCheck("placed column to regular frame",placed,moved,TargetFrame,TargetFrame.DropTitle);
        CheckDrop(!windows.Contains(placed)&&TargetFrame.DropSelection.SequenceEqual(moved)&&
            TargetFrame.CommandCursor==a,"selection survives closing the last floating source column");
        PlaceOnDesktop(moved,screen.Left+screen.Width*2/3,screen.Top+screen.Height*2/3);
        DisplayFixture();
        placed=windows.First(w=>w.Placed&&w.Positioned.Slots.Contains(a));
        placed.SelectedForDrop(a,c,ModifierKeys.Control);
        using(var drag=new TestDrag(placed,moved)){
            var commit=drag.Finish(TargetFrame.RouteDrop(DragDrop.DropEvent,drag.DataObject,TargetFrame.DropTitle,DropModes));
            placed.DropFocusLost();commit();DisplayFixture();
            CheckDrop(!windows.Contains(placed)&&moved.All(TargetFrame.Model.Items.Contains)&&TargetFrame.DropSelection.Length==0,
                "switching away before the last source column closes suppresses automatic selection");
        }
    }

    static void CheckSpecialTargets(){
        DropFixture();
        var from=SourceFrame;var to=TargetFrame;var point=to.DropTitle;
        var original=Encode(Data);var kind=to.Model.Kind;var folder=to.Model.Source;
        // Only exercise the drop policy. Do not refresh a live source or
        // dispatch a filesystem command for a mapped target.
        try{
            to.Model.Kind="recent";
            using(var drag=new TestDrag(from,from.Model.Items[0])){
                CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,drag.DataObject,point,DropModes)==DragDropEffects.None&&
                    !to.HasFeedback&&to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes)==DragDropEffects.None,
                    "recent documents cannot accept files");
                to.Model.Kind="map";to.Model.Source=Dirs[0];
                CheckDrop(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes)==DragDropEffects.None,
                    "mapped folder cannot copy an item into its existing parent");
                to.Model.Source=Path.Combine(Home,"Other");
                CheckDrop(!IconDrag.Destination(new[]{Path.GetPathRoot(Home)},to.Model),
                    "a drive root cannot be copied into its own descendant");
                CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,drag.DataObject,point,DropModes)==DragDropEffects.Copy&&
                    to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes)==DragDropEffects.Copy&&
                    drag.Finish(DragDropEffects.None)==null,"mapped drop offers copy only and can be cancelled");
            }
            using(var drag=new TestDrag(LeftIcons,Bin)){
                CheckDrop(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes)==DragDropEffects.None,
                    "a shell reference cannot be copied to a mapped folder");
            }
        }finally{to.Model.Kind=kind;to.Model.Source=folder;}
        CheckDrop(!HasUndo&&original.SequenceEqual(Encode(Data)),"rejected or cancelled special drops leave no trace");
    }

    static DataObject Foreign(params string[] paths){
        var data=new DataObject();data.SetData(DataFormats.FileDrop,paths,false);return data;
    }
    static void CheckExternalDrops(string sample){
        DropFixture();
        var dest=TargetFrame;var point=dest.DropTitle;
        var before=Encode(Data);
        var files=Foreign(sample,sample);
        CheckDrop(dest.RouteDrop(DragDrop.DropEvent,files,point,DragDropEffects.Move)==DragDropEffects.None,
            "Explorer move-only input is refused");
        CheckDrop(dest.RouteDrop(DragDrop.DropEvent,Foreign(sample,"relative-file.txt"),point,DropModes)==DragDropEffects.None&&
            dest.RouteDrop(DragDrop.DropEvent,Foreign(Path.Combine(Home,"not-created.txt")),point,DropModes)==DragDropEffects.None,
            "foreign mixed relative or missing paths are refused as a unit");
        var untrusted=new DataObject();untrusted.SetData(IconDrag.Format,"other-process",false);
        CheckDrop(dest.RouteDrop(DragDrop.DropEvent,untrusted,point,DropModes)==DragDropEffects.None,"foreign private format alone cannot move anything");
        DataObject alt;
        using(var drag=new TestDrag(SourceFrame,SourceFrame.Model.Items[0])){
            CheckDrop(dest.RouteDrop(DragDrop.DropEvent,files,point,DropModes)==DragDropEffects.None,
                "foreign native files cannot replace an active private payload");
            alt=drag.DataObject;
            var exported=new System.Collections.Specialized.StringCollection();exported.Add(sample);
            alt.SetFileDropList(exported);
            CheckDrop(dest.RouteDrop(DragDrop.DropEvent,alt,point,DragDropEffects.Link|DragDropEffects.Copy)==DragDropEffects.Link&&
                drag.Finish(DragDropEffects.None)==null,"active Alt payload can target a frame without a physical move");
        }
        CheckDrop(dest.RouteDrop(DragDrop.DragOverEvent,alt,point,DropModes)==DragDropEffects.None&&
            dest.RouteDrop(DragDrop.DropEvent,alt,point,DropModes)==DragDropEffects.None,
            "expired Alt token with a native file list cannot be imported");
        FrameDropCheck.Pump();
        CheckDrop(!HasUndo&&before.SequenceEqual(Encode(Data)),"invalid external data leaves layout and history untouched");
        var effect=dest.RouteDrop(DragDrop.DropEvent,files,point,DropModes);
        CheckDrop(effect==DragDropEffects.Link&&!HasUndo,"valid foreign file reports link and waits for dispatcher");
        FrameDropCheck.Pump();
        CheckDrop(undo.Count==1&&dest.Model.Items.Last()==sample&&All().Count(p=>Eq(p,sample))==1,
            "foreign file adds exactly one virtual reference");
        CheckDrop(dest.DropSelection.SequenceEqual(new[]{sample})&&!dest.IsActive,
            "Explorer import selects the reference without activating a window");
        Undo();DisplayFixture();
        CheckDrop(before.SequenceEqual(Encode(Data)),"undo of external reference retains original layout");
    }
    static void CheckModifiers(){
        DropFixture();
        var from=SourceFrame;var to=TargetFrame;
        var path=SamplePath("a.txt");
        var point=to.DropBlank;
        var ctrl=DragDropKeyStates.ControlKey;
        var link=ctrl|DragDropKeyStates.ShiftKey;
        using(var drag=new TestDrag(from,path)){
            var data=drag.DataObject;
            CheckDrop(to.RouteDrop(DragDrop.DragEnterEvent,data,point,DropModes)==DragDropEffects.Move,
                "ordinary internal assignment is a layout move");
            CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,data,point,DropModes,ctrl)==DragDropEffects.Copy,
                "Ctrl changes the feedback to copy during a drag");
            CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,data,point,DropModes,link)==DragDropEffects.Link,
                "Ctrl+Shift changes the feedback to shortcut");
            CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,data,point,DragDropEffects.Move,ctrl)==DragDropEffects.None,
                "unsupported copy does not silently become a move");
            CheckDrop(to.RouteDrop(DragDrop.DragOverEvent,data,point,DropModes)==DragDropEffects.Move,
                "releasing Ctrl restores a normal move");
            CheckDrop(to.RouteDrop(DragDrop.DropEvent,data,point,DropModes,link)==DragDropEffects.Link&&
                !data.GetDataPresent(DataFormats.FileDrop,false)&&drag.Finish(DragDropEffects.Move)==null,
                "mismatched final effect cannot create a disk item or export the source");
        }
        using(var drag=new TestDrag(LeftIcons,Bin)){
            CheckDrop(to.RouteDrop(DragDrop.DragEnterEvent,drag.DataObject,point,DropModes,ctrl)==DragDropEffects.None,
                "a virtual system icon cannot be copied as a disk file");
        }
        using(var drag=new TestDrag(from,path)){
            CheckDrop(to.RouteDrop(DragDrop.DropEvent,drag.DataObject,point,DropModes,ctrl)==DragDropEffects.Copy&&
                drag.Finish(DragDropEffects.None)==null&&from.Model.Items.Contains(path)&&!to.Model.Items.Contains(path),
                "cancelled copy leaves the original in place");
        }
    }
    internal static void CheckFrameDrops(string sample){
        if(!Testing||Application.Current==null||Actions!=null)throw new InvalidOperationException("isolated mode required");
        CheckInternalDrops();CheckCancelledDrops();CheckPositionedSelection();CheckSpecialTargets();CheckModifiers();CheckExternalDrops(sample);
    }
}
