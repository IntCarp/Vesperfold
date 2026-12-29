using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal static class InlineRenameCheck {
    [STAThread] static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{Desk.CheckInlineRename();return 0;}
        catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        finally{app.Shutdown();}
    }
}

internal sealed partial class Frame {
    internal TextBox NameField{get{return renameField;}}
    internal string[] RenameSelection(){return Selection();}
    internal void RenameSearch(string text){ToggleFrameSearch();frameQuery.Text=text;}
    internal bool Searched{get{return FrameSearching;}}
    internal void RenameKey(Key key){
        var source=PresentationSource.FromVisual(this);
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,key){
            RoutedEvent=Keyboard.PreviewKeyDownEvent};
        renameField.RaiseEvent(e);
        if(!e.Handled)throw new InvalidOperationException("unhandled editor key "+key);
    }
    internal bool RenameOnLabel(string path,ModifierKeys mods,int count){
        return CanRenameLabel(path,mods,count);
    }
    internal bool RenameFieldSized(){
        if(!EditingName||renameField.ActualHeight<12||renameField.ActualWidth<30)return false;
        var origin=renameField.TranslatePoint(new Point(),root);
        return origin.X>=-1&&origin.Y>=-1&&origin.X+renameField.ActualWidth<=root.ActualWidth+1&&
            origin.Y+renameField.ActualHeight<=root.ActualHeight+1;
    }
    internal void RenameAway(){QueueRenameCommit();}
    internal string ActiveRename {get{return renamePath;}}
    internal void RenameBack(){RenameTab(ModifierKeys.Shift);}
    internal void ScrollFromEditor(){viewer.ScrollToTop();}
    internal bool EditorOnLabel(){
        if(renameLabel==null||!RenameFieldSized())return false;
        var label=new Rect(renameLabel.TranslatePoint(new Point(),root),renameLabel.RenderSize);
        var editor=new Rect(renameSurface.TranslatePoint(new Point(),root),renameSurface.RenderSize);
        var viewport=new Rect(viewer.TranslatePoint(new Point(),root),viewer.RenderSize);
        return label.IntersectsWith(editor)&&label.IntersectsWith(viewport);
    }
}

internal static partial class Desk {
    static int renameChecks;
    static void RenameCheck(bool condition,string label){
        if(!condition)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);renameChecks++;
    }
    static void DrawRename(){
        foreach(var f in windows){
            if(f.Top>=-10000||f.Left>=-10000||f.ShowActivated)throw new InvalidOperationException("unsafe test window");
            if(!f.IsVisible)f.Show();
            f.UpdateLayout();
        }
        ui.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
        if(windows.Any(w=>w.IsActive||w.Top>=-10000||w.Left>=-10000))throw new InvalidOperationException("unexpected desktop activation");
    }
    static void RenameTestFiles(){
        string desktop=Dirs[0];
        string original=Path.Combine(desktop,"报告.v1.txt");
        string other=Path.Combine(desktop,"保留.txt");
        string hidden=Path.Combine(desktop,".config");
        string directory=Path.Combine(desktop,"目录.1");
        string link=Path.Combine(desktop,"工具.exe - 快捷方式.lnk");
        string url=Path.Combine(desktop,"资料.url");
        File.WriteAllText(original,"before");File.WriteAllText(other,"keep");File.WriteAllText(hidden,"config");
        Directory.CreateDirectory(directory);
        // These fixtures are inert bytes. No shell shortcut target is followed.
        File.WriteAllText(link,"fake link");File.WriteAllText(url,"fake url");
        Data=new Layout{Managed=true,DesktopSize=1,ShortLabels=true,SearchButton=true};
        var box=new Box{Name="Fixture",W=PX(290),H=PX(283),Locked=true,Size=1};
        box.Items.AddRange(new[]{original,other,directory,link,url});
        Data.Boxes.Add(box);Data.Loose.Add(hidden);
        Reconcile();Refresh();DrawRename();
        var frame=windows.Single(w=>w.Model==box);
        var strip=IconFrames().Single();
        RenameCheck(!strip.BeginInlineRename(Bin)&&!strip.EditingName,"system icon protected");
        RenameCheck(!frame.RenameOnLabel(original,ModifierKeys.None,1),"first unselected click does not rename");
        frame.MoveCommandCursor(original,ModifierKeys.None,false);
        RenameCheck(frame.RenameOnLabel(original,ModifierKeys.None,1),"plain second click on selected label can arm rename");
        RenameCheck(!frame.RenameOnLabel(original,ModifierKeys.None,2)&&
            !frame.RenameOnLabel(original,ModifierKeys.Control,1)&&!frame.RenameOnLabel(original,ModifierKeys.Shift,1),
            "double-click and modifier selection never arm rename");
        frame.MoveCommandCursor(other,ModifierKeys.Control,true);
        RenameCheck(!frame.RenameOnLabel(original,ModifierKeys.None,1),"preserve multi-selection for drag");
        frame.MoveCommandCursor(original,ModifierKeys.None,false);
        RenameCheck(frame.BeginInlineRename(original),"grid starts inline editing in a locked frame");
        DrawRename();
        RenameCheck(frame.NameField.SelectedText=="报告.v1"&&frame.NameField.Text=="报告.v1.txt","only stem selected on multi-dot file");
        RenameCheck(frame.RenameFieldSized(),"editor fits the visible frame");
        frame.NameField.Text="取消.txt";frame.RenameKey(Key.Escape);
        RenameCheck(!frame.EditingName&&File.Exists(original)&&!File.Exists(Path.Combine(desktop,"取消.txt")),"Esc preserves original");
        frame.BeginInlineRename(original);
        frame.NameField.Text="保持编辑.txt";
        frame.Build();DrawRename();
        RenameCheck(frame.EditingName&&frame.NameField.Text=="保持编辑.txt"&&frame.RenameFieldSized(),
            "refresh preserves pending edit and anchors it to the rebuilt label");
        frame.NameField.Text="保留.txt";frame.RenameKey(Key.Return);
        RenameCheck(frame.EditingName&&File.ReadAllText(original)=="before"&&File.ReadAllText(other)=="keep","same-name refusal leaves both files untouched");
        foreach(var bad in new[]{"", " ", "x.", "CON.txt", @"..\escape.txt", "stream:meta", "NUL", "a/b.txt"}){
            frame.NameField.Text=bad;frame.RenameKey(Key.Return);
            RenameCheck(frame.EditingName&&File.Exists(original),"invalid filename rejected ["+bad+"]");
        }
        string changed=Path.Combine(desktop,"新报告.txt");
        frame.NameField.Text=Path.GetFileName(changed);frame.RenameKey(Key.Return);DrawRename();
        RenameCheck(!frame.EditingName&&File.Exists(changed)&&!File.Exists(original)&&File.ReadAllText(changed)=="before","Enter renames without another dialog");
        RenameCheck(box.Items[0]==changed&&frame.RenameSelection().SequenceEqual(new[]{changed}),"keeps slot and new selection");
        RenameCheck(CanRecall(false)&&Recall(false)==original&&File.Exists(original)&&!File.Exists(changed)&&box.Items[0]==original,
            "undo restores original name and layout reference together");
        RenameCheck(CanRecall(true)&&Recall(true)==changed&&File.Exists(changed)&&!File.Exists(original)&&box.Items[0]==changed,
            "redo restores edited name without moving the icon");
        frame.BeginInlineRename(directory);
        RenameCheck(frame.NameField.SelectedText=="目录.1","entire dotted folder selected");
        frame.NameField.Text="目录.2";frame.RenameAway();DrawRename();
        RenameCheck(!Directory.Exists(directory)&&Directory.Exists(Path.Combine(desktop,"目录.2")),"clicking away commits valid folder name");
        frame.BeginInlineRename(link);
        RenameCheck(frame.NameField.Text=="工具.exe - 快捷方式"&&frame.NameField.SelectedText==frame.NameField.Text,"short display labels never truncate shortcut editing");
        frame.NameField.Text=".lnk";frame.RenameKey(Key.Return);
        RenameCheck(frame.EditingName&&File.Exists(link),"empty shortcut display name rejected");
        frame.NameField.Text="新工具";frame.RenameKey(Key.Return);
        RenameCheck(File.ReadAllText(Path.Combine(desktop,"新工具.lnk"))=="fake link","rename only the link");
        box.List=true;box.ClearPanel=1;Art.SetDay(true);frame.Restyle();DrawRename();
        frame.BeginInlineRename(url);DrawRename();
        RenameCheck(frame.NameField.Text=="资料"&&frame.RenameFieldSized(),"list layout and light theme support URL editor");
        frame.NameField.Text="资料二.url";frame.RenameKey(Key.Return);
        RenameCheck(File.ReadAllText(Path.Combine(desktop,"资料二.url"))=="fake url","preserves URL extension exactly once");
        frame.RenameSearch("新报告");DrawRename();frame.BeginInlineRename(changed);frame.RenameKey(Key.Escape);
        RenameCheck(frame.Searched&&!frame.EditingName,"Esc during filtered rename keeps local search open");
        strip.BeginInlineRename(hidden);DrawRename();
        RenameCheck(strip.RenameFieldSized()&&strip.NameField.SelectedText==".config","desktop dotfile editor selects entire name");
        strip.NameField.Text=".CONFIG";strip.RenameKey(Key.Return);DrawRename();
        var exact=Directory.GetFiles(desktop).Single(p=>p.EndsWith(".config",StringComparison.OrdinalIgnoreCase));
        RenameCheck(Path.GetFileName(exact)==".CONFIG"&&strip.RenameSelection().Contains(exact),"desktop case-only change selects updated path");
        strip.BeginInlineRename(exact);strip.NameField.Text="abandoned";
        strip.Hide();DrawRename();
        RenameCheck(!strip.EditingName&&File.Exists(exact),"hidden window cancels unsubmitted edit");
        string backup=Path.Combine(Home,"Original.config");
        strip.BeginInlineRename(exact);strip.NameField.Text=".replace";
        File.Move(exact,backup);File.WriteAllText(exact,"different");
        strip.RenameKey(Key.Return);
        RenameCheck(strip.EditingName&&File.ReadAllText(exact)=="different"&&File.ReadAllText(backup)=="config"&&
            !File.Exists(Path.Combine(desktop,".replace")),"replaced source is not renamed even when the path is reused");
        strip.RenameKey(Key.Escape);
        string doubleSuffix=Path.Combine(desktop,"Double.lnk.lnk");
        File.WriteAllText(doubleSuffix,"inert");
        RenameCheck(LocalFiles.CommitRename(doubleSuffix,"Double.lnk",true)==null&&File.Exists(doubleSuffix),
            "an unchanged shortcut with a repeated suffix is a no-op");
        string system=Path.Combine(desktop,"protected.txt");
        File.WriteAllText(system,"protected");File.SetAttributes(system,FileAttributes.System);
        bool blocked=false;
        try{LocalFiles.CommitRename(system,"changed.txt",true);}
        catch(IOException){blocked=true;}
        finally{if(File.Exists(system))File.SetAttributes(system,FileAttributes.Normal);}
        RenameCheck(blocked&&File.Exists(system),"system attribute protects files as well as shell icons");
        RenameCheck(!File.Exists(Config)&&Actions==null,"no configuration or desktop input registration");
    }
    static void RenameTraversal(){
        string dir=Path.Combine(Home,"Tab");
        Directory.CreateDirectory(dir);
        var names=Enumerable.Range(1,98).Select(i=>Path.Combine(dir,"Doc"+i.ToString("D3")+".txt")).ToArray();
        foreach(string file in names)File.WriteAllText(file,"source");
        var box=new Box{Name="Batch",W=PX(267),H=PX(227),List=true,Locked=true,Sort=1};
        box.Items.AddRange(names);
        var peer=new Box{Name="Independent",W=PX(270),H=PX(300)};
        var separate=Path.Combine(dir,"Independent.txt");File.WriteAllText(separate,"other");peer.Items.Add(separate);
        Data=new Layout{Managed=true,DesktopSize=1};Data.Boxes.Add(box);Data.Boxes.Add(peer);
        Data.Loose.AddRange(new[]{names[0]+".link",Computer,Bin,names[1]+".link"});
        File.WriteAllText(Data.Loose.First(),"one");File.WriteAllText(Data.Loose.Last(),"two");
        Refresh();DrawRename();
        var frame=windows.Single(w=>w.Model==box);
        var other=windows.Single(w=>w.Model==peer);
        frame.BeginInlineRename(names[0]);
        frame.RenameKey(Key.Tab);DrawRename();
        RenameCheck(frame.ActiveRename==names[1],"Tab advances even when no text changed");
        frame.NameField.Text=Path.GetFileName(names[2]);
        frame.RenameKey(Key.Tab);DrawRename();
        RenameCheck(frame.ActiveRename==names[1]&&frame.NameField.ToolTip!=null&&File.Exists(names[1])&&File.Exists(names[2]),
            "Tab stops on duplicate and reports the error");
        frame.NameField.Text="Z-last.txt";
        frame.RenameKey(Key.Tab);DrawRename();
        string last=Path.Combine(dir,"Z-last.txt");
        RenameCheck(File.Exists(last)&&!File.Exists(names[1])&&frame.ActiveRename==names[2]&&
            frame.NameField.SelectedText=="Doc003","Tab uses pre-rename order even after sorting moves the file");
        frame.RenameKey(Key.Escape);
        frame.BeginInlineRename(names[96]);DrawRename();
        RenameCheck(frame.EditorOnLabel(),"editing reveals a scrolled-out label");
        frame.ScrollFromEditor();DrawRename();
        RenameCheck(!frame.EditingName&&File.Exists(names[96]),"scrolling away leaves no editor over the frame title");
        frame.BeginInlineRename(names[96]);DrawRename();
        frame.RenameKey(Key.Tab);DrawRename();
        RenameCheck(frame.ActiveRename==names[97]&&frame.EditorOnLabel(),"Tab advances to the next page");
        frame.RenameBack();DrawRename();
        RenameCheck(frame.ActiveRename==names[96]&&frame.EditorOnLabel(),"Shift+Tab goes back one page");
        frame.RenameKey(Key.Tab);
        frame.RenameKey(Key.Tab);frame.RenameKey(Key.Tab);DrawRename();
        RenameCheck(frame.ActiveRename==names[0]&&!other.EditingName,"Tab wraps within the same group");
        frame.RenameBack();DrawRename();
        RenameCheck(frame.ActiveRename==last&&frame.EditorOnLabel(),"Shift+Tab wraps to the last visible file");
        frame.RenameKey(Key.Tab);
        frame.NameField.Text="never.txt";frame.RenameKey(Key.Escape);
        RenameCheck(File.Exists(names[0])&&!File.Exists(Path.Combine(dir,"never.txt")),"Esc drops just the pending rename");
        var desktop=IconFrames().First(f=>!f.Placed);
        desktop.BeginInlineRename(names[0]+".link");
        desktop.RenameKey(Key.Tab);DrawRename();
        RenameCheck(desktop.ActiveRename==names[1]+".link","desktop Tab skips system items");
        desktop.RenameKey(Key.Escape);
    }
    internal static void CheckInlineRename(){
        Testing=true;ui=Dispatcher.CurrentDispatcher;
        using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero))Scale=g.DpiX/96.0;
        Home=Path.Combine(Path.GetTempPath(),"Vesperfold.Rename."+Guid.NewGuid().ToString("N"));
        Dirs=new[]{Path.Combine(Home,"Desktop"),Path.Combine(Home,"Public")};
        if(Directory.Exists(Home))throw new InvalidOperationException("fixture already exists");
        Directory.CreateDirectory(Dirs[0]);Directory.CreateDirectory(Dirs[1]);
        try{RenameTestFiles();RenameTraversal();}
        finally{
            foreach(var frame in windows)frame.Close();
            windows.Clear();
            Directory.Delete(Home,true);
        }
        Console.WriteLine("COMPLETE "+renameChecks);
    }
}
