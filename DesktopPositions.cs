using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Serialization;
using Forms=System.Windows.Forms;
using Rectangle=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;

// Only manually placed icons need coordinates. Layout.Loose remains the single
// list of desktop references, including those whose monitor is disconnected.
public sealed class DesktopSpot {
    [XmlAttribute] public string File;
    [XmlAttribute] public int X,Y;
}
internal sealed class IconColumn {
    internal int X,Y,Width,Step;
    internal string[] Slots;
}
internal sealed class DesktopGrid {
    internal readonly Dictionary<string,Rectangle> Cells=new Dictionary<string,Rectangle>(StringComparer.OrdinalIgnoreCase);
    internal readonly List<IconColumn> Columns=new List<IconColumn>();

    // Work in physical pixels, including negative monitor origins. Avoid
    // requiring a screen-sized WPF surface for a handful of placed icons.
    internal static DesktopGrid Resolve(Layout data,Rectangle[] screens,Rectangle[] blocked,int width,int step,int padX,int padY){
        var plan=new DesktopGrid();
        if(!data.Managed||data.Spots.Count==0||screens.Length==0)return plan;
        int auto=Math.Max(0,data.Loose.Count-data.Spots.Count);
        int rows=Math.Max(1,(screens[0].Height-padY)/step);
        var slots=new List<Rectangle>();
        var unique=new HashSet<Rectangle>();
        for(int order=0;order<screens.Length;order++){
            var area=screens[order];int start=area.Left+padX;
            for(int x=start;x+width<=area.Right;x+=width){
                for(int y=area.Top+padY;y+step<=area.Bottom;y+=step){
                    var cell=new Rectangle(x,y,width,step);
                    if(!unique.Add(cell)||blocked.Any(b=>b.IntersectsWith(cell)))continue;
                    slots.Add(cell);
                }
            }
        }
        // Reserve only the occupied cells, including any overflow returned to
        // the left list. The empty tail of a partial column is a real target.
        int reserved=0;
        while(reserved<Math.Min(4*rows,auto)){
            reserved=Math.Min(4*rows,auto);
            slots.RemoveAll(delegate(Rectangle cell){
                if(!screens[0].Contains(cell))return false;
                int col=(cell.Left-screens[0].Left-padX)/width;
                int row=(cell.Top-screens[0].Top-padY)/step;
                return col>=0&&col<4&&row>=0&&col*rows+row<reserved;
            });
            auto=Math.Max(auto,data.Loose.Count-slots.Count);
        }
        foreach(var spot in data.Spots){
            if(slots.Count==0)break;
            if(spot==null||String.IsNullOrEmpty(spot.File)||plan.Cells.ContainsKey(spot.File))continue;
            int nearest=0;double best=Double.PositiveInfinity;
            var preferred=screens.FirstOrDefault(a=>a.Contains(spot.X,spot.Y));
            for(int i=0;i<slots.Count;i++){
                var r=slots[i];
                double dx=(double)r.Left+width/2-spot.X,dy=(double)r.Top+step/2-spot.Y;
                double distance=dx*dx+dy*dy;
                if(!preferred.IsEmpty&&!preferred.Contains(r))distance+=1e15;
                if(distance<best){nearest=i;best=distance;}
                if(distance==0)break;
            }
            plan.Cells.Add(spot.File,slots[nearest]);slots.RemoveAt(nearest);
        }
        // Use a narrow transparent column only for occupied cells. Break up
        // wide gaps so no window spans the distance between two monitors.
        foreach(var screen in screens){
            var cells=plan.Cells.Where(p=>screen.Contains(p.Value));
            foreach(var group in cells.GroupBy(p=>p.Value.X)){
                IconColumn column=null;
                foreach(var item in group.OrderBy(p=>p.Value.Y)){
                    int offset=column==null?0:(item.Value.Y-column.Y)/step;
                    if(column==null||offset>=column.Slots.Length+3){
                        column=new IconColumn{X=item.Value.X,Y=item.Value.Y,Width=width,Step=step,Slots=new[]{item.Key}};
                        plan.Columns.Add(column);
                    }else{
                        Array.Resize(ref column.Slots,offset+1);column.Slots[offset]=item.Key;
                    }
                }
            }
        }
        return plan;
    }
    internal static DesktopGrid Current(){
        var d=Desk.Data;
        if(!d.Managed||d.Spots.Count==0)return new DesktopGrid();
        var work=Forms.Screen.AllScreens.OrderByDescending(s=>s.Primary).Select(s=>s.WorkingArea).Distinct().ToArray();
        var blocked=d.Boxes.Select(Desk.DesktopObstacle).ToList();
        var meter=Desk.MonitorSlot();
        if(meter!=null)blocked.Add(new Rectangle(meter.X,meter.Y,meter.W,meter.H));
        return Resolve(d,work,blocked.ToArray(),Frame.CellWidth,Frame.CellHeight,Desk.PX(8),Desk.PX(6));
    }
}
internal static partial class Desk {
    internal static Rectangle DesktopObstacle(Box b){
        if(!Testing){
            var frame=windows.FirstOrDefault(f=>f.Model==b);
            if(frame!=null&&!Double.IsNaN(frame.Left)&&!Double.IsNaN(frame.Top)&&frame.Width>0&&frame.Height>0)
                return new Rectangle(PX(frame.Left),PX(frame.Top),PX(frame.Width),PX(frame.Height));
        }
        return new Rectangle(b.X,b.Y,b.W,b.Fold?PX(36):b.H);
    }
    internal static void ReflowDesktop(){
        if(Closing||!Data.Managed||Data.Spots.Count==0||Dragging!=null)return;
        DesktopWindows();
        foreach(var f in windows)if(f.Model==null)f.Build();
        if(!Hidden&&!Testing){
            foreach(var f in windows)if(f.Model==null&&!f.IsVisible)f.Show();
            Order();
        }
    }
    static void TrimSpots(){
        if(Data.Spots.Count==0)return;
        var available=new HashSet<string>(Data.Loose,Compare);
        Data.Spots.RemoveAll(s=>s==null||String.IsNullOrWhiteSpace(s.File)||!available.Remove(s.File));
    }
    static void DesktopWindows(){
        if(!Data.Managed)return;
        var left=windows.FirstOrDefault(f=>f.Model==null&&!f.Placed);
        if(left==null){left=new Frame(null);windows.Add(left);}
        var plan=DesktopGrid.Current();
        left.Excluded=plan.Cells.Count==0?null:new HashSet<string>(plan.Cells.Keys,Compare);
        var old=windows.Where(f=>f.Placed).ToArray();
        int count=0;
        foreach(var column in plan.Columns){
            Frame f;
            if(count<old.Length)f=old[count];
            else{f=new Frame(null);windows.Add(f);}
            f.Positioned=column;count++;
        }
        for(int i=count;i<old.Length;i++){windows.Remove(old[i]);old[i].Close();}
    }
    internal static void PlaceOnDesktop(string[] items,int x,int y){
        if(!Data.Managed||items==null||items.Length==0)return;
        Place(items,null,-1,true,new Pixel(x,y));
    }
    internal static bool SwapDesktopIcons(string source,string hit){
        if(!Data.Managed||Eq(source,hit))return false;
        var from=Data.Spots.FirstOrDefault(p=>Eq(p.File,source));
        var to=Data.Spots.FirstOrDefault(p=>Eq(p.File,hit));
        if(from==null||to==null)return false;
        Snapshot();
        // Keep allocation order and anchors intact even when a monitor was
        // removed or a frame temporarily obstructs one of the saved cells.
        var original=to.File;to.File=from.File;from.File=original;
        Refresh();
        return true;
    }
    static void UpdateSpots(List<string> files,Pixel? point){
        var set=new HashSet<string>(files,Compare);
        Data.Spots.RemoveAll(p=>set.Contains(p.File));
        if(!point.HasValue||!Data.Managed)return;
        int first=Data.Spots.Count;
        foreach(var path in files)Data.Spots.Add(new DesktopSpot{File=path,X=point.Value.X,Y=point.Value.Y});
        var layout=DesktopGrid.Current();
        for(int i=Data.Spots.Count-1;i>=first;i--){
            var spot=Data.Spots[i];Rectangle cell;
            if(!layout.Cells.TryGetValue(spot.File,out cell)){Data.Spots.RemoveAt(i);continue;}
            spot.X=cell.Left+cell.Width/2;spot.Y=cell.Top+cell.Height/2;
        }
    }
    internal static void GatherIcons(){
        if(Data.Spots.Count==0)return;
        Snapshot();Data.Spots.Clear();Refresh();Hub.Reload();
    }
}

internal sealed partial class Frame {
    internal IconColumn Positioned;
    internal HashSet<string> Excluded;
    internal bool Placed {get{return Loose&&Positioned!=null;}}
    internal static int CellWidth {get{return Math.Max(1,Desk.PX(LooseCols[Desk.Data.DesktopSize]));}}
    internal static int CellHeight {get{return Math.Max(1,Desk.PX(LooseRows[Desk.Data.DesktopSize]));}}
    List<string> DesktopPaths(){
        if(Placed)return Positioned.Slots.Where(p=>p!=null).ToList();
        var paths=Catalog.OrderedLoose();
        if(Excluded!=null)paths.RemoveAll(Excluded.Contains);
        return paths;
    }
    void FitColumn(){
        Left=Desk.Dip(Positioned.X);Top=Desk.Dip(Positioned.Y);
        Width=Desk.Dip(Positioned.Width);Height=Desk.Dip(Positioned.Slots.Length*Positioned.Step);
    }
    void BuildColumn(){
        var column=Positioned;
        tiles.Width=Width;tiles.Height=Height;
        tiles.Orientation=Orientation.Vertical;
        tiles.ItemWidth=Width;tiles.ItemHeight=Desk.Dip(column.Step);
        tiles.HorizontalAlignment=HorizontalAlignment.Left;
        viewer.Margin=new Thickness(0);viewer.ScrollToTop();
        foreach(string file in column.Slots)
            tiles.Children.Add(file==null?new Border{IsHitTestVisible=false}:Tile(file));
        ScheduleImages();
    }
}
