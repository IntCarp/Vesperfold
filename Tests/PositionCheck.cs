using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Rectangle=System.Drawing.Rectangle;
using Forms=System.Windows.Forms;

internal static class PositionCheck {
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{Desk.CheckPositions();return 0;}
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
        finally{app.Shutdown();}
    }
}

internal sealed partial class Frame {
    internal int AtSlot(string file){
        var tile=tiles.Children.OfType<Border>().FirstOrDefault(b=>file.Equals(b.Tag));
        return tile==null?-1:tiles.Children.IndexOf(tile);
    }
    internal bool EmptySlot(int index){
        if(index<0||index>=tiles.Children.Count)return false;
        var tile=tiles.Children[index] as Border;
        return tile!=null&&tile.Tag==null&&tile.Background==null&&!tile.IsHitTestVisible&&!tile.Focusable;
    }
    internal Point ScrollToEmptyCell(int index,bool bottom=false){
        viewer.ScrollToVerticalOffset(bottom?viewer.ScrollableHeight:Row);UpdateLayout();
        if(viewer.VerticalOffset<1||!EmptySlot(index))throw new InvalidOperationException("expected visible vacancy after scrolling");
        var center=new Point(Column/2,Row/2);
        var local=tiles.Children[index].TranslatePoint(center,viewer);
        if(!new Rect(viewer.RenderSize).Contains(local))throw new InvalidOperationException("cell is not visible");
        return tiles.Children[index].PointToScreen(center);
    }
    internal Point OffsetOf(string file){
        return tiles.Children[AtSlot(file)].TranslatePoint(new Point(),this);
    }
    internal IEnumerable<string> TileNames(){
        return tiles.Children.OfType<Border>().Where(b=>b.Tag is string).Select(b=>(string)b.Tag);
    }
    internal bool IconBoundsOK(){
        if(!Placed)return false;
        foreach(FrameworkElement item in tiles.Children){
            var at=item.TranslatePoint(new Point(),this);
            if(at.Y< -1||at.X< -1||at.Y+item.ActualHeight>Height+1||at.X+item.ActualWidth>Width+1)return false;
            if(item.Tag is string){
                var hit=GestureZone(new Point(at.X+item.ActualWidth/2,at.Y+item.ActualHeight/2));
                if(hit!=Zone.Control)return false;
            }
        }
        return true;
    }
}
internal static partial class Desk {
    static int assertions;
    static void Check(bool ok,string what){
        if(!ok)throw new InvalidOperationException(what);
        Console.WriteLine("PASS "+what);assertions++;
    }
    static void GridMath(){
        var view=new Layout();
        var a=new Rectangle(0,0,2560,1368);
        var b=new Rectangle(-1920,-160,1920,1040);
        var forbidden=new Rectangle(500,90,596,247);
        view.Loose.AddRange(new[]{Computer,Bin});
        for(int i=0;i<56;i++){
            var file="icon-"+i;
            view.Loose.Add(file);view.Spots.Add(new DesktopSpot{File=file,X=i<24?-140:722,Y=225});
        }
        var plan=DesktopGrid.Resolve(view,new[]{a,b},new[]{forbidden},124,146,12,9);
        Check(plan.Cells.Count==56,"all placed items fit");
        Check(plan.Cells.Values.Distinct().Count()==56,"collisions resolved to unique grid cells");
        Check(plan.Cells.Values.All(c=>!forbidden.IntersectsWith(c)),"avoid occupied frame area");
        Check(plan.Cells.Values.Where(c=>c.X>0).All(c=>c.X>=136||c.Y>=9+2*146),"reserve occupied cells of the left desktop strip");
        var adjacent=new Layout();
        adjacent.Loose.AddRange(new[]{"A","B"});
        adjacent.Spots.Add(new DesktopSpot{File="A",X=310,Y=219});
        adjacent.Spots.Add(new DesktopSpot{File="B",X=186,Y=219});
        var main=new[]{new Rectangle(0,0,620,438)};
        var obstruction=new[]{new Rectangle(248,146,124,146)};
        var protectedCell=new Rectangle(124,146,124,146);
        var displaced=DesktopGrid.Resolve(adjacent,main,obstruction,124,146,0,0);
        Check(displaced.Cells["B"]==protectedCell&&displaced.Cells["A"]!=protectedCell,
            "a covered desktop icon leaves neighbouring saved positions untouched");
        adjacent.Spots.Add(new DesktopSpot{File="C",X=displaced.Cells["A"].X+62,Y=displaced.Cells["A"].Y+73});
        adjacent.Loose.Add("C");
        var withDrop=DesktopGrid.Resolve(adjacent,main,obstruction,124,146,0,0,2);
        Check(withDrop.Cells["B"]==protectedCell&&withDrop.Cells["A"]==displaced.Cells["A"]&&
            withDrop.Cells.Values.Distinct().Count()==3,"new drops respect a neighbour and the covered icon's temporary position");
        var tail=new Layout();
        tail.Loose.AddRange(new[]{Computer,Bin,"new"});
        tail.Spots.Add(new DesktopSpot{File="new",X=58,Y=615});
        var free=DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9);
        Check(free.Cells["new"].Contains(58,615),"unused cells below the first two icons stay available");
        tail.Spots[0].Y=64;
        Check(!DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9).Cells["new"].Contains(58,64),"existing icon blocks a new drop");
        tail.LeftGaps.Add(1);tail.Spots[0].Y=225;
        Check(DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9).Cells["new"].Contains(58,225),
            "an interior hole receives a desktop drop");
        tail.Spots[0].Y=375;
        Check(!DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9).Cells["new"].Contains(58,375),
            "the occupied cell below the gap stays reserved");
        Check(plan.Cells.Count(c=>b.Contains(c.Value))==24,"negative-coordinate monitor receives its drops");
        var cells=plan.Columns.SelectMany(c=>c.Slots).Where(p=>p!=null).ToArray();
        Check(cells.Distinct().Count()==56&&cells.Length==56,"column windows never duplicate references");
        Check(plan.Columns.All(c=>c.Width==124&&c.Step==146&&c.Slots.Length<=9),"narrow clipped columns, no screen sized window");
        var removed=DesktopGrid.Resolve(view,new[]{a},new[]{forbidden},124,146,12,9);
        Check(removed.Cells.Count==56&&removed.Cells.Values.All(a.Contains),"unplugged display falls back to remaining work area");
        var overflow=DesktopGrid.Resolve(view,new[]{new Rectangle(0,0,240,290)},new Rectangle[0],124,146,12,9);
        Check(overflow.Cells.Count==0&&view.Loose.Count==58,"very small desktop defers excess icons to scrollable left strip");
        view.Spots[0].X=Int32.MaxValue;view.Spots[0].Y=Int32.MinValue;
        Check(DesktopGrid.Resolve(view,new[]{a},new Rectangle[0],124,146,12,9).Cells.Values.All(a.Contains),
            "stale extreme coordinates clamp to a work area");
    }
    static void CheckViews(string message){
        foreach(var f in windows){
            if(!f.IsVisible){Check(f.Left< -10000&&f.Top< -10000&&!f.ShowActivated,"preview stays offscreen");f.Show();}
            f.UpdateLayout();
        }
        ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        var shown=windows.Where(f=>f.Model==null).SelectMany(f=>f.TileNames()).OrderBy(p=>p).ToArray();
        Check(shown.SequenceEqual(Data.Loose.OrderBy(p=>p))&&shown.Distinct(Compare).Count()==shown.Length,message);
        Check(windows.Where(f=>f.Placed).All(f=>f.IconBoundsOK()),"individual placed icons retain hit areas and fit their windows");
    }
    static Frame Strip {get{return windows.Single(f=>f.Model==null&&!f.Placed);}}
    static void CheckGaps(){
        var screen=Forms.Screen.PrimaryScreen.WorkingArea;
        string a=Path.Combine(Home,"alpha.lnk"),b=Path.Combine(Home,"beta.lnk"),c=Path.Combine(Home,"gamma.lnk");
        string incoming=Path.Combine(Home,"added.lnk"),renamed=Path.Combine(Home,"renamed.lnk");
        Data=new Layout{Managed=true,DesktopSize=0};
        Data.Boxes.Add(new Box{X=screen.Right-PX(230),Y=screen.Top+PX(12),W=PX(210),H=PX(188)});
        Data.Loose.AddRange(new[]{Bin,a,b,c,Computer});
        int rows=Math.Max(1,(int)Math.Floor((SystemParameters.WorkArea.Height-6)/Dip(Frame.CellHeight)));
        for(int n=Data.Loose.Count;n<=rows;n++)Data.Loose.Add(Path.Combine(Home,"old-"+n+".lnk"));
        var old=Encode(Data);
        using(var ms=new MemoryStream(old))Data=Read(ms);
        Refresh();CheckViews("legacy layout starts with one tile per reference");
        Check(Data.LeftGaps.Count==0&&Data.Spots.Count==0&&Strip.AtSlot(b)==2,"legacy left order needs no migration");
        string last=Data.Loose.Last();
        var original=Strip.OffsetOf(last);
        var drag=new IconDrag(new[]{a},null);
        drag.AcceptFrame(Data.Boxes[0],null,false);
        drag.Finish(DragDropEffects.Move,null)();
        CheckViews("moving a left item into a frame does not duplicate it");
        Check(Data.LeftGaps.SequenceEqual(new[]{1})&&Strip.EmptySlot(1)&&Strip.AtSlot(b)==2&&
              Strip.OffsetOf(last)==original&&Data.Spots.Count==0,"the hole passes input through and the next column stays fixed");
        var sparse=Encode(Data);
        using(var ms=new MemoryStream(sparse))Data=Read(ms);
        Refresh();
        Check(Encode(Data).SequenceEqual(sparse)&&Strip.EmptySlot(1)&&Strip.AtSlot(b)==2,
            "empty slots round trip without serializing placeholder files");
        Data.DesktopSort=1;Refresh();
        Check(Strip.TileNames().SequenceEqual(Catalog.OrderedLoose())&&!Strip.EmptySlot(1),
            "explicit sort shows a compact view");
        Data.DesktopSort=0;Refresh();
        Check(Strip.EmptySlot(1)&&Strip.AtSlot(b)==2,"manual order restores saved slots after sorting");
        Undo();
        Check(!HasUndo&&Strip.AtSlot(a)==1&&Strip.AtSlot(b)==2&&Data.LeftGaps.Count==0,
            "one undo restores the source icon and its slot");
        Place(new[]{a},Data.Boxes[0]);
        Data.Loose.Add(incoming);Refresh();
        Check(Data.LeftGaps.Count==0&&Strip.AtSlot(incoming)==1&&Strip.AtSlot(b)==2,
            "a new reference fills a vacancy without shifting existing icons");
        Renamed(incoming,renamed);Refresh();
        Check(Strip.AtSlot(renamed)==1&&Strip.AtSlot(b)==2,"renaming a file preserves its cell");
        Renamed(renamed,null);Refresh();
        Check(Strip.EmptySlot(1)&&Strip.AtSlot(b)==2,"deleting a reference leaves a vacancy");
        DropAt(new[]{c},null,b,false);
        Check(Strip.EmptySlot(1)&&Strip.AtSlot(c)==2&&Strip.AtSlot(b)==3,"explicit left reordering honors the insertion point");
        Undo();
        Check(Strip.EmptySlot(1)&&Strip.AtSlot(b)==2&&Strip.AtSlot(c)==3,"undo restores manual order with the vacancy");
        GatherIcons();
        Check(Data.LeftGaps.Count==0&&Strip.AtSlot(b)==1,"gather closes gaps even with no manually positioned icons");
        Undo();Check(Strip.EmptySlot(1)&&Strip.AtSlot(b)==2,"gather with gaps only is reversible");
        int x=screen.Left+PX(8)+Frame.CellWidth/2,y=screen.Top+PX(6)+Frame.CellHeight+Frame.CellHeight/2;
        PlaceOnDesktop(new[]{a},x,y);
        Check(Data.Spots.Count==1&&DesktopGrid.Current().Cells[a].Contains(x,y)&&Strip.AtSlot(b)==2,
            "a placed item lands at the requested hole without moving the next row");
        Data.Loose.Add(incoming);Refresh();
        Check(DesktopGrid.Current().Cells[a].Contains(x,y)&&Strip.AtSlot(b)==2&&Strip.AtSlot(incoming)>Strip.AtSlot(last),
            "new items cannot displace a manually placed icon in a vacancy");
        PlaceOnDesktop(new[]{b},screen.Left+screen.Width/2,screen.Top+screen.Height/2);
        Check(Strip.EmptySlot(2)&&Strip.AtSlot(c)==3&&Data.Spots.Count==2,"left to free desktop preserves later slots");
        CheckViews("sparse left strip and placed columns show every reference exactly once");
        Place(new[]{b},null);
        Check(Strip.AtSlot(b)==2&&Strip.AtSlot(c)==3&&Data.Spots.Count==1,"return to the left uses the first available gap");
        Data.LeftGaps.AddRange(new[]{-1,1,Int32.MaxValue});
        using(var ms=new MemoryStream(Encode(Data)))Data=Read(ms);
        Refresh();
        Check(Data.LeftGaps.SequenceEqual(new[]{1}),"invalid and duplicate saved gaps cannot expand the strip");
        foreach(var f in windows)f.Close();
        windows.Clear();undo.Clear();
    }
    static void CheckTemporaryCell(){
        Data=new Layout{Managed=true,DesktopSize=2};
        var area=Forms.Screen.PrimaryScreen.WorkingArea;
        int width=Frame.CellWidth,step=Frame.CellHeight;
        int x=area.Left+PX(8),y=area.Top+PX(6)+step;
        var home=Path.Combine(Home,"temporary.lnk");
        Data.Loose.AddRange(new[]{Bin,Computer,home});
        Data.LeftGaps.Add(1);
        Data.Spots.Add(new DesktopSpot{File=home,X=x+width+width/2,Y=y+step/2});
        Data.Boxes.Add(new Box{X=x+width,Y=y,W=width,H=step});
        Refresh();CheckViews("obstructed anchor has a free cell on the left");
        var cell=DesktopGrid.Current().Cells[home];
        Check(cell.Left==x&&cell.Top==y,"covered icon temporarily occupies a left vacancy");
        var fresh=Path.Combine(Home,"new-after-obstacle.lnk");
        Data.Loose.Add(fresh);Refresh();CheckViews("new desktop file arrives while anchor obstructed");
        Check(DesktopGrid.Current().Cells[home]==cell&&Strip.EmptySlot(1)&&Strip.AtSlot(fresh)==3,
            "an incoming file leaves temporarily occupied cells undisturbed");
        Data.Boxes.Clear();Refresh();CheckViews("obstruction removed");
        Check(DesktopGrid.Current().Cells[home].Left==x+width&&Strip.AtSlot(fresh)==3,
            "only the obstructed icon returns to its home");
        foreach(var f in windows)f.Close();
        windows.Clear();undo.Clear();
    }
    static void CheckOverflow(){
        Data=new Layout{Managed=true,DesktopSize=2};
        int rows=Math.Max(1,(int)Math.Floor((SystemParameters.WorkArea.Height-6)/Dip(Frame.CellHeight)));
        Data.Loose.AddRange(new[]{Bin,Computer});
        for(int n=2;n<4*rows;n++)Data.Loose.Add(Path.Combine(Home,"base-"+n+".lnk"));
        Refresh();CheckViews("four full columns are visible");
        var starts=Enumerable.Range(0,4).Select(i=>Data.Loose[i*rows]).ToArray();
        var positions=starts.Select(Strip.OffsetOf).ToArray();
        string tail=Path.Combine(Home,"overflow.lnk");
        Data.Loose.Add(tail);Refresh();CheckViews("first scroll row keeps all references");
        Check(starts.Select(Strip.OffsetOf).SequenceEqual(positions),"adding a fifth column worth of data does not move the first four columns");
        Check(Strip.OffsetOf(tail).X==positions[0].X&&Strip.OffsetOf(tail).Y>Strip.OffsetOf(Data.Loose[rows-1]).Y,
            "overflow continues in a row below the four fixed columns");
        Renamed(tail,null);Refresh();CheckViews("return to four columns after deleting the tail");
        Check(starts.Select(Strip.OffsetOf).SequenceEqual(positions),"deleting the overflow tail keeps every column start fixed");
        for(int i=0;i<6;i++)Data.Loose.Add(Path.Combine(Home,"extra-"+i+".lnk"));
        Refresh();CheckViews("two extra rows arranged");
        string extra=Data.Loose[4*rows+4];
        var before=Strip.OffsetOf(extra);
        Renamed(Data.Loose[1+rows],null);Refresh();CheckViews("vacancy inside a scrollable strip");
        Check(Strip.EmptySlot(rows+1)&&Strip.OffsetOf(extra)==before&&starts.Select(Strip.OffsetOf).SequenceEqual(positions),
            "interior gaps do not shift overflow cells or column starts");
        var saved=Encode(Data);
        using(var ms=new MemoryStream(saved))Data=Read(ms);
        Refresh();CheckViews("reload scrollable strip");
        Check(Strip.EmptySlot(rows+1)&&Strip.OffsetOf(extra)==before&&starts.Select(Strip.OffsetOf).SequenceEqual(positions),
            "overflow and visible gaps survive reload");
        var point=Strip.ScrollToEmptyCell(rows+1);
        var source=Data.Loose[3];
        PlaceOnDesktop(new[]{source},(int)point.X,(int)point.Y);
        CheckViews("drop into the second column while scrolled");
        Check(Strip.AtSlot(source)==rows+1&&Strip.EmptySlot(3)&&Data.Spots.Count==0,
            "moving an existing icon into a scrolled vacancy leaves only its own gap");
        var incoming=Path.Combine(Home,"incoming-overflow.lnk");
        Renamed(extra,null);Refresh();CheckViews("trim last scroll row");
        string outside=Data.Loose.Last();
        int outsideIndex=Strip.AtSlot(outside);
        // Keep the row long enough to expose the second overflow vacancy.
        Data.Loose.Add(Path.Combine(Home,"replacement.lnk"));Refresh();CheckViews("new icon uses an earlier hole");
        point=Strip.ScrollToEmptyCell(4*rows+4,true);
        PlaceOnDesktop(new[]{incoming},(int)point.X,(int)point.Y);
        CheckViews("incoming icon dropped over a scrolled vacancy");
        Check(Strip.AtSlot(incoming)==4*rows+4&&Strip.AtSlot(outside)==outsideIndex&&Data.Spots.Count==0,
            "overflow vacancy accepts a new file without moving the last icon");
        foreach(var f in windows)f.Close();
        windows.Clear();undo.Clear();
    }
    internal static void CheckPositions(){
        Testing=true;ui=Dispatcher.CurrentDispatcher;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.GridCheck."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desk"),Path.Combine(Home,"Public")};
        GridMath();CheckGaps();CheckTemporaryCell();CheckOverflow();
        Data=new Layout{Hover=true,Locked=true,ClearPanel=true,Borderless=true,DropBar=false,Managed=true};
        SetRendering(true);
        string first=Path.Combine(Home,"example-a.lnk"),second=Path.Combine(Home,"example-b.lnk");
        var origin=new Box{X=0,Y=0,W=PX(230),H=PX(198),Glyph=3,Tint=2,Fold=false,Locked=true};
        origin.Items.AddRange(new[]{first,second});Data.Boxes.Add(origin);
        Data.Loose.AddRange(new[]{Bin,Computer});Refresh();
        var screen=Forms.Screen.PrimaryScreen.WorkingArea;
        int x=screen.Left+screen.Width*2/3,y=screen.Top+screen.Height/2;
        var drag=new IconDrag(new[]{first,second},origin);
        var payload=drag.Payload();
        var effects=DragDropEffects.Move|DragDropEffects.Link|DragDropEffects.Copy;
        using(var pad=DesktopDrop.Preview(screen,drag.DesktopMatch,drag.AcceptDesktop)){
            Check(pad.Probe(payload,effects,x,y,false)==DragDropEffects.Move&&Data.Spots.Count==0,"desktop hover does not modify data");
            var accepted=pad.Probe(payload,effects,x,y,true);
            Check(accepted==DragDropEffects.Move&&Data.Spots.Count==0,"only a verified drop can schedule work");
            var action=drag.Finish(accepted,null);
            Check(action!=null&&undo.Count==0,"defer until native drop surfaces are gone");
            action();action();
        }
        Check(origin.Items.Count==0&&Data.Loose.Count==4&&Data.Spots.Count==2&&undo.Count==1,"two icons from a locked clear frame to the desktop in one step");
        var a=Data.Spots[0];var b=Data.Spots[1];
        Check(Math.Abs(a.X-x)<=Frame.CellWidth&&Math.Abs(a.Y-y)<=Frame.CellHeight&&
            (a.X!=b.X||a.Y!=b.Y),"drop lands near cursor, second icon avoids first");
        CheckViews("exactly one visible tile for every reference");
        var saved=Encode(Data);
        using(var stream=new MemoryStream(saved))Data=Read(stream);
        Refresh();
        Check(Encode(Data).SequenceEqual(saved)&&Data.Spots[0].File==first,"XML reload retains grid positions");
        CheckViews("left strip and separate columns survive reload");
        var next=new IconDrag(new[]{first},null);
        next.AcceptFrame(null,first,false,new Point(a.X,a.Y));
        next.Finish(DragDropEffects.Move,null)();
        Check(undo.Count==1&&Encode(Data).SequenceEqual(saved),"dropping a placed icon on itself keeps it in place");
        var reposition=new IconDrag(new[]{first},null);
        reposition.AcceptFrame(null,second,false,new Point(b.X,b.Y));
        reposition.Finish(DragDropEffects.Move,null)();
        Check(Data.Spots.Count==2&&Data.Loose.Count==4&&undo.Count==2,"dropping on a placed icon never sends the source to the left strip");
        Check(Data.Spots[0].File==second&&Data.Spots[1].File==first&&Data.Spots[1].X==b.X&&Data.Spots[1].Y==b.Y,
            "two placed icons exchange their occupied cells");
        Undo();
        Check(Data.Spots.Count==2&&Data.Spots[0].X==a.X&&Data.Spots[0].Y==a.Y,"undo reposition restores desktop cell");
        string old=Data.Spots[0].File,renamed=Path.Combine(Home,"new.lnk");
        Renamed(old,renamed);Refresh();
        Check(Data.Spots[0].File==renamed&&Data.Loose.Contains(renamed)&&!Data.Loose.Contains(old),"rename follows the reference in position metadata");
        var back=new IconDrag(new[]{renamed},null);
        back.AcceptFrame(Data.Boxes[0],null,false);back.Finish(DragDropEffects.Move,null)();
        Check(Data.Spots.Count==1&&Data.Boxes[0].Items.SequenceEqual(new[]{renamed}),"placed icon back into a locked transparent frame");
        CheckViews("moving into a frame removes the placed tile");
        Undo();Check(Data.Spots.Count==2&&Data.Loose.Contains(renamed),"undo returns the renamed item and position together");
        foreach(int size in new[]{0,1,2}){
            Data.DesktopSize=size;Refresh();CheckViews("resize preserves every desktop reference at size "+size);
        }
        GatherIcons();Check(Data.Spots.Count==0&&windows.Count(f=>f.Model==null)==1,"collect all placed icons without extra windows");
        Undo();Check(Data.Spots.Count==2,"collecting icons is reversible");
        Data.Managed=false;Refresh();
        var before=Encode(Data);
        PlaceOnDesktop(new[]{Bin},x,y);
        Check(windows.All(f=>f.Model!=null)&&before.SequenceEqual(Encode(Data)),"native shell mode never consumes a managed desktop drop");
        Data.Managed=true;Refresh();CheckViews("re-enabling desktop management recovers saved positions");
        Data.Spots.Add(new DesktopSpot{File=renamed});Data.Spots.Add(new DesktopSpot{File="unrelated"});
        Normalize();Check(Data.Spots.Count==2,"remove stale or duplicate metadata");
        Data.Loose.Remove(renamed);Refresh();
        Check(!Data.Spots.Any(s=>s.File==renamed),"deleting a reference removes orphaned placement");
        foreach(var f in windows)f.Close();
        Check(!Directory.Exists(Home),"no disk changes, no personal layout");
        Console.WriteLine("COMPLETE "+assertions);
    }
}
