using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed partial class Frame {
    // Only measured during a navigation command. Text headings, empty slots
    // and the placeholder for an empty folder are not keyboard destinations.
    struct FileCell {
        internal Frame Window;
        internal string Path;
        internal double X,Y,Width,Height,Viewport;
        internal bool InView;
    }
    void MeasureFileCells(List<FileCell> result){
        if(Folded||tiles.Children.Count==0)return;
        if(!tiles.IsArrangeValid)UpdateLayout();
        var at=viewer.TranslatePoint(new Point(),this);
        if(Loose){
            // The independent icon windows share one coordinate system.
            at.Offset(Left,Top);
        }
        foreach(FrameworkElement tile in tiles.Children){
            string file=tile.Tag as string;
            if(file==null||tile.ActualWidth<1||tile.ActualHeight<1)continue;
            var pos=tile.TranslatePoint(new Point(),viewer);
            result.Add(new FileCell{
                Window=this,Path=file,Width=tile.ActualWidth,Height=tile.ActualHeight,
                X=at.X+pos.X+tile.ActualWidth/2,Y=at.Y+pos.Y+tile.ActualHeight/2,
                Viewport=viewer.ActualHeight,
                InView=pos.Y+tile.ActualHeight>0&&pos.Y<viewer.ActualHeight
            });
        }
    }

    string DirectionTarget(string[] order,int index,Key key){
        bool horizontal=key==Key.Left||key==Key.Right;
        bool paging=key==Key.PageUp||key==Key.PageDown;
        int sign=key==Key.Left||key==Key.Up||key==Key.PageUp?-1:1;
        // The regular frame wraps horizontally in its sorted order. A loose
        // desktop instead follows the actual geometry of independent windows.
        if(!Loose&&(horizontal||ListMode&&!paging)){
            int next=index+sign;
            return next<0||next>=order.Length?null:order[next];
        }
        var cells=new List<FileCell>();
        if(Loose){
            foreach(var window in Desk.IconFrames())window.MeasureFileCells(cells);
        }else MeasureFileCells(cells);
        int source=cells.FindIndex(c=>Desk.Eq(c.Path,order[index]));
        if(source<0)return null;
        var from=cells[source];
        string best=null;
        double bestScore=Double.PositiveInfinity;
        bool aligned=false;
        foreach(var cell in cells){
            if(cell.Window!=from.Window&&!cell.InView)continue;
            double dx=cell.X-from.X,dy=cell.Y-from.Y;
            double advance=(horizontal?dx:dy)*sign;
            if(advance<.45*(horizontal?from.Width:from.Height))continue;
            double across=Math.Abs(horizontal?dy:dx);
            bool sameLine=across<.5*(horizontal?from.Height:from.Width);
            if(Loose&&aligned&&!sameLine)continue;
            if(paging)advance-=Math.Max(from.Height,from.Viewport-from.Height);
            // A sparse desktop skips holes in the same row/column first.
            // A partial row in a frame uses its closest available neighbour.
            double score=advance*advance+across*across;
            if(best!=null&&score>=bestScore&&!(Loose&&sameLine&&!aligned))continue;
            best=cell.Path;bestScore=score;aligned=sameLine;
        }
        if(best!=null||Loose)return best;

        // The next WPF page has no visual children yet. Keep the column when
        // crossing the 96-item boundary and clamp to a short final row.
        int start=page*PageSize;
        int column=cells.Count(c=>Math.Abs(c.Y-from.Y)<.5*from.Height&&c.X<from.X-.5*from.Width);
        if(sign>0){
            int next=start+PageSize;
            if(next>=order.Length)return null;
            int end=Math.Min(next+column,order.Length-1);
            if(Model.Dates&&end>next){
                var period=Catalog.Period(Catalog.Time(Model,order[next]));
                for(int i=next+1;i<=end;i++)
                    if(Catalog.Period(Catalog.Time(Model,order[i]))!=period)return order[i-1];
            }
            return order[end];
        }
        if(start==0)return null;
        int columns=ListMode?1:Math.Max(1,(int)Math.Round((Width-viewer.Margin.Left-viewer.Margin.Right-1.5)/from.Width));
        int items=PageSize;
        if(Model.Dates&&columns>1){
            // A group heading starts a new grid row. Count only the final
            // group on the previous page, never all files in the directory.
            var period=Catalog.Period(Catalog.Time(Model,order[start-1]));
            items=1;
            while(items<PageSize&&Catalog.Period(Catalog.Time(Model,order[start-1-items]))==period)items++;
        }
        int lastRow=1+(items-1)%columns;
        return order[start-lastRow+Math.Min(column,lastRow-1)];
    }

    internal bool NavigateFiles(Key key,ModifierKeys mods){
        if(Folded||(mods&~(ModifierKeys.Shift|ModifierKeys.Control))!=0)return false;
        bool toggle=key==Key.Space&&mods==ModifierKeys.Control;
        bool space=key==Key.Space&&(toggle||mods==ModifierKeys.None||mods==ModifierKeys.Shift);
        if(!space&&key!=Key.Left&&key!=Key.Right&&key!=Key.Up&&key!=Key.Down&&
            key!=Key.Home&&key!=Key.End&&key!=Key.PageUp&&key!=Key.PageDown)return false;
        var order=CommandOrder();
        if(order.Length==0)return false;
        var owner=PrefixOwner();
        // While typing "My Folder", let TextInput receive the separator.
        if(space&&mods==ModifierKeys.None&&owner.InPrefix(CommandCursor,Environment.TickCount))return false;
        owner.filePrefix=null;
        string cursor=CommandCursor;
        int index=Array.FindIndex(order,p=>Desk.Eq(p,cursor));
        string next;
        if(key==Key.Home)next=order[0];
        else if(key==Key.End)next=order[order.Length-1];
        else if(index<0||!Loose&&index/PageSize!=page)
            next=order[Loose?0:Math.Min(page*PageSize,order.Length-1)];
        else if(space)next=order[index];
        else next=DirectionTarget(order,index,key);
        if(next!=null)MoveCommandCursor(next,mods,toggle);
        return true;
    }

    // The main icon strip shares the brief typing buffer with any floating
    // desktop columns. Each regular frame has its own buffer. No idle timer.
    string filePrefix,prefixDestination;
    int prefixTime;
    bool InPrefix(string cursor,int timestamp){
        return filePrefix!=null&&Desk.Eq(prefixDestination,cursor)&&unchecked((uint)(timestamp-prefixTime))<=1000u;
    }
    Frame PrefixOwner(){
        return Loose&&Placed?Desk.IconFrames().FirstOrDefault(f=>!f.Placed)??this:this;
    }
    static string MatchPrefix(string[] files,string prefix,int start){
        for(int i=0;i<files.Length;i++){
            string file=files[(start+i)%files.Length];
            if(Desk.Display(file).StartsWith(prefix,StringComparison.CurrentCultureIgnoreCase)||
               Desk.Label(file).StartsWith(prefix,StringComparison.CurrentCultureIgnoreCase))return file;
        }
        return null;
    }
    internal bool TypeToSelect(string text,int timestamp){
        if(Folded||String.IsNullOrEmpty(text)||text.Length>255||text.Any(Char.IsControl))return false;
        var owner=PrefixOwner();
        string cursor=CommandCursor;
        bool recent=owner.InPrefix(cursor,timestamp);
        if(!recent&&String.IsNullOrWhiteSpace(text))return false;
        var order=CommandOrder();
        if(order.Length==0)return false;
        int index=Array.FindIndex(order,p=>Desk.Eq(p,cursor));
        bool extend=recent&&!String.Equals(owner.filePrefix,text,StringComparison.CurrentCultureIgnoreCase);
        string prefix=extend?owner.filePrefix+text:text;
        string file=MatchPrefix(order,prefix,extend&&index>=0?index:index+1);
        if(file==null&&extend){
            prefix=text;file=MatchPrefix(order,prefix,index+1);
        }
        owner.filePrefix=file==null?null:prefix;
        owner.prefixDestination=file;owner.prefixTime=timestamp;
        if(file!=null)MoveCommandCursor(file,ModifierKeys.None,false);
        return true;
    }
}
