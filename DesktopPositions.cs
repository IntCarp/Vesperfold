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
// Left slots run down a column before continuing at the top of the next one.
// The saved indices refer to the manual order. Sorting is a temporary dense
// view, so returning to manual order also brings back the empty slots.
internal static class DesktopStrip {
    static readonly StringComparer Compare=StringComparer.OrdinalIgnoreCase;
    internal static int Gaps(Layout d){return d.DesktopSort==0?d.LeftGaps.Count:0;}
    static HashSet<string> Floating(Layout d){
        return new HashSet<string>(d.Spots.Where(s=>s!=null).Select(s=>s.File),Compare);
    }
    static void Trim(Layout d,int count){
        if(d.LeftGaps.Count==0)return;
        // A damaged layout must not be able to allocate arbitrarily many
        // invisible WPF elements. Ignore duplicate, negative and trailing gaps.
        var valid=new List<int>();
        foreach(int n in d.LeftGaps.Where(n=>n>=0).Distinct().OrderBy(n=>n).Take(4096)){
            if(n>=count+valid.Count)break;
            valid.Add(n);
        }
        d.LeftGaps=valid;
    }
    internal static void Remember(Layout d){
        if(d.PreviousLeft!=null)return;
        var floating=Floating(d);
        d.PreviousLeft=d.Loose.Where(p=>!floating.Contains(p)).ToList();
        Trim(d,d.PreviousLeft.Count);
    }
    // An explicitly positioned desktop icon may itself occupy a gap in
    // the strip. A new or returned file must not displace that icon.
    static HashSet<int> Reserved(Layout d,HashSet<string> floating){
        var reserved=new HashSet<int>();
        if(d.Spots.Count==0||d!=Desk.Data||!d.Managed)return reserved;
        var work=Forms.Screen.PrimaryScreen.WorkingArea;
        int width=Frame.CellWidth,step=Frame.CellHeight;
        int rows=Math.Max(1,(work.Height-Desk.PX(6))/step);
        foreach(var s in Desk.OccupiedPoints(floating)){
            if(!work.Contains(s.X,s.Y))continue;
            int x=s.X-work.Left-Desk.PX(8),y=s.Y-work.Top-Desk.PX(6);
            if(x<0||y<0||x/width>=4||y/step>=rows)continue;
            reserved.Add((x/width)*rows+y/step);
        }
        return reserved;
    }
    internal static void Sync(Layout d,bool reorder=false,int dropSlot=-1,HashSet<string> dropped=null){
        if(d.PreviousLeft==null){Remember(d);return;}
        var floating=Floating(d);
        var files=d.Loose.Where(p=>!floating.Contains(p)).ToList();
        var old=d.PreviousLeft;
        if(dropSlot<0&&old.SequenceEqual(files,Compare))return;
        var known=new HashSet<string>(old,Compare);
        if(dropSlot>=0)known.ExceptWith(dropped);
        var incoming=files.Where(p=>!known.Contains(p)).ToList();
        var occupied=incoming.Count==0?new HashSet<int>():Reserved(d,floating);
        var slots=new string[old.Count+d.LeftGaps.Count+incoming.Count+occupied.Count];
        var remaining=new HashSet<string>(files,Compare);
        if(dropSlot>=0)remaining.ExceptWith(dropped);
        int index=0,gap=0;
        foreach(string file in old){
            while(gap<d.LeftGaps.Count&&d.LeftGaps[gap]==index){gap++;index++;}
            if(remaining.Remove(file))slots[index]=file;
            index++;
        }
        int next=0;
        foreach(string file in incoming){
            if(dropSlot>=0&&dropped.Contains(file)){
                slots[dropSlot]=file;dropSlot=-1;continue;
            }
            while(slots[next]!=null||occupied.Contains(next))next++;
            slots[next++]=file;
        }
        // Explicit insertion/reordering has already arranged Loose. For
        // ordinary additions fill vacancies without shifting other files.
        if(!reorder&&incoming.Count!=0){
            var arranged=slots.Where(p=>p!=null).ToList();
            if(arranged.Count==files.Count){
                files=arranged;
                int i=0;
                for(int n=0;n<d.Loose.Count;n++)if(!floating.Contains(d.Loose[n]))d.Loose[n]=files[i++];
            }
        }
        d.LeftGaps.Clear();
        int last=Array.FindLastIndex(slots,p=>p!=null);
        for(int n=0;n<last&&d.LeftGaps.Count<4096;n++)if(slots[n]==null)d.LeftGaps.Add(n);
        d.PreviousLeft=files;
    }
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
    internal static DesktopGrid Resolve(Layout data,Rectangle[] screens,Rectangle[] blocked,int width,int step,int padX,int padY,int savedCount=Int32.MaxValue){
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
        var gaps=DesktopStrip.Gaps(data)==0?new HashSet<int>():new HashSet<int>(data.LeftGaps);
        while(true){
            int span=auto+gaps.Count;
            // Once scrolling starts, any visible row may pass over a vacancy.
            bool scrolling=span>4*rows;
            slots.RemoveAll(delegate(Rectangle cell){
                if(!screens[0].Contains(cell))return false;
                int col=(cell.Left-screens[0].Left-padX)/width;
                int row=(cell.Top-screens[0].Top-padY)/step;
                int index=col*rows+row;
                return col>=0&&col<4&&row>=0&&(scrolling||(index<span&&!gaps.Contains(index)));
            });
            int required=data.Loose.Count-slots.Count;
            if(scrolling||required<=auto)break;
            auto=required;
        }
        // Reserve existing anchors before an obstructed or disconnected icon
        // can borrow a neighbour's cell. After a grid resize, exact centres
        // win first, then cells that still contain a saved point.
        int saved=Math.Min(savedCount,data.Spots.Count);
        for(int pass=0;pass<2&&plan.Cells.Count<saved;pass++){
            for(int n=0;n<saved&&slots.Count>0;n++){
                var spot=data.Spots[n];
                if(spot==null||String.IsNullOrEmpty(spot.File)||plan.Cells.ContainsKey(spot.File))continue;
                for(int i=0;i<slots.Count;i++){
                    var r=slots[i];
                    bool match=pass==0?r.Left+width/2==spot.X&&r.Top+step/2==spot.Y:r.Contains(spot.X,spot.Y);
                    if(!match)continue;
                    plan.Cells.Add(spot.File,r);slots.RemoveAt(i);break;
                }
            }
        }
        // Saved fallbacks precede newly appended drop points in list order.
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
    internal static DesktopGrid Current(int savedCount=Int32.MaxValue){
        var d=Desk.Data;
        if(!d.Managed||d.Spots.Count==0)return new DesktopGrid();
        var work=Forms.Screen.AllScreens.OrderByDescending(s=>s.Primary).Select(s=>s.WorkingArea).Distinct().ToArray();
        var blocked=d.Boxes.Select(Desk.DesktopObstacle).ToList();
        var meter=Desk.MonitorSlot();
        if(meter!=null)blocked.Add(new Rectangle(meter.X,meter.Y,meter.W,meter.H));
        return Resolve(d,work,blocked.ToArray(),Frame.CellWidth,Frame.CellHeight,Desk.PX(8),Desk.PX(6),savedCount);
    }
}
internal static partial class Desk {
    // Reserve the anchor as well as the cell actually displayed while a
    // frame covers it. Only consulted when files join the left strip.
    internal static IEnumerable<Pixel> OccupiedPoints(HashSet<string> floating){
        foreach(var s in Data.Spots)yield return new Pixel(s.X,s.Y);
        foreach(var window in windows){
            var column=window.Positioned;
            if(column==null)continue;
            for(int i=0;i<column.Slots.Length;i++){
                var file=column.Slots[i];
                if(file!=null&&floating.Contains(file))
                    yield return new Pixel(column.X+column.Width/2,column.Y+i*column.Step+column.Step/2);
            }
        }
    }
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
        SnapshotIcons();
        // Keep allocation order and anchors intact even when a monitor was
        // removed or a frame temporarily obstructs one of the saved cells.
        var original=to.File;to.File=from.File;from.File=original;
        Refresh();
        return true;
    }
    static void UpdateSpots(List<string> files,Pixel? point,bool reorder){
        var set=new HashSet<string>(files,Compare);
        Data.Spots.RemoveAll(p=>set.Contains(p.File));
        if(!point.HasValue||!Data.Managed){DesktopStrip.Sync(Data,reorder);return;}
        if(DesktopStrip.Gaps(Data)>0){
            var left=windows.FirstOrDefault(f=>f.Model==null&&!f.Placed);
            int slot=left==null?-1:left.ScrolledGap(point.Value.X,point.Value.Y);
            if(slot>=0){DesktopStrip.Sync(Data,false,slot,set);return;}
        }
        int first=Data.Spots.Count;
        foreach(var path in files)Data.Spots.Add(new DesktopSpot{File=path,X=point.Value.X,Y=point.Value.Y});
        DesktopStrip.Sync(Data);
        var layout=DesktopGrid.Current(first);
        for(int i=Data.Spots.Count-1;i>=first;i--){
            var spot=Data.Spots[i];Rectangle cell;
            if(!layout.Cells.TryGetValue(spot.File,out cell)){Data.Spots.RemoveAt(i);continue;}
            spot.X=cell.Left+cell.Width/2;spot.Y=cell.Top+cell.Height/2;
        }
    }
    internal static void GatherIcons(){
        if(Data.Spots.Count==0&&Data.LeftGaps.Count==0)return;
        SnapshotIcons();Data.Spots.Clear();Data.LeftGaps.Clear();Data.PreviousLeft=null;Refresh();Hub.Reload();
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
        if(Desk.Data.DesktopSort==0&&Desk.Data.Spots.Count>(Excluded==null?0:Excluded.Count)){
            var floating=new HashSet<string>(Desk.Data.Spots.Select(p=>p.File),StringComparer.OrdinalIgnoreCase);
            paths=paths.OrderBy(p=>floating.Contains(p)).ToList();
        }
        return paths;
    }
    // A floating window would be fixed on screen while this cell scrolls
    // away. A drop into an actual scrollable gap belongs to the strip.
    internal int ScrolledGap(int x,int y){
        if(!IsVisible||viewer.ScrollableHeight<1||tiles.VisibleRows<1)return -1;
        var p=new Point(x,y);
        if(!new Rect(viewer.RenderSize).Contains(viewer.PointFromScreen(p)))return -1;
        var at=tiles.PointFromScreen(p);
        int col=(int)Math.Floor(at.X/Column),row=(int)Math.Floor(at.Y/Row);
        int rows=tiles.VisibleRows,cols=tiles.VisibleColumns;
        if(row<0||col<0||col>=cols)return -1;
        int slot=row<rows?col*rows+row:row*cols+col;
        return Desk.Data.LeftGaps.BinarySearch(slot)>=0?slot:-1;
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
