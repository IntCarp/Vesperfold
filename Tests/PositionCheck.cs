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
        var tail=new Layout();
        tail.Loose.AddRange(new[]{Computer,Bin,"new"});
        tail.Spots.Add(new DesktopSpot{File="new",X=58,Y=615});
        var free=DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9);
        Check(free.Cells["new"].Contains(58,615),"unused cells below the first two icons stay available");
        tail.Spots[0].Y=64;
        Check(!DesktopGrid.Resolve(tail,new[]{a},new Rectangle[0],124,146,12,9).Cells["new"].Contains(58,64),"existing icon blocks a new drop");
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
    internal static void CheckPositions(){
        Testing=true;ui=Dispatcher.CurrentDispatcher;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.GridCheck."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desk"),Path.Combine(Home,"Public")};
        GridMath();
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
