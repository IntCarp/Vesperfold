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
    internal string[] NavSelected(){return Selection();}
    internal int NavPage {get{return page;}}
    internal double NavScroll {get{return viewer.VerticalOffset;}}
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
        box.Filter="文档";f.Build();DrawNavigation();
        ExpectNavigation(f.TypeToSelect("z",5000)&&f.CommandCursor==files[2],"type lookup respects the active filter");
        ExpectNavigation(Nav(f,Key.End,files[5]),"End ignores a filtered-out item");
        box.Filter="影音";f.Build();DrawNavigation();
        ExpectNavigation(!f.TypeToSelect("a",5010)&&!f.NavigateFiles(Key.Home,ModifierKeys.None),"empty results have no keyboard destination");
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
        GridNavigation();PrefixNavigation();DesktopNavigation();
        ExpectNavigation(!HasUndo&&!Directory.Exists(Home)&&Actions==null,"no layout undo, configuration writes or live input subscription");
        foreach(var window in windows)window.Close();
        windows.Clear();
        Console.WriteLine("COMPLETE "+navigationChecks);
    }
}
