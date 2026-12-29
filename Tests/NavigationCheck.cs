using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal static class NavigationCheck {
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{Desk.CheckNavigation();return 0;}
        catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}
internal sealed partial class Frame {
    internal bool PasteActive(){return root.Background!=null&&pasteSurface;}
    internal System.Drawing.Rectangle BandArea(string file){
        var tile=tiles.Children.OfType<Border>().Single(b=>(b.Tag as string)==file);
        var center=tile.PointToScreen(new Point(tile.ActualWidth/2,tile.ActualHeight/2));
        return new System.Drawing.Rectangle((int)center.X,(int)center.Y,2,2);
    }
    internal string[] NavSelected(){return Selection();}
    internal Action NavCompletion(string path){
        int selection=selectionVersion,focus=focusVersion;
        return delegate{CompleteFileResults(new[]{path},selection,focus,false);};
    }
    internal void NavClear(){ClearFiles();}
    internal int NavPage {get{return page;}}
    internal double NavScroll {get{return viewer.VerticalOffset;}}
    internal double NavLimit {get{return viewer.ScrollableHeight;}}
    internal bool WaitForBandScroll(){
        var waiting=new DispatcherFrame();
        var deadline=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        deadline.Tick+=delegate{waiting.Continue=false;};
        double start=viewer.VerticalOffset;
        ScrollChangedEventHandler changed=delegate{if(viewer.VerticalOffset!=start)waiting.Continue=false;};
        viewer.ScrollChanged+=changed;
        try{deadline.Start();Dispatcher.PushFrame(waiting);}
        finally{deadline.Stop();viewer.ScrollChanged-=changed;}
        return start!=viewer.VerticalOffset;
    }
    internal System.Drawing.Rectangle NavViewport(){
        var p=viewer.PointToScreen(new Point());
        var q=viewer.PointToScreen(new Point(viewer.ActualWidth,viewer.ActualHeight));
        return System.Drawing.Rectangle.FromLTRB((int)Math.Round(p.X),(int)Math.Round(p.Y),
            (int)Math.Round(q.X),(int)Math.Round(q.Y));
    }
    internal int NavColumns(){
        var cells=new System.Collections.Generic.List<FileCell>();
        MeasureFileCells(cells);
        var first=cells.First();
        return cells.Count(c=>Math.Abs(c.Y-first.Y)<first.Height/2);
    }
    internal int NavRows {get{return tiles.VisibleRows;}}
}
internal static partial class Desk {
    static int navigationChecks;
    static void ExpectNavigation(bool expected,string label){
        if(!expected)throw new InvalidOperationException(label);
        ++navigationChecks;
        Console.WriteLine("PASS "+label);
    }
    static void DrawNavigation(){
        foreach(var f in windows){
            if(f.Left>=-10000||f.Top>=-10000||f.ShowActivated)throw new InvalidOperationException("unsafe preview");
            if(!f.IsVisible)f.Show();
            f.UpdateLayout();
        }
        ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        if(windows.Any(w=>w.IsActive||w.Left>=-10000||w.Top>=-10000))throw new InvalidOperationException("preview became active");
    }
    static bool Nav(Frame f,Key key,string file,ModifierKeys mods=ModifierKeys.None){
        bool result=f.NavigateFiles(key,mods);
        DrawNavigation();
        return result&&Eq(f.CommandCursor,file);
    }
    static void GridNavigation(){
        var box=new Box{Name="Navigation",W=PX(268),H=PX(315),Size=1,Locked=true};
        var files=Enumerable.Range(0,105).Select(i=>Path.Combine(Home,"doc-"+i.ToString("D3")+".txt")).ToArray();
        box.Items.AddRange(files);
        Data=new Layout{Managed=false};Data.Boxes.Add(box);
        Refresh();DrawNavigation();
        var f=windows.Single();
        box.ClearPanel=1;f.Build();DrawNavigation();
        StartPasteTargets();
        ExpectNavigation(f.PasteActive(),"transparent frame receives the next paste destination click");
        EndPasteTargets();
        ExpectNavigation(!f.PasteActive(),"after paste the wallpaper receives background clicks again");
        box.ClearPanel=-1;f.Build();DrawNavigation();
        var one=f.BandArea(files[0]);
        var two=f.BandArea(files[1]);
        var both=System.Drawing.Rectangle.Union(one,two);
        UpdateFileBand(f,both,ModifierKeys.None,false);
        ExpectNavigation(f.NavSelected().SequenceEqual(files.Take(2)),"band includes two visible icons");
        UpdateFileBand(f,two,ModifierKeys.None,true);
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[1]}),"band contracts to second icon");
        UpdateFileBand(f,both,ModifierKeys.Control,true);
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[0]}),"band Ctrl toggles intersected icons");
        UpdateFileBand(f,two,ModifierKeys.Shift,true);
        ExpectNavigation(f.NavSelected().SequenceEqual(files.Take(2)),"band Shift adds icon");
        UpdateFileBand(f,two,ModifierKeys.Control,false);
        CancelFileBand();
        ExpectNavigation(f.NavSelected().SequenceEqual(files.Take(2))&&FileBandHandle==IntPtr.Zero,
            "band cancellation restores selection and releases the layer");
        UpdateFileBand(f,two,ModifierKeys.None,false);
        f.MoveCommandCursor(files[4],ModifierKeys.None,false);
        CancelFileBand();
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[4]}),
            "a late cancel never replaces a newer selection");
        UpdateFileBand(f,two,ModifierKeys.None,false);
        f.Build();DrawNavigation();
        UpdateFileBand(f,one,ModifierKeys.None,true);
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[4]}),
            "rebuilding a frame invalidates the old drag geometry");
        UpdateFileBand(f,f.BandArea(files[40]),ModifierKeys.None,true);
        ExpectNavigation(!f.NavSelected().Any(),"band skips scrolled-out cells");
        int cols=f.NavColumns();
        ExpectNavigation(cols>1,"test grid spans multiple columns");
        ExpectNavigation(!f.NavigateFiles(Key.Delete,ModifierKeys.None)&&!f.NavigateFiles(Key.Left,ModifierKeys.Alt),
            "navigation leaves file operations and Alt combinations alone");
        ExpectNavigation(Nav(f,Key.Home,files[0])&&f.NavSelected().SequenceEqual(files.Take(1)),"Home selects first item");
        ExpectNavigation(Nav(f,Key.Right,files[1],ModifierKeys.Shift)&&f.NavSelected().SequenceEqual(files.Take(2)),
            "Shift extends a real selection");
        ExpectNavigation(Nav(f,Key.Right,files[2],ModifierKeys.Control)&&f.NavSelected().SequenceEqual(files.Take(2)),
            "Ctrl plus arrow changes focus only");
        ExpectNavigation(Nav(f,Key.Space,files[2],ModifierKeys.Control)&&f.NavSelected().SequenceEqual(files.Take(3)),
            "Ctrl plus Space toggles the focused item");
        ExpectNavigation(Nav(f,Key.Space,files[2],ModifierKeys.Control)&&f.NavSelected().SequenceEqual(files.Take(2)),
            "a second Ctrl plus Space deselects the item");
        ExpectNavigation(Nav(f,Key.Space,files[2])&&f.NavSelected().SequenceEqual(new[]{files[2]}),
            "Space selects the focused item without opening it");
        ExpectNavigation(Nav(f,Key.Down,files[2+cols])&&Nav(f,Key.Up,files[2]),"vertical movement preserves the painted column");
        ExpectNavigation(Nav(f,Key.Left,files[1]),"arrow left follows order");
        ExpectNavigation(Nav(f,Key.End,files[104])&&f.NavPage==1&&Nav(f,Key.Home,files[0])&&f.NavPage==0,
            "End and Home cross page boundaries");
        f.MoveCommandCursor(files[95],ModifierKeys.None,false);DrawNavigation();
        ExpectNavigation(Nav(f,Key.Right,files[96],ModifierKeys.Shift)&&f.NavPage==1&&f.NavSelected().SequenceEqual(files.Skip(95).Take(2)),
            "Shift across a page keeps the anchor and full selection");
        ExpectNavigation(Nav(f,Key.Left,files[95])&&f.NavPage==0,"left returns across a page boundary");
        ExpectNavigation(Nav(f,Key.Down,files[96+(95%cols)])&&f.NavPage==1,"down crosses a page in the same column");
        ExpectNavigation(Nav(f,Key.Up,files[95])&&f.NavPage==0,"up returns to the previous page's last row");
        box.Dates=true;f.Build();DrawNavigation();
        f.MoveCommandCursor(files[96],ModifierKeys.None,false);DrawNavigation();
        ExpectNavigation(Nav(f,Key.Up,files[95-(95%cols)])&&Nav(f,Key.Down,files[96]),
            "date-grouped Up and Down preserve the first column at a page boundary");
        box.List=true;box.Dates=true;f.Build();DrawNavigation();
        ExpectNavigation(Nav(f,Key.Home,files[0])&&Nav(f,Key.Down,files[1])&&Nav(f,Key.Up,files[0]),
            "list traversal ignores group labels");
        ExpectNavigation(f.NavigateFiles(Key.PageDown,ModifierKeys.None),"list PageDown is handled");DrawNavigation();
        int jumped=Array.IndexOf(files,f.CommandCursor);
        ExpectNavigation(jumped>1&&jumped<96&&Nav(f,Key.PageUp,files[0]),"PageDown and PageUp step by viewport");
        f.MoveCommandCursor(files[95],ModifierKeys.None,false);DrawNavigation();
        ExpectNavigation(Nav(f,Key.PageDown,files[96])&&Nav(f,Key.PageUp,files[95]),"list page keys cross physical pages");
        box.Fold=true;f.Build();DrawNavigation();
        ExpectNavigation(!f.NavigateFiles(Key.Home,ModifierKeys.None)&&!f.TypeToSelect("d",100),"a folded frame never selects hidden contents");
    }
    static void PrefixNavigation(){
        var box=new Box{Name="Prefix",W=PX(280),H=PX(245),List=true};
        string[] files={"Alpha.txt","Amber.txt","Ant.txt","Beta.txt","资料汇总.txt","资料清单.txt","Zebra.jpg"};
        files=files.Select(p=>Path.Combine(Home,p)).ToArray();
        box.Items.AddRange(files);
        Data=new Layout{Managed=false};Data.Boxes.Add(box);
        Refresh();DrawNavigation();
        var f=windows.Single();
        ExpectNavigation(!f.TypeToSelect("",90)&&!f.TypeToSelect("\t",90)&&!f.TypeToSelect(" ",90),"invalid or initial whitespace input is ignored");
        ExpectNavigation(f.TypeToSelect("a",100)&&f.CommandCursor==files[0],"prefix lookup ignores case");
        ExpectNavigation(f.TypeToSelect("A",150)&&f.CommandCursor==files[1],"repeated initial cycles to the next match");
        ExpectNavigation(f.TypeToSelect("n",200)&&f.CommandCursor==files[2],"typing more letters narrows the prefix");
        ExpectNavigation(f.TypeToSelect("资料",2200)&&f.CommandCursor==files[4],"text composition can submit several Chinese characters together");
        ExpectNavigation(f.TypeToSelect("清",2250)&&f.CommandCursor==files[5],"Chinese prefix can be extended without matching a file path");
        ExpectNavigation(f.TypeToSelect("a",3400)&&f.CommandCursor==files[0],"expired prefix wraps around");
        ExpectNavigation(f.TypeToSelect("a",Int32.MaxValue-20)&&f.CommandCursor==files[1]&&
            f.TypeToSelect("n",Int32.MinValue+20)&&f.CommandCursor==files[2],"timestamp wraparound retains the prefix");
        ExpectNavigation(f.TypeToSelect("Ant",Environment.TickCount)&&!f.NavigateFiles(Key.Space,ModifierKeys.None),
            "Space within an active name prefix is reserved for text input");
        box.Filter="文档";f.Build();DrawNavigation();
        ExpectNavigation(f.TypeToSelect("z",5000)&&f.CommandCursor==files[2],"type lookup respects the active filter");
        ExpectNavigation(Nav(f,Key.End,files[5]),"End ignores a filtered-out item");
        box.Filter="影音";f.Build();DrawNavigation();
        ExpectNavigation(!f.TypeToSelect("a",5010)&&!f.NavigateFiles(Key.Home,ModifierKeys.None),"empty results have no keyboard destination");
    }
    static bool DragScroll(Frame f,System.Drawing.Point from,System.Drawing.Point to,bool final=false){
        var rect=System.Drawing.Rectangle.FromLTRB(Math.Min(from.X,to.X),Math.Min(from.Y,to.Y),
            Math.Max(from.X,to.X)+1,Math.Max(from.Y,to.Y)+1);
        return UpdateFileBand(f,rect,ModifierKeys.None,final,to);
    }
    static void DragScrollNavigation(){
        var box=new Box{Name="Scrollable band",W=PX(280),H=PX(255),List=true,Locked=true};
        var files=Enumerable.Range(0,48).Select(i=>Path.Combine(Home,"scroll-"+i.ToString("D2")+".txt")).ToArray();
        box.Items.AddRange(files);
        Data=new Layout{Managed=false};Data.Boxes.Add(box);
        Refresh();DrawNavigation();
        var f=windows.Single();
        Nav(f,Key.Home,files[0]);Nav(f,Key.Down,files[1]);
        var clip=f.NavViewport();
        var start=f.BandArea(files[0]).Location;
        var bottom=new System.Drawing.Point(start.X+PX(10),clip.Bottom-1);
        var top=new System.Drawing.Point(bottom.X,clip.Top);
        var middle=new System.Drawing.Point(bottom.X,clip.Top+clip.Height/2);
        ExpectNavigation(DragScroll(f,start,middle)&&!fileBand.Scrolling&&f.NavScroll==0,
            "a drag in the middle of the list uses no scrolling timer");
        var owner=fileBand;
        ExpectNavigation(DragScroll(f,start,bottom)&&owner.Scrolling&&f.NavScroll==0,
            "edge scrolling is armed without an immediate jump");
        var visible=f.NavSelected().Length;
        ExpectNavigation(f.WaitForBandScroll()&&owner.Scrolling,
            "a held pointer starts scrolling without another mouse move");
        for(int i=0;i<150&&owner.Scrolling;i++)owner.AdvanceScroll();
        ExpectNavigation(f.NavScroll>0&&Math.Abs(f.NavScroll-f.NavLimit)<.01&&!owner.Scrolling,
            "reaching the last row suspends the timer");
        ExpectNavigation(visible<files.Length&&f.NavSelected().SequenceEqual(files),
            "scrolling keeps scrolled-out rows selected from the original press");
        ExpectNavigation(DragScroll(f,start,top)&&owner.Scrolling,
            "dragging back to the top edge reverses the scroll direction");
        for(int i=0;i<150&&owner.Scrolling;i++)owner.AdvanceScroll();
        ExpectNavigation(f.NavScroll==0&&!owner.Scrolling&&f.NavSelected().SequenceEqual(files.Take(1)),
            "returning to the first row contracts the selection and stops scrolling");
        DragScroll(f,start,bottom);owner.AdvanceScroll();
        var offset=f.NavScroll;
        DragScroll(f,start,middle);owner.AdvanceScroll();
        ExpectNavigation(offset>0&&offset==f.NavScroll&&!owner.Scrolling,
            "moving away from the edge stops scrolling");
        DragScroll(f,start,bottom);
        CancelFileBand();owner.AdvanceScroll();
        ExpectNavigation(!FileBandActive&&!owner.Scrolling&&offset==f.NavScroll&&
            f.NavSelected().SequenceEqual(new[]{files[1]}),"cancel stops scrolling and restores the selection");
        DragScroll(f,start,bottom);owner=fileBand;
        f.Hide();owner.AdvanceScroll();
        ExpectNavigation(!FileBandActive&&!owner.Scrolling&&offset==f.NavScroll,
            "hiding the target immediately stops the band and its timer");
        DrawNavigation();box.List=false;f.Build();DrawNavigation();
        Nav(f,Key.Home,files[0]);
        clip=f.NavViewport();start=f.BandArea(files[0]).Location;
        bottom=new System.Drawing.Point(clip.Right-1,clip.Bottom-1);
        DragScroll(f,start,bottom);owner=fileBand;
        owner.AdvanceScroll();offset=f.NavScroll;
        var gridSelection=f.NavSelected();
        ExpectNavigation(offset>0&&owner.Scrolling&&DragScroll(f,start,bottom,true)&&!owner.Scrolling&&
            !FileBandActive&&f.NavSelected().SequenceEqual(gridSelection),
            "releasing a grid drag commits the scrolled selection and stops the timer");
    }
    static void ResultNavigation(){
        var box=new Box{Name="Results",W=PX(280),H=PX(245),List=true};
        var files=Enumerable.Range(0,102).Select(i=>Path.Combine(Home,"result-"+i.ToString("D3")+".txt")).ToArray();
        box.Items.AddRange(files);
        Data=new Layout{Managed=false};Data.Boxes.Add(box);
        Refresh();DrawNavigation();
        var f=windows.Single();
        Nav(f,Key.Home,files[0]);
        f.NavCompletion(files[100])();DrawNavigation();
        ExpectNavigation(f.NavPage==1&&f.NavSelected().SequenceEqual(new[]{files[100]}),
            "a completed file action selects and reveals its actual page");
        f.NavCompletion(Path.Combine(Home,"filtered.txt"))();
        ExpectNavigation(f.NavSelected().Length==0&&f.CommandCursor==null,
            "a filtered-out result never leaves the previous delete target selected");
        Nav(f,Key.Home,files[0]);
        var done=f.NavCompletion(files[2]);
        Nav(f,Key.Down,files[1]);done();
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[1]}),
            "async copy never replaces a more recent user selection");
        done=f.NavCompletion(files[2]);
        f.Hide();DrawNavigation();done();
        ExpectNavigation(f.NavSelected().Length==0,
            "leaving and returning before completion prevents automatic selection");
        box.Kind="map";box.Source=Home;box.Rev=1;box.Live.AddRange(files.Take(2));
        box.Loading=true;f.Build();DrawNavigation();
        Nav(f,Key.Home,files[0]);f.NavCompletion(files[2])();
        ExpectNavigation(f.NavSelected().Length==0&&f.CommandCursor==null,
            "the old selection clears while a mapped folder is still loading");
        f.Build();box.Live.Add(files[2]);box.Loading=false;f.Build();DrawNavigation();
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[2]}),
            "the first completed mapping refresh selects the new file");
        box.Loading=true;f.NavCompletion(files[3])();
        Nav(f,Key.Home,files[0]);box.Live.Add(files[3]);box.Loading=false;f.Build();
        ExpectNavigation(f.NavSelected().SequenceEqual(new[]{files[0]}),
            "another selection cancels a pending mapped result");
        box.Loading=true;f.NavCompletion(files[4])();f.NavClear();
        box.Live.Add(files[4]);box.Loading=false;f.Build();
        ExpectNavigation(f.NavSelected().Length==0,"Esc cancels a pending result even with no current selection");
        box.Loading=true;f.NavCompletion(files[5])();
        f.Hide();DrawNavigation();box.Live.Add(files[5]);box.Loading=false;f.Build();
        ExpectNavigation(f.NavSelected().Length==0,"hiding a mapping cancels deferred selection");
        box.Loading=true;f.NavCompletion(files[6])();box.Loading=false;f.Build();
        box.Live.Add(files[6]);f.Build();
        ExpectNavigation(f.NavSelected().Length==0,"a missing result cannot be selected by a later unrelated refresh");
    }
    static void DesktopNavigation(){
        Data=new Layout{Managed=true,DesktopSize=0};
        var files=new[]{"Alpha","Bravo","Charlie","Cobalt"}.Select(p=>Path.Combine(Home,p+".txt")).ToArray();
        Data.Loose.AddRange(files);Data.LeftGaps.Add(1);
        var screen=Forms.Screen.PrimaryScreen.WorkingArea;
        int x=screen.Left+PX(8),y=screen.Top+PX(6),w=Frame.CellWidth,h=Frame.CellHeight;
        Data.Spots.Add(new DesktopSpot{File=files[2],X=x+2*w+w/2,Y=y+h/2});
        Data.Spots.Add(new DesktopSpot{File=files[3],X=x+3*w+w/2,Y=y+h/2});
        Refresh();DrawNavigation();
        var strip=IconFrames().Single(t=>!t.Placed);
        foreach(var t in IconFrames().Where(q=>q.Placed)){
            // All previews start at the same offscreen point. Recreate only
            // their relative spacing, well outside the desktop.
            t.Left=strip.Left+Dip(t.Positioned.X-x);
            t.Top=strip.Top+Dip(t.Positioned.Y-y);
        }
        DrawNavigation();
        ExpectNavigation(IconFrames().Length==3,"two floating windows and one strip share a desktop");
        ExpectNavigation(Nav(strip,Key.Home,files[0])&&Nav(strip,Key.Down,files[1])&&Nav(strip,Key.Up,files[0]),
            "desktop navigation skips an intentional hole");
        ExpectNavigation(Nav(strip,Key.Right,files[2],ModifierKeys.Control)&&strip.NavSelected().SequenceEqual(files.Take(1)),
            "Ctrl plus arrow reaches the next real window without changing selection");
        var floating=IconFrames().Single(t=>t.Placed&&t.Positioned.Slots.Contains(files[2]));
        ExpectNavigation(Nav(floating,Key.Right,files[3])&&Nav(floating,Key.Left,files[2])&&Nav(floating,Key.Left,files[0]),
            "independent columns use actual positions in both directions");
        ExpectNavigation(strip.TypeToSelect("c",100)&&strip.CommandCursor==files[2]&&
            floating.TypeToSelect("o",120)&&floating.CommandCursor==files[3],"prefix buffer follows the cursor across desktop windows");
        ExpectNavigation(Nav(floating,Key.End,files[3])&&Nav(floating,Key.Right,files[3]),"outer edge does not wrap to an unrelated desktop cell");
        var first=strip.BandArea(files[0]);
        var third=floating.BandArea(files[2]);
        UpdateFileBand(null,System.Drawing.Rectangle.Union(first,third),ModifierKeys.None,true);
        ExpectNavigation(strip.NavSelected().SequenceEqual(new[]{files[0],files[2]}),
            "band selects across strip and floating HWNDs");
        FocusBlankFiles(null,ModifierKeys.None);
        ExpectNavigation(!strip.NavSelected().Any(),"band blank click clears across HWNDs");
        int rows=strip.NavRows;
        Data=new Layout{Managed=true,DesktopSize=0};
        var longList=Enumerable.Range(0,4*rows+8).Select(i=>Path.Combine(Home,"overflow-"+i+".txt")).ToArray();
        Data.Loose.AddRange(longList);Refresh();DrawNavigation();
        strip=IconFrames().Single();
        strip.MoveCommandCursor(longList[rows-1],ModifierKeys.None,false);DrawNavigation();
        ExpectNavigation(Nav(strip,Key.Down,longList[4*rows])&&strip.NavScroll>0,"Down enters a scrolled overflow row");
        ExpectNavigation(Nav(strip,Key.Right,longList[4*rows+1])&&Nav(strip,Key.Up,longList[2*rows-1]),
            "arrows follow the fixed four-column layout after scrolling");
    }
    internal static void CheckNavigation(){
        Testing=true;ui=Dispatcher.CurrentDispatcher;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.NavCheck."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desk"),Path.Combine(Home,"Public")};
        ExpectNavigation(Frame.FileShortcut(Key.Delete,ModifierKeys.None)==FileAction.Recycle,"Del only requests recycle");
        ExpectNavigation(Frame.FileShortcut(Key.F2,ModifierKeys.None)==FileAction.Rename,"F2 rename");
        ExpectNavigation(Frame.FileShortcut(Key.C,ModifierKeys.Control)==FileAction.Copy,"Ctrl+C copy");
        ExpectNavigation(Frame.FileShortcut(Key.X,ModifierKeys.Control)==FileAction.Cut,"Ctrl+X cut");
        ExpectNavigation(Frame.FileShortcut(Key.V,ModifierKeys.Control)==FileAction.Paste,"Ctrl+V paste");
        ExpectNavigation(Frame.FileShortcut(Key.N,ModifierKeys.Control|ModifierKeys.Shift)==FileAction.NewFolder,"Ctrl+Shift+N create folder");
        ExpectNavigation(Frame.FileShortcut(Key.Delete,ModifierKeys.Control)==null,"no Ctrl+Delete file action");
        GridNavigation();DragScrollNavigation();PrefixNavigation();ResultNavigation();DesktopNavigation();
        ExpectNavigation(!HasUndo&&!Directory.Exists(Home)&&Actions==null,"no layout undo, configuration writes or live input subscription");
        foreach(var window in windows)window.Close();
        windows.Clear();
        Console.WriteLine("COMPLETE "+navigationChecks);
    }
}
